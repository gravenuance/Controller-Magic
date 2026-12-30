"""Runs the installed Linux app against a virtual Xbox pad and reads what its virtual mouse and keyboard do, what
happens to the volume and sound output, and what its tray menu and windows do on a virtual screen.

Needs root, udev, /dev/uinput, python3-evdev, PipeWire with pipewire-pulse and wireplumber, pactl, killall, Xvfb,
xwininfo, dbus-daemon, python3-dbus and python3-gi. It changes the test user's home folder and udev's runtime rules, so
run it only in a throwaway system, with the package installed:
    python3 pad_drives_desktop.py <a normal user>
Exits 0 when every check holds.
"""
import ctypes
import json
import os
import pwd
import re
import select
import shutil
import signal
import subprocess
import sys
import time
from collections.abc import Callable
from pathlib import Path

import evdev
import package
from evdev import ecodes as e

APP, USER = package.PROGRAM, sys.argv[1]
HOME = Path(pwd.getpwnam(USER).pw_dir)
PAD_NAME = "Microsoft X-Box 360 pad"
DEVICE_NAME = "Controller Magic"
RULE = Path("/run/udev/rules.d/71-controllermagic-test.rules")
LOG = HOME / ".cache/ControllerMagic/app.log"
LOCK = LOG.with_name("instance.lock")
# Every PulseAudio client makes this one, so also the pactl the app runs.
PULSE_COOKIE = HOME / ".config/pulse/cookie"
SETTINGS = HOME / ".config/ControllerMagic/settings.json"
AUTOSTART = HOME / ".config/autostart/controller-magic.desktop"
RUNTIME = Path("/run/controllermagic-test")
ENVIRONMENT = {"HOME": str(HOME), "PATH": "/usr/bin:/bin", "XDG_RUNTIME_DIR": str(RUNTIME)}
# What only a login to a desktop sets, so not every start gets it.
DISPLAY = ":99"
BUS = f"unix:path={RUNTIME}/bus"
DESKTOP = {"DISPLAY": DISPLAY, "DBUS_SESSION_BUS_ADDRESS": BUS}
WATCHER = "org.kde.StatusNotifierWatcher"
WINDOW = "Controller Magic Settings"
WHEEL = "Controller Magic keyboard"
TOAST = "Controller Magic sound"
AS_USER = ["setpriv", "--reuid", USER, "--regid", USER, "--init-groups"]
WAIT = 10
CLICK = [(e.BTN_LEFT, 1), (e.BTN_LEFT, 0)]
failures = []


def check(what: str, ok: bool, detail: object = "") -> None:
    print(f"{'PASS' if ok else 'FAIL'}  {what}{f'  [{detail}]' if detail != '' else ''}", flush=True)
    if not ok:
        failures.append(what)


def wait_for(condition: Callable[[], object], seconds: float = WAIT) -> object:
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        if value := condition():
            return value
        time.sleep(0.02)
    return None


def becomes(read_value: Callable[[], object], expected: object) -> bool:
    return bool(wait_for(lambda: read_value() == expected, 2))


def logged(text: str) -> bool:
    return bool(wait_for(lambda: text in LOG.read_text(encoding="utf-8"), 5))


def give_access() -> None:
    """Stands in for the access a desktop login or the installer gives the user."""
    RULE.parent.mkdir(parents=True, exist_ok=True)
    # uinput too, as udev puts back its permissions when another system on the same kernel starts.
    RULE.write_text(f'KERNEL=="event*", SUBSYSTEM=="input", ATTRS{{name}}=="{PAD_NAME}", OWNER="{USER}"\n'
                    f'KERNEL=="uinput", OWNER="{USER}"\n')
    subprocess.run(["udevadm", "control", "--reload"], check=True)
    subprocess.run(["setfacl", "-m", f"u:{USER}:rw", "/dev/uinput"], check=True)


def start(desktop: bool = True) -> subprocess.Popen[str]:
    """The app in a terminal session of its own, with only the environment a login sets."""
    environment = {**ENVIRONMENT, **DESKTOP} if desktop else ENVIRONMENT
    return subprocess.Popen(["setsid", *AS_USER, str(APP)], env=environment, cwd="/", stderr=subprocess.PIPE, text=True)


def busctl(*arguments: str) -> object:
    result = subprocess.run([*AS_USER, "busctl", f"--address={BUS}", "--json=short", "--", *arguments], env=ENVIRONMENT, cwd="/",
                            check=False, capture_output=True, text=True)
    return json.loads(result.stdout or "{}").get("data") if result.returncode == 0 else None


def start_desktop() -> list[subprocess.Popen[bytes]]:
    """A screen without a window manager, and a session bus with a desktop that shows tray icons."""
    script = Path(__file__).with_name("tray_watcher.py")
    quiet = {"stdout": subprocess.DEVNULL, "cwd": "/", "env": {**ENVIRONMENT, **DESKTOP}}
    servers = [subprocess.Popen([*AS_USER, "Xvfb", DISPLAY, "-screen", "0", "1280x800x24"], stderr=subprocess.DEVNULL, **quiet),
               subprocess.Popen([*AS_USER, "dbus-daemon", "--session", f"--address={BUS}", "--nofork", "--nopidfile"], **quiet)]
    if not wait_for(lambda: (RUNTIME / "bus").exists() and Path("/tmp/.X11-unix/X99").exists()):
        raise RuntimeError("the screen or the session bus didn't start")
    # Through standard input, as the user can't read every folder this can be in.
    with script.open("rb") as source:
        servers.append(subprocess.Popen([*AS_USER, "/usr/bin/python3", "-"], stdin=source, **quiet))
    if not wait_for(lambda: tray_icons() is not None):
        raise RuntimeError("the stand-in for the desktop's tray didn't start")
    return servers


def tray_icons() -> list[str] | None:
    return busctl("get-property", WATCHER, "/StatusNotifierWatcher", WATCHER, "RegisteredStatusNotifierItems")


def tray_property(name: str) -> object:
    icons = tray_icons()
    return busctl("get-property", icons[0], "/StatusNotifierItem", "org.kde.StatusNotifierItem", name) if icons else None


def menu_items() -> dict[str, int]:
    """The tray menu's labels, in order, and the numbers they are clicked by."""
    icons, path = tray_icons(), tray_property("Menu")
    if not icons or not path:
        return {}
    layout = busctl("call", icons[0], path, "com.canonical.dbusmenu", "GetLayout", "iias", "0", "-1", "0")
    if not layout:
        return {}
    items = [child["data"] for child in layout[1][2]]
    return {item[1]["label"]["data"]: item[0] for item in items if item[1].get("label", {}).get("data")}


def click(label: str) -> None:
    busctl("call", tray_icons()[0], tray_property("Menu"), "com.canonical.dbusmenu", "Event", "isvu",
           str(menu_items()[label]), "clicked", "s", "", "0")


def xwininfo(name: str) -> str:
    return subprocess.run(["xwininfo", "-display", DISPLAY, "-name", name], check=False, capture_output=True, text=True).stdout


def window_details(name: str) -> dict[str, str]:
    """What xwininfo tells about the window while it is on the screen, or nothing."""
    seen = xwininfo(name)
    return dict(re.findall(r"^ +([^:\n]+): +(.+)$", seen, re.MULTILINE)) if "IsViewable" in seen else {}


def window_place(name: str) -> str | None:
    """The size and place of the window while it is on the screen."""
    details = window_details(name)
    return "{Width}x{Height}+{Absolute upper-left X}+{Absolute upper-left Y}".format(**details) if details else None


class Screen:
    """What xwininfo can't tell about a window: where it takes the mouse, its colours, and who has the keyboard."""

    INPUT_SHAPE, ALL_PLANES, Z_PIXMAP = 2, ctypes.c_ulong(-1), 2

    def __init__(self) -> None:
        self.x11, self.xext = ctypes.CDLL("libX11.so.6"), ctypes.CDLL("libXext.so.6")
        self.x11.XOpenDisplay.restype = self.x11.XGetImage.restype = ctypes.c_void_p
        self.x11.XGetPixel.restype = ctypes.c_ulong
        self.xext.XShapeGetRectangles.restype = ctypes.c_void_p
        self.display = ctypes.c_void_p(self.x11.XOpenDisplay(DISPLAY.encode()))

    def window(self, name: str) -> ctypes.c_ulong:
        return ctypes.c_ulong(int(re.search(r"Window id: (0x[0-9a-f]+)", xwininfo(name))[1], 16))

    def takes_mouse(self, name: str) -> bool:
        count, order = ctypes.c_int(-1), ctypes.c_int()
        self.xext.XShapeGetRectangles(self.display, self.window(name), self.INPUT_SHAPE, ctypes.byref(count), ctypes.byref(order))
        return count.value != 0

    def colour(self, name: str, x: int, y: int) -> tuple[int, int, int]:
        image = ctypes.c_void_p(
            self.x11.XGetImage(self.display, self.window(name), x, y, 1, 1, self.ALL_PLANES, self.Z_PIXMAP))
        pixel = self.x11.XGetPixel(image, 0, 0)
        self.x11.XDestroyImage(image)
        return pixel >> 16 & 0xFF, pixel >> 8 & 0xFF, pixel & 0xFF

    def has_focus(self, name: str) -> bool:
        focus, revert = ctypes.c_ulong(), ctypes.c_int()
        self.x11.XGetInputFocus(self.display, ctypes.byref(focus), ctypes.byref(revert))
        return focus.value == self.window(name).value


def pactl(*arguments: str) -> str:
    return subprocess.run([*AS_USER, "pactl", *arguments], env=ENVIRONMENT, cwd="/", stdout=subprocess.PIPE, text=True,
                          check=True).stdout.strip()


def default_output() -> str:
    return pactl("get-default-sink")


def start_sound() -> list[subprocess.Popen[bytes]]:
    """A sound server with two outputs that play to nowhere, "desk" being the default one."""
    RUNTIME.mkdir(mode=0o700, exist_ok=True)
    shutil.chown(RUNTIME, USER, USER)
    servers = []
    for name, socket in (("pipewire", "pipewire-0"), ("wireplumber", None), ("pipewire-pulse", "pulse/native")):
        servers.append(subprocess.Popen([*AS_USER, name], env={**ENVIRONMENT, "XDG_STATE_HOME": str(RUNTIME)}, cwd="/",
                                        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL))
        if socket and not wait_for((RUNTIME / socket).exists):
            raise RuntimeError(f"{name} didn't start")
    for name, description in (("desk", "Desk"), ("tv", "TV é")):
        pactl("load-module", "module-null-sink", f"sink_name={name}", f"sink_properties='device.description=\"{description}\"'")
    # PipeWire can answer before the new outputs are there.
    if not wait_for(lambda: {"desk", "tv"} <= set(pactl("list", "short", "sinks").split())):
        raise RuntimeError("the sound server didn't make the test outputs")
    pactl("set-default-sink", "desk")
    if not becomes(default_output, "desk"):
        raise RuntimeError("the sound server didn't take the default output")
    return servers


def plug() -> evdev.UInput:
    axis = evdev.AbsInfo(0, -32768, 32767, 16, 128, 0)
    trigger = evdev.AbsInfo(0, 0, 255, 0, 0, 0)
    dpad = evdev.AbsInfo(0, -1, 1, 0, 0, 0)
    keys = [e.BTN_SOUTH, e.BTN_EAST, e.BTN_NORTH, e.BTN_WEST, e.BTN_TL, e.BTN_TR, e.BTN_SELECT, e.BTN_START, e.BTN_MODE,
            e.BTN_THUMBL, e.BTN_THUMBR]
    axes = [(a, axis) for a in (e.ABS_X, e.ABS_Y, e.ABS_RX, e.ABS_RY)]
    axes += [(e.ABS_Z, trigger), (e.ABS_RZ, trigger), (e.ABS_HAT0X, dpad), (e.ABS_HAT0Y, dpad)]
    return evdev.UInput({e.EV_KEY: keys, e.EV_ABS: axes},
                        name=PAD_NAME, vendor=0x045E, product=0x028E, version=0x110)


def copies() -> list[str]:
    return subprocess.run(["pidof", APP.name], check=False, stdout=subprocess.PIPE, text=True).stdout.split()


def set_pad(pad: evdev.UInput, kind: int, code: int, value: int) -> None:
    pad.write(kind, code, value)
    pad.syn()


def find_device() -> evdev.InputDevice | None:
    for path in evdev.list_devices():
        device = evdev.InputDevice(path)
        if device.name == DEVICE_NAME:
            return device
        device.close()
    return None


def read(device: evdev.InputDevice, seconds: float,
         until: Callable[[evdev.InputEvent], bool] | None = None) -> list[evdev.InputEvent]:
    """Every event in that time, or up to the one that `until` accepts or the device's removal."""
    events, end = [], time.monotonic() + seconds
    while (left := end - time.monotonic()) > 0:
        if select.select([device], [], [], left)[0]:
            try:
                batch = list(device.read())
            except OSError:  # Gone; what it hadn't delivered yet went with it.
                break
            for event in batch:
                events.append(event)
                if until and until(event):
                    return events
    return events


def keys(events: list[evdev.InputEvent]) -> list[tuple[int, int]]:
    return [(event.code, event.value) for event in events if event.type == e.EV_KEY]


def total(events: list[evdev.InputEvent], axis: int) -> int:
    return sum(event.value for event in events if event.type == e.EV_REL and event.code == axis)


def press(pad: evdev.UInput, device: evdev.InputDevice, button: int) -> list[tuple[int, int]]:
    """Presses the button and returns the key changes that follow."""
    set_pad(pad, e.EV_KEY, button, 1)
    time.sleep(0.1)
    set_pad(pad, e.EV_KEY, button, 0)
    return keys(read(device, 0.5))


def settle(device: evdev.InputDevice) -> None:
    """Gives the app time to see the pad's last change, and drops what it sent until then."""
    read(device, 0.15)


def check_input(pad: evdev.UInput, device: evdev.InputDevice) -> None:
    set_pad(pad, e.EV_ABS, e.ABS_X, 32767)
    read(device, WAIT, lambda event: event.type == e.EV_REL)
    moves = read(device, 1)
    set_pad(pad, e.EV_ABS, e.ABS_X, 0)
    rate = sum(event.type == e.EV_SYN for event in moves)
    check("stick right moves the cursor right", total(moves, e.REL_X) > 0, f"{total(moves, e.REL_X)} px in 1 s")
    check("and not up or down", total(moves, e.REL_Y) == 0)
    check("smoothly, at about 125 steps a second", rate > 90, rate)

    settle(device)
    set_pad(pad, e.EV_ABS, e.ABS_Y, -32768)
    moves = read(device, 0.5)
    set_pad(pad, e.EV_ABS, e.ABS_Y, 0)
    check("stick up moves the cursor up", total(moves, e.REL_Y) < 0, total(moves, e.REL_Y))
    settle(device)
    check("a stick let go of stops it", not read(device, 0.5))

    set_pad(pad, e.EV_ABS, e.ABS_RY, -32768)
    scroll = read(device, 0.5)
    set_pad(pad, e.EV_ABS, e.ABS_RY, 0)
    fine, notches = total(scroll, e.REL_WHEEL_HI_RES), total(scroll, e.REL_WHEEL)
    check("right stick up scrolls up", fine > 0, fine)
    check("with a whole notch for every 120 steps", notches == fine // 120, notches)
    settle(device)

    check("A is the left button", press(pad, device, e.BTN_SOUTH) == CLICK)
    check("X is the right button", press(pad, device, e.BTN_X) == [(e.BTN_RIGHT, 1), (e.BTN_RIGHT, 0)])
    check("Start is Enter", press(pad, device, e.BTN_START) == [(e.KEY_ENTER, 1), (e.KEY_ENTER, 0)])
    check("the right stick's button is Ctrl+click", press(pad, device, e.BTN_THUMBR) ==
          [(e.KEY_LEFTCTRL, 1), (e.BTN_LEFT, 1), (e.BTN_LEFT, 0), (e.KEY_LEFTCTRL, 0)])


def check_floats(screen: Screen, name: str) -> None:
    check("above other windows, whatever the desktop does", window_details(name).get("Override Redirect State") == "yes")
    check("letting the mouse through", not screen.takes_mouse(name))
    check("without taking the keyboard", not screen.has_focus(name))


def check_wheel(pad: evdev.UInput, device: evdev.InputDevice, screen: Screen) -> None:
    unlit, lit = (20, 22, 27), (200, 141, 53)
    press(pad, device, e.BTN_THUMBL)
    check("the left stick's button opens the wheel in the middle", becomes(lambda: window_place(WHEEL), "600x600+340+100"),
          window_place(WHEEL))
    check_floats(screen, WHEEL)
    check("with its keys drawn", becomes(lambda: screen.colour(WHEEL, 288, 160), unlit), screen.colour(WHEEL, 288, 160))
    set_pad(pad, e.EV_ABS, e.ABS_Y, -32768)
    check("the stick lights the key it points at", becomes(lambda: screen.colour(WHEEL, 288, 160), lit),
          screen.colour(WHEEL, 288, 160))
    check("and A types it instead of clicking", press(pad, device, e.BTN_SOUTH) == [(e.KEY_E, 1), (e.KEY_E, 0)])
    set_pad(pad, e.EV_ABS, e.ABS_Y, 0)
    check("the key goes dark again", becomes(lambda: screen.colour(WHEEL, 288, 160), unlit), screen.colour(WHEEL, 288, 160))
    press(pad, device, e.BTN_THUMBL)
    check("the button closes the wheel", becomes(lambda: window_place(WHEEL), None))
    check("and A clicks again", press(pad, device, e.BTN_SOUTH) == CLICK)


def hold(pad: evdev.UInput, trigger: int, direction: int, seconds: float = 0.1) -> None:
    """Holds the trigger, and the D-pad up (-1) or down (1) for that long."""
    for code, value, pause in ((trigger, 255, 0.1), (e.ABS_HAT0Y, direction, seconds), (e.ABS_HAT0Y, 0, 0.1), (trigger, 0, 0.1)):
        set_pad(pad, e.EV_ABS, code, value)
        time.sleep(pause)


def volumes(sink: str) -> list[int]:
    return [int(value) for value in re.findall(r": (\d+) /", pactl("get-sink-volume", sink))]


def check_sound(pad: evdev.UInput, screen: Screen) -> None:
    pactl("set-sink-volume", "desk", "32768", "16384")
    hold(pad, e.ABS_Z, -1)
    check("L2 and D-pad up turn the volume up", becomes(lambda: volumes("desk"), [36700, 18350]), volumes("desk"))
    check("which shows at the bottom of the screen", becomes(lambda: window_place(TOAST), "694x76+293+692"), window_place(TOAST))
    check_floats(screen, TOAST)
    check("and goes away by itself", wait_for(lambda: window_place(TOAST) is None, 5) is True)
    hold(pad, e.ABS_Z, 1)
    check("and down again, keeping the balance", becomes(lambda: volumes("desk"), [32768, 16384]), volumes("desk"))
    hold(pad, e.ABS_Z, -1, 2.5)
    check("held, it goes up to 100% and no further", becomes(lambda: volumes("desk"), [65536, 32768]), volumes("desk"))
    pactl("set-sink-mute", "desk", "1")
    hold(pad, e.ABS_Z, -1)
    check("turning it up ends mute", becomes(lambda: pactl("get-sink-mute", "desk"), "Mute: no"))
    check("the other output keeps its volume", volumes("tv") == [65536, 65536], volumes("tv"))

    hold(pad, e.ABS_RZ, 1)
    check("R2 and D-pad down switch to the other output", becomes(default_output, "tv"))
    check("the log has its name", logged("switched sound output to 'TV é'"))
    check("and the screen too", bool(wait_for(lambda: window_place(TOAST), 1)))
    hold(pad, e.ABS_RZ, -1)
    check("and up switches back", becomes(default_output, "desk"))


def ask(signal_name: str) -> None:
    """Sends the signal the way the user would."""
    subprocess.run([*AS_USER, "killall", f"-{signal_name}", APP.name], check=True)


def check_pause(pad: evdev.UInput, device: evdev.InputDevice) -> None:
    set_pad(pad, e.EV_KEY, e.BTN_SOUTH, 1)
    held = read(device, 2, lambda event: event.type == e.EV_KEY)
    ask("USR1")
    check("the pause signal pauses it", logged("Paused"))
    check("and releases a held mouse button", keys(held + read(device, 0.5)) == CLICK)
    set_pad(pad, e.EV_KEY, e.BTN_SOUTH, 0)
    check("paused, it leaves the pad alone", press(pad, device, e.BTN_SOUTH) == [])
    ask("USR1")
    check("a second one resumes it", logged("Resumed"))
    read(device, 0.5)  # It looks every 250 ms while paused.
    check("and the pad works again", press(pad, device, e.BTN_SOUTH) == CLICK)


def open_settings() -> None:
    click("Settings...")
    if not wait_for(lambda: window_place(WINDOW)):
        raise RuntimeError("the Settings window didn't open")


def check_tray(pad: evdev.UInput, device: evdev.InputDevice) -> None:
    running = ["Settings...", "Pause", "Restart", "Exit"]
    check("there is one tray icon", wait_for(lambda: len(tray_icons()) == 1) is True, tray_icons())
    check("with the menu of the Windows version", becomes(lambda: list(menu_items()), running), list(menu_items()))
    check("and a picture", bool(tray_property("IconPixmap")))
    click("Pause")
    check("Pause pauses it", becomes(lambda: "Resume" in menu_items(), True) and press(pad, device, e.BTN_SOUTH) == [])
    ask("USR1")
    check("and a resume from outside shows in the menu", becomes(lambda: list(menu_items()), running), list(menu_items()))
    read(device, 0.5)
    click("Settings...")
    check("Settings opens the window in the middle of the screen", becomes(lambda: window_place(WINDOW), "684x360+298+220"),
          window_place(WINDOW))
    check("while the pad keeps working", press(pad, device, e.BTN_SOUTH) == CLICK)


def check_restart(app: subprocess.Popen[str], pad: evdev.UInput) -> None:
    # With the window still open.
    click("Restart")
    check("Restart in the menu ends it", app.wait(WAIT) == 0)
    device = wait_for(find_device)
    check("and starts a new copy", bool(device))
    check("with a tray icon of its own", bool(wait_for(lambda: "Restart" in menu_items())))
    check("and no window", window_place(WINDOW) is None)
    if not device:
        return
    check("which the pad drives", bool(wait_for(lambda: press(pad, device, e.BTN_SOUTH) == CLICK)))
    [copy] = map(int, copies())
    os.kill(copy, signal.SIGUSR2)
    os.kill(copy, signal.SIGTERM)
    check("ending it while it restarts", wait_for(lambda: not Path(f"/proc/{copy}").exists(), 5) is True)
    time.sleep(1)
    check("leaves no new copy", copies() == [])


def check_second_start() -> None:
    check("no window is open at first", window_place(WINDOW) is None)
    second = start()
    check("a second start opens the first one's Settings", bool(wait_for(lambda: window_place(WINDOW))))
    check("and exits quietly", second.wait(WAIT) == 0 and second.stderr.read() == "")
    alone = start(desktop=False)
    check("one outside the desktop says what it can't do", alone.wait(WAIT) == 0 and alone.stderr.read().count("\n") == 1)


def check_exit() -> None:
    app = start()
    if not wait_for(lambda: "Exit" in menu_items()):
        raise RuntimeError("the app has no tray menu")
    open_settings()
    click("Exit")
    check("Exit in the menu ends it", app.wait(WAIT) == 0)
    check("and takes the tray icon away", becomes(tray_icons, []))


def check_failed_restart() -> None:
    """As after the app was removed while it ran."""
    app = start()
    moved = APP.with_name("moved")
    if not wait_for(find_device):
        raise RuntimeError("the app didn't start")
    APP.rename(moved)
    app.send_signal(signal.SIGUSR2)
    check("a restart without the program exits with an error", app.wait(WAIT) == 1)
    moved.rename(APP)
    check("and logs it", "Couldn't start again" in LOG.read_text(encoding="utf-8"))


def check_lost_screen(screen: subprocess.Popen[bytes]) -> None:
    app = start()
    if not wait_for(lambda: "Exit" in menu_items()):
        raise RuntimeError("the app has no tray menu")
    screen.kill()
    check("losing the screen ends it", app.wait(WAIT) == 1)
    check("and logs why", "connection to the screen is lost" in LOG.read_text(encoding="utf-8"))


def check_unwritable_cache() -> None:
    """As after one run as root that kept the user's HOME."""
    LOCK.unlink()
    shutil.chown(LOG.parent, "root")
    LOG.parent.chmod(0o755)
    app = start()
    check("a cache folder it can't write to makes it exit", app.wait(WAIT) == 1)
    message = app.stderr.read()
    check("with one line that names the folder", message.count("\n") == 1 and str(LOG.parent) in message, message.strip())


def check_device(device: evdev.InputDevice) -> None:
    subprocess.run(["udevadm", "settle"], check=True)
    properties = subprocess.run(["udevadm", "info", "--query=property", device.path], capture_output=True, text=True,
                                check=True).stdout.splitlines()
    check("udev takes the device for a mouse", "ID_INPUT_MOUSE=1" in properties)
    check("and for a keyboard", "ID_INPUT_KEYBOARD=1" in properties)
    check("and not for a controller", "ID_INPUT_JOYSTICK=1" not in properties)


def files_at_home() -> set[Path]:
    return {path for path in HOME.rglob("*") if path.is_file()}


def check_files(before: set[Path]) -> None:
    entry = AUTOSTART.read_text() if AUTOSTART.exists() else ""
    check("it starts at login", f'Exec="{APP}"' in entry.splitlines())
    check("the settings are in the config folder", SETTINGS.exists())
    check("the log is in the cache folder", LOG.exists())
    leftovers = files_at_home() - before - {LOG, LOCK, SETTINGS, AUTOSTART, PULSE_COOKIE}
    check("and nothing else is left in the home folder", not leftovers, ", ".join(map(str, leftovers)))


def main() -> None:
    for folder in (".cache", ".config", ".local"):
        shutil.rmtree(HOME / folder, ignore_errors=True)
    before = files_at_home()

    # An earlier run can have left its access.
    shutil.chown("/dev/uinput", "root", "root")
    subprocess.run(["setfacl", "-b", "/dev/uinput"], check=True)
    refused = start()
    check("without access to uinput it says so and exits", refused.wait(WAIT) == 1)
    message = refused.stderr.read()
    check("in one line", message.count("\n") == 1 and "/dev/uinput" in message, message.strip())
    check("and doesn't set itself to start at login", not AUTOSTART.exists())

    give_access()
    servers = start_sound()
    screen, *others = start_desktop()
    servers += others
    app = start()
    device = wait_for(find_device)
    if not device:
        check("the app makes a virtual mouse", False, LOG.read_text() if LOG.exists() else "no log")
        return
    pad = plug()
    check_device(device)
    check_input(pad, device)
    screen_details = Screen()
    check_wheel(pad, device, screen_details)
    check_sound(pad, screen_details)
    check_pause(pad, device)
    check_tray(pad, device)
    settle(device)
    check_files(before)

    check("the first copy keeps running next to a second start", app.poll() is None)

    set_pad(pad, e.EV_KEY, e.BTN_SOUTH, 1)
    held = read(device, 2, lambda event: event.type == e.EV_KEY)
    app.send_signal(signal.SIGTERM)
    released = read(device, 2)
    check("the logout signal ends it", app.wait(WAIT) == 0)
    check("and releases a held mouse button", keys(held + released) == CLICK, keys(held + released))
    check("and its device is gone", wait_for(lambda: not find_device(), 2) is True)
    check("the log says so", "Controller Magic stopped" in LOG.read_text())

    killed = start(desktop=False)
    check("it starts without a desktop too", bool(wait_for(find_device)) and logged("No desktop here"))
    device = find_device()
    asked = start()
    check("where a second start can't open Settings and says so", asked.wait(WAIT) == 0 and asked.stderr.read().count("\n") == 1)
    check("where the pad works", bool(wait_for(lambda: press(pad, device, e.BTN_SOUTH) == CLICK)))
    press(pad, device, e.BTN_THUMBL)
    check("and the left stick's button leaves it that way", press(pad, device, e.BTN_SOUTH) == CLICK)
    killed.kill()
    killed.wait()
    after_kill = start()
    check("also after being killed", bool(wait_for(lambda: after_kill.poll() is None and find_device(), 5)))
    check("with its tray icon", bool(wait_for(lambda: "Restart" in menu_items())))
    check_second_start()
    check_restart(after_kill, pad)
    check_exit()

    log = LOG.read_text()
    print(log, flush=True)
    check("nothing else went wrong", log.count("[Error]") == 1 and "[Warning]" not in log)
    check_failed_restart()
    check_lost_screen(screen)
    check_unwritable_cache()
    for server in servers:
        server.terminate()


if __name__ == "__main__":
    main()
    print(f"{len(failures)} failed" if failures else "All checks passed")
    sys.exit(1 if failures else 0)
