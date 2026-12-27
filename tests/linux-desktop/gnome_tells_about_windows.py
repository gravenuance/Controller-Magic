"""Runs the installed Linux app and its GNOME Shell extension in a real GNOME Shell with two screens, and checks what
the app makes of the windows there: fullscreen ones, ones opened from the dock, and the screen the cursor is on.
Then it opens Settings by starting the app again from its icon.

Needs what pad_drives_desktop.py needs, except for the sound server, and gnome-shell 50 with Ubuntu's dock, xwayland
and GTK 4 for Python. Install the package first, in a throwaway system:
    python3 gnome_tells_about_windows.py <a normal user>
Exits 0 when every check holds.
"""
import json
import os
import shutil
import signal
import subprocess
import sys
import time
from pathlib import Path

USER = sys.argv[1]
INSTALLED = Path("/usr/lib/controller-magic/controller-magic")
UUID = "controller-magic@gravenuance.github.io"

# The other script takes the program and the user from here.
sys.argv[1:] = [str(INSTALLED), USER]
import pad_drives_desktop as pads
from evdev import InputDevice, UInput
from evdev import ecodes as e
from pad_drives_desktop import becomes, check, logged, wait_for

DESKTOP = {**pads.ENVIRONMENT, "DBUS_SESSION_BUS_ADDRESS": pads.BUS, "XDG_CURRENT_DESKTOP": "ubuntu:GNOME",
           "XDG_SESSION_TYPE": "wayland", "LIBGL_ALWAYS_SOFTWARE": "1"}
SHELL_LOG = Path("/tmp/gnome-shell-test.log")
INTERFACE = "io.github.gravenuance.ControllerMagic"
# The first icon of the dock on the second screen, which starts at 1280, and a spot on that screen off the dock.
DOCK_ICON, SECOND_SCREEN = (1310, 60), (1800, 400)
# SIGUSR1 changes its title to Netflix.
WINDOW = """
import signal, gi
gi.require_version("Gtk", "4.0")
from gi.repository import Gio, GLib, Gtk
def show(app):
    window = Gtk.ApplicationWindow(application=app, title="{name}", default_width=400)
    GLib.unix_signal_add(GLib.PRIORITY_DEFAULT, signal.SIGUSR1, lambda: window.set_title("Netflix") or True)
    window.present()
app = Gtk.Application(application_id="test.{name}", flags=Gio.ApplicationFlags.NON_UNIQUE)
app.connect("activate", show)
app.run([])
"""


def run(*command: str) -> str:
    return subprocess.run([*pads.AS_USER, *command], env=DESKTOP, cwd="/", check=True, stdout=subprocess.PIPE, text=True).stdout


def js(code: str) -> object:
    """What the code returns inside GNOME Shell, which its unsafe mode allows."""
    answer = pads.busctl("call", "org.gnome.Shell", "/org/gnome/Shell", "org.gnome.Shell", "Eval", "s", f"(() => {{ {code} }})()")
    match answer:
        case [True, str(result)]:
            return json.loads(result) if result else None
        case _:
            raise RuntimeError(f"GNOME Shell couldn't run {code}: {answer}")


def answers_quickly() -> bool:
    asked = time.monotonic()
    js("return 0;")
    return time.monotonic() - asked < 0.1


def window(name: str, code: str) -> object:
    return js(f"const w = global.display.list_all_windows().find(w => w.get_wm_class() === 'test.{name}'); {code}")


def monitor_of(name: str) -> object:
    return window(name, "return w.get_monitor();")


def bring_up(name: str) -> None:
    window(name, "w.activate(global.get_current_time());")
    becomes_front(name)


def open_window(name: str) -> subprocess.Popen[bytes]:
    program = subprocess.Popen(
        [*pads.AS_USER, "/usr/bin/python3", "-c", WINDOW.format(name=name)],
        env={**DESKTOP, "WAYLAND_DISPLAY": "wayland-0"}, cwd="/", stderr=subprocess.DEVNULL)
    if not becomes_front(name):
        raise RuntimeError(f"the window {name} didn't open")
    return program


def becomes_front(name: str) -> bool:
    return bool(wait_for(lambda: js("return global.display.focus_window?.get_wm_class() ?? null") == f"test.{name}"))


def point_at(place: tuple[int, int]) -> None:
    """The Shell without a screen of its own reads no mice, so its own virtual one stands in for the app's."""
    def arrives() -> bool:
        # The first jump to another screen stops at the edge.
        js(f"testMouse.notify_absolute_motion(global.get_current_time() * 1000, {place[0]}, {place[1]});")
        return js("return global.get_pointer().slice(0, 2)") == list(place)

    if not wait_for(arrives):
        raise RuntimeError(f"the cursor didn't get to {place}")


def click() -> None:
    js("testMouse.notify_button(global.get_current_time() * 1000, 1, 1);")
    js("testMouse.notify_button(global.get_current_time() * 1000, 1, 0);")


def start_gnome() -> list[subprocess.Popen[bytes]]:
    # The other script can have left its own.
    shutil.rmtree(pads.RUNTIME, ignore_errors=True)
    pads.RUNTIME.mkdir(mode=0o700)
    shutil.chown(pads.RUNTIME, USER, USER)
    quiet = {"stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL, "cwd": "/", "env": DESKTOP}
    bus = subprocess.Popen([*pads.AS_USER, "dbus-daemon", "--session", f"--address={pads.BUS}", "--nofork", "--nopidfile"], **quiet)
    if not wait_for((pads.RUNTIME / "bus").exists):
        raise RuntimeError("the session bus didn't start")
    for schema, key, value in (("org.gnome.shell", "enabled-extensions", "['ubuntu-dock@ubuntu.com']"),
                               ("org.gnome.shell", "welcome-dialog-last-shown-version", "'99'"),
                               ("org.gnome.shell", "favorite-apps", "['test.docked.desktop']"),
                               ("org.gnome.shell.extensions.dash-to-dock", "multi-monitor", "true")):
        run("gsettings", "set", schema, key, value)
    entry = pads.HOME / ".local/share/applications/test.docked.desktop"
    run("mkdir", "-p", str(entry.parent))
    entry.write_text("[Desktop Entry]\nType=Application\nName=docked\nExec=false\nStartupWMClass=test.docked\n", encoding="utf-8")
    with SHELL_LOG.open("wb") as log:
        shell = subprocess.Popen(
            [*pads.AS_USER, "gnome-shell", "--headless", "--unsafe-mode", "--virtual-monitor", "1280x800", "--virtual-monitor", "1024x768"],
            stdout=log, stderr=log, cwd="/", env=DESKTOP)
    if not wait_for(lambda: pads.busctl("call", "org.gnome.Shell", "/org/gnome/Shell", "org.gnome.Shell", "Eval", "s",
                                        "Main.layoutManager._startingUp") == [True, "false"], 30):
        raise RuntimeError("GNOME Shell didn't start")
    js("""Main.overview.hide();
          const {Clutter} = imports.gi;
          globalThis.testMouse = Clutter.get_default_backend().get_default_seat()
              .create_virtual_device(Clutter.InputDeviceType.POINTER_DEVICE);""")
    # Just started, it can take longer to answer than the app waits, which the app rightly logs.
    if not wait_for(lambda: all(answers_quickly() for _ in range(10)), 30):
        raise RuntimeError("GNOME Shell stays busy")
    return [shell, bus]


def start_app(program: Path = INSTALLED) -> subprocess.Popen[bytes]:
    authority = wait_for(lambda: next(pads.RUNTIME.glob(".mutter-Xwaylandauth.*"), None))
    app = subprocess.Popen(["setsid", *pads.AS_USER, str(program)], cwd="/", stderr=subprocess.DEVNULL,
                           env={**DESKTOP, "DISPLAY": ":0", "XAUTHORITY": str(authority)})
    if not wait_for(pads.find_device):
        raise RuntimeError(f"the app didn't start (exit code {app.poll()}): {pads.LOG.read_text(encoding='utf-8')[-1000:]}")
    return app


def stop_app(app: subprocess.Popen[bytes]) -> None:
    app.terminate()
    app.wait(pads.WAIT)


def logged_times(text: str, count: int) -> bool:
    return bool(wait_for(lambda: pads.LOG.read_text(encoding="utf-8").count(text) == count))


def enabled() -> bool:
    return UUID in run("gsettings", "get", "org.gnome.shell", "enabled-extensions")


def works_again(pad: UInput, device: InputDevice) -> bool:
    """After a full-screen window, where the app ignores a press that began before it took the pad back."""
    return bool(wait_for(lambda: pads.press(pad, device, e.BTN_SOUTH) == pads.CLICK))


def check_fullscreen(pad: UInput, device: InputDevice) -> None:
    open_window("game")
    check("the pad clicks in a window", pads.press(pad, device, e.BTN_SOUTH) == pads.CLICK)
    window("game", "w.make_fullscreen();")
    check("a fullscreen game gets the pad to itself", logged("suspended for fullscreen window of python3 (class test.game)"))
    check("so it doesn't click", pads.press(pad, device, e.BTN_SOUTH) == [])
    js("Main.overview.show();")
    check("over the game, GNOME's overview gets the pad back", logged_times("input resumed", 1) and works_again(pad, device))
    js("Main.overview.hide();")
    check("until it closes", logged_times("input suspended", 2))
    window("game", "w.unmake_fullscreen();")
    check("and a game that leaves full screen gives it back", logged_times("input resumed", 2) and works_again(pad, device))

    video = open_window("video")
    check("B is Backspace in a window", pads.press(pad, device, e.BTN_EAST) == [(e.KEY_BACKSPACE, 1), (e.KEY_BACKSPACE, 0)])
    window("video", "w.make_fullscreen();")
    logged_times("input suspended", 3)
    video.send_signal(signal.SIGUSR1)
    check("a fullscreen window that turns out to be a streaming service gives the pad back",
          logged_times("input resumed", 3))
    check("where B leaves full screen", pads.press(pad, device, e.BTN_EAST) == [(e.KEY_ESC, 1), (e.KEY_ESC, 0)])
    window("video", "w.unmake_fullscreen();")


def check_dock(pad: UInput, device: InputDevice) -> None:
    open_window("docked")
    window("docked", "w.move_to_monitor(0);")
    open_window("other")
    window("other", "w.move_to_monitor(0);")
    point_at(DOCK_ICON)
    pads.press(pad, device, e.BTN_SOUTH)
    check("a click on the dock leaves the window in use where it is", monitor_of("other") == 0)
    click()
    check("a window the dock brings up", becomes_front("docked"))
    check("comes to the cursor's screen", becomes(lambda: monitor_of("docked"), 1))
    check("alone", monitor_of("other") == 0)

    bring_up("other")
    js("Main.panel.statusArea.quickSettings.menu.open();")
    # It has no place until it is drawn.
    x, y = wait_for(lambda: js("""const place = Main.panel.statusArea.quickSettings.menu.actor.get_transformed_position();
                                  return place.every(Number.isFinite) ? place : null;"""))
    point_at((int(x) + 40, int(y) + 60))
    pads.press(pad, device, e.BTN_SOUTH)
    js("Main.panel.closeQuickSettings();")
    bring_up("docked")
    check("so does one a menu of the top bar brings up", becomes(lambda: monitor_of("docked"), 0))

    bring_up("other")
    point_at(SECOND_SCREEN)
    pads.press(pad, device, e.BTN_SOUTH)
    bring_up("docked")
    time.sleep(0.5)
    check("one brought up without the dock stays", monitor_of("docked") == 0)


def check_wheel(pad: UInput, device: InputDevice) -> None:
    def wheel_screen() -> object:
        return js(f"""const w = global.display.list_all_windows().concat(global.get_window_actors().map(a => a.meta_window))
                          .find(w => w.get_title() === '{pads.WHEEL}' && !w.is_hidden()); return w ? w.get_monitor() : null;""")

    for place, screen in ((SECOND_SCREEN, 1), ((600, 500), 0)):
        point_at(place)
        pads.press(pad, device, e.BTN_THUMBL)
        check(f"the keyboard wheel opens on the cursor's screen, number {screen}", becomes(wheel_screen, screen), wheel_screen())
        pads.press(pad, device, e.BTN_THUMBL)


def check_strangers() -> None:
    for method in ("Cursor", "Windows"):
        refused = subprocess.run([*pads.AS_USER, "busctl", f"--address={pads.BUS}", "call", "org.gnome.Shell",
                                  f"/{INTERFACE.replace('.', '/')}", f"{INTERFACE}.Shell", method],
                                 env=DESKTOP, cwd="/", check=False, capture_output=True, text=True)
        check(f"another program gets no answer to {method}", "Access denied" in refused.stderr, refused.stderr.strip())


def check_impostor() -> None:
    copy = Path(shutil.copytree(INSTALLED.parent, "/opt/another-app")) / INSTALLED.name
    app = start_app(copy)
    check("nor does a program that calls itself Controller Magic",
          bool(wait_for(lambda: f"not answering {copy}" in SHELL_LOG.read_text(encoding="utf-8", errors="replace"))))
    stop_app(app)


def check_turning_off(pad: UInput) -> None:
    app = start_app()
    device = pads.find_device()
    logged_times("ShellExtension: connected", 2)
    window("game", "w.make_fullscreen(); w.activate(global.get_current_time());")
    check("a fullscreen window in front at the start counts too", logged_times("input suspended", 4))
    run("gnome-extensions", "disable", UUID)
    check("turned off, the pad works everywhere", logged_times("input resumed", 4) and works_again(pad, device))
    pads.press(pad, device, e.BTN_THUMBL)
    check("and the wheel opens without it", logged("ShellExtension: gone for now"))
    stop_app(app)
    app = start_app()
    time.sleep(2)
    check("a later start leaves it off", not enabled())
    run("gnome-extensions", "enable", UUID)
    check("and turned on again, it works at once", logged_times("ShellExtension: connected", 3))
    stop_app(app)


def check_app_icon() -> None:
    """What a click on the app's icon in the app grid does, for a running copy without a window."""
    def front() -> object:
        return js("""const window = global.display.focus_window;
                     return window && [window.get_title(),
                                       imports.gi.Shell.WindowTracker.get_default().get_window_app(window)?.get_id() ?? null];""")

    app = start_app()
    logged_times("ShellExtension: connected", 4)
    bring_up("docked")
    js(f"imports.gi.Shell.AppSystem.get_default().lookup_app('{INTERFACE}.desktop').activate();")
    check("a click on the app's icon opens Settings in front, under the app's own name",
          becomes(front, [pads.WINDOW, f"{INTERFACE}.desktop"]), front())
    check("without a second copy", becomes(lambda: pads.copies(), [str(app.pid)]), pads.copies())
    stop_app(app)


def main() -> None:
    pads.give_access()
    servers = start_gnome()
    check("the extension is off at first", not enabled())
    app = start_app()
    pad = pads.plug()
    check("the app's first start turns it on", logged("ShellExtension: turned on") and bool(wait_for(enabled)))
    check("and it answers", logged("ShellExtension: connected"))
    device = pads.find_device()
    # Until the pad is found.
    wait_for(lambda: pads.press(pad, device, e.BTN_SOUTH) == pads.CLICK)
    check_fullscreen(pad, device)
    check_dock(pad, device)
    check_wheel(pad, device)
    check_strangers()
    stop_app(app)
    check_impostor()
    check_turning_off(pad)
    check_app_icon()

    log = pads.LOG.read_text(encoding="utf-8")
    print(log, flush=True)
    check("the app's log has no errors", "[Error]" not in log and "[Warning]" not in log)
    shell_log = [line for line in SHELL_LOG.read_text(encoding="utf-8", errors="replace").splitlines() if UUID in line]
    check("and the Shell's nothing else about the extension", len(shell_log) == 1, shell_log)
    for server in servers:
        server.terminate()


if __name__ == "__main__":
    os.umask(0o022)
    main()
    print(f"{len(pads.failures)} failed" if pads.failures else "All checks passed")
    sys.exit(1 if pads.failures else 0)
