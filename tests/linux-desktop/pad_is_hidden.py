"""Installs the Ubuntu package, logs a user in at the computer, and checks who can read an emulated DualSense while the
app runs: with hiding on, only the app. Then it updates and removes the package under the running app.

Needs root, systemd with logind, polkit, udev, acl, the vhci_hcd module and python3-evdev. It installs system files and
changes the user's home folder, so run it only in a throwaway system:
    python3 pad_is_hidden.py <the .deb> <a normal user>
Exits 0 when every check holds.
"""

import contextlib
import json
import pwd
import subprocess
import sys
import time
from collections.abc import Callable
from pathlib import Path

import evdev
import package
from emulated_usb import CROSS, DUALSENSE, KEYBOARD, UsbDevice, dualsense_report
from evdev import ecodes as e

DEB, USER = Path(sys.argv[1]).resolve(), sys.argv[2]
# Logged in nowhere, like a service or somebody over SSH.
STRANGER = "daemon"
HOME = Path(pwd.getpwnam(USER).pw_dir)
LOG = HOME / ".cache/ControllerMagic/app.log"
SETTINGS = HOME / ".config/ControllerMagic/settings.json"
UNIT = "controller-magic-pad.service"
SESSION, APP_UNIT = "controller-magic-test-session", "controller-magic-test"
DEVICE_NAME = "Controller Magic"
# What pad_hiding.py leaves while anything is hidden.
RECORD, RULE = Path("/run/controller-magic-hiding"), Path("/run/udev/rules.d/72-controller-magic-hide.rules")
PLAYSTATION_DRIVER = Path("/sys/bus/hid/drivers/playstation")
# What Steam's package adds, which opens a PlayStation pad's hidraw node to its user.
STEAM_RULE = Path("/run/udev/rules.d/60-controller-magic-test-steam.rules")
# Keeps the pad open and ends when it loses it.
READER = """
import os, sys
fd = os.open(sys.argv[1], os.O_RDONLY)
print("open", flush=True)
try:
    while os.read(fd, 256):
        pass
except OSError:
    pass
"""
failures = []


def check(what: str, ok: object, detail: object = "") -> None:
    print(f"{'PASS' if ok else 'FAIL'}  {what}{f'  [{detail}]' if detail != '' else ''}", flush=True)
    if not ok:
        failures.append(what)


def wait_for(condition: Callable[[], object], seconds: float = 15) -> object:
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        with contextlib.suppress(OSError):
            if value := condition():
                return value
        time.sleep(0.02)
    return None


def as_user(user: str) -> list[str]:
    return ["setpriv", "--reuid", user, "--regid", str(pwd.getpwnam(user).pw_gid), "--init-groups"]


def run(*command: str, user: str | None = None) -> subprocess.CompletedProcess[str]:
    return subprocess.run([*(as_user(user) if user else []), *command], check=False, capture_output=True, text=True, cwd="/")


def in_session(*command: str) -> subprocess.CompletedProcess[str]:
    """As a program the user starts on the desktop, which runs under the user's own systemd."""
    return run("systemd-run", f"--machine={USER}@.host", "--user", "--quiet", "--wait", "--pipe", "--collect", *command)


def allow_like_steam() -> None:
    STEAM_RULE.parent.mkdir(parents=True, exist_ok=True)
    STEAM_RULE.write_text('KERNEL=="hidraw*", ATTRS{idVendor}=="054c", MODE="0660", TAG+="uaccess"\n', encoding="utf-8")
    subprocess.run(["udevadm", "control", "--reload"], check=True)


def log_in() -> None:
    """A login at the computer itself, as the login screen makes it: udev then opens devices for this user."""
    subprocess.run(["systemd-run", "--quiet", f"--unit={SESSION}", "-p", "PAMName=login", "-p", f"User={USER}",
                    "-E", "XDG_SEAT=seat0", "-E", "XDG_VTNR=1", "-E", "XDG_SESSION_TYPE=wayland", "-E", "XDG_SESSION_CLASS=user",
                    "sleep", "infinity"], check=True)
    if not wait_for(lambda: f"ACTIVE_UID={pwd.getpwnam(USER).pw_uid}" in Path("/run/systemd/seats/seat0").read_text(encoding="utf-8")):
        raise RuntimeError(f"the login didn't become active: {run('loginctl').stdout}")
    if not wait_for(Path(f"/run/user/{pwd.getpwnam(USER).pw_uid}/bus").exists):
        raise RuntimeError("the user's own systemd didn't start")


def start_app() -> None:
    # One that has just ended can still be there for a moment.
    wait_for(lambda: "not-found" in run("systemctl", f"--machine={USER}@.host", "--user", "show", "-p", "LoadState", APP_UNIT).stdout)
    # Until its last process ends, like the unit GNOME makes for a program that starts at login: Restart makes a new one.
    subprocess.run(["systemd-run", f"--machine={USER}@.host", "--user", "--quiet", "--collect", f"--unit={APP_UNIT}",
                    "-p", "ExitType=cgroup",
                    "-E", f"XDG_CONFIG_HOME={HOME}/.config", "-E", f"XDG_CACHE_HOME={HOME}/.cache",
                    "/usr/bin/controller-magic"], check=True)


def app_processes() -> list[str]:
    return run("pgrep", "-u", USER, "-f", "^/usr/(bin|lib/controller-magic)/controller-magic").stdout.split()


def signal_app(name: str) -> None:
    subprocess.run(["systemctl", f"--machine={USER}@.host", "--user", "kill", f"--signal={name}", APP_UNIT], check=True)


def signal_reader(name: str) -> None:
    """The reader alone, as the whole service includes the step that gives the pad back."""
    subprocess.run(["systemctl", "kill", "--kill-whom=main", f"--signal={name}", UNIT], check=True)


def fail_next_restore() -> None:
    """Puts a script in the place of pad_hiding.py that fails once and puts the real one back."""
    script = package.FOLDER / "pad_hiding.py"
    real = script.with_suffix(".real")
    script.rename(real)
    script.write_text(f"import os\nos.replace({str(real)!r}, {str(script)!r})\nraise SystemExit('made to fail')\n", encoding="utf-8")


def is_active() -> bool:
    return run("systemctl", "is-active", UNIT).stdout.strip() == "active"


def readable(nodes: list[Path], user: str = USER) -> list[str]:
    """Those of the device files that this user can open."""
    return [node.name for node in nodes if run("dd", f"if={node}", "of=/dev/null", "count=0", user=user).returncode == 0]


def is_open(pad: UsbDevice) -> bool:
    """Whether a program can read it both ways. The kernel's PlayStation driver also makes nodes nobody but root can."""
    return {name.rstrip("0123456789") for name in readable(pad.nodes())} == {"event", "hidraw"}


def is_closed(pad: UsbDevice) -> bool:
    nodes = pad.nodes()
    return bool(nodes) and is_active() and not readable(nodes)


def watch(pad: UsbDevice) -> list[subprocess.Popen[str]]:
    """Programs of the user that have the pad open already, one for each of its device files."""
    readers = [subprocess.Popen([*as_user(USER), sys.executable, "-c", READER, str(node)], stdout=subprocess.PIPE, text=True, cwd="/")
               for node in pad.nodes() if readable([node])]
    check("and have it open", readers and all(reader.stdout.readline() == "open\n" for reader in readers))
    return readers


def clicks(pad: UsbDevice) -> bool:
    """Whether a press on the pad comes out of the app's virtual mouse."""
    device = next((device for device in map(evdev.InputDevice, evdev.list_devices()) if device.name == DEVICE_NAME), None)
    if device is None:
        return False
    with contextlib.closing(device):
        for _ in range(5):
            pad.report = dualsense_report(CROSS)
            time.sleep(0.15)
            pad.report = dualsense_report()
            time.sleep(0.15)
            with contextlib.suppress(BlockingIOError):
                if any(event.code == e.BTN_LEFT for event in device.read()):
                    return True
    return False


def timed(what: str, condition: Callable[[], object]) -> None:
    start = time.monotonic()
    ok = wait_for(condition)
    check(what, ok, f"{time.monotonic() - start:.1f} s" if ok else run("systemctl", "status", UNIT).stdout)


def check_who_may_start_it() -> None:
    def refused(result: subprocess.CompletedProcess[str]) -> bool:
        return result.returncode != 0 and not is_active()

    check("somebody who isn't at the computer can't hide it",
          refused(run("systemctl", "--no-ask-password", "start", UNIT, user=STRANGER)))
    check("the user can't have the service run something else",
          refused(in_session("systemd-run", "--no-ask-password", f"--unit={UNIT}", "true")))
    changed = in_session("systemctl", "--no-ask-password", "--runtime", "set-property", UNIT, "CPUWeight=1")
    check("the user can't change the service", changed.returncode != 0, changed.stderr.strip())
    # As after a half-finished removal: then only the rule can refuse a unit of the user's own making.
    installed = Path("/usr/lib/systemd/system", UNIT)
    unit = installed.read_bytes()
    installed.unlink()
    subprocess.run(["systemctl", "daemon-reload"], check=True)
    made_up = in_session("systemd-run", "--no-ask-password", f"--unit={UNIT}", "true")
    check("not even without the real service", refused(made_up), made_up.stderr.strip())
    installed.write_bytes(unit)
    subprocess.run(["systemctl", "daemon-reload"], check=True)
    check("the user can't start other services", in_session("systemctl", "--no-ask-password", "start", "fstrim.service").returncode != 0)


def check_hiding(pad: UsbDevice, keyboard: UsbDevice) -> None:
    check("without the app, the user's programs can read the pad", wait_for(lambda: is_open(pad)), readable(pad.nodes()))
    check_who_may_start_it()
    readers = watch(pad)
    keyboard_before = keyboard.hid()

    start_app()
    timed("with the app, they can't", lambda: is_closed(pad))
    check("those that had it open lose it", wait_for(lambda: all(reader.poll() is not None for reader in readers)))
    check("a keyboard isn't touched", keyboard.hid() == keyboard_before)
    check("the app still reads it", wait_for(lambda: clicks(pad)))
    touchpads = [text for node in pad.nodes() if "ID_INPUT_TOUCHPAD=1" in (text := run("udevadm", "info", str(node)).stdout)]
    # Only the kernel's PlayStation driver makes one; WSL has none.
    check("the desktop leaves its touchpad alone",
          (touchpads or not PLAYSTATION_DRIVER.exists()) and all("LIBINPUT_IGNORE_DEVICE=1" in text for text in touchpads),
          f"{len(touchpads)} touchpads")

    pad.unplug()
    wait_for(lambda: pad.hid() is None)
    pad.plug_in()
    check("it comes back hidden", wait_for(lambda: is_closed(pad)))
    check("the app reads it again", wait_for(lambda: clicks(pad)))

    signal_app("USR1")
    timed("paused, the app gives it back", lambda: is_open(pad) and not is_active())
    signal_app("USR1")
    timed("resumed, it hides it again", lambda: is_closed(pad))
    check("and reads it", wait_for(lambda: clicks(pad)))

    fail_next_restore()
    signal_app("USR1")
    timed("when the service fails to give it back, the app sees to it", lambda: is_open(pad) and not RECORD.exists())
    signal_app("USR1")
    wait_for(lambda: is_closed(pad))
    check("and later hides and reads it as before", wait_for(lambda: clicks(pad)) and is_closed(pad))

    signal_reader("KILL")
    wait_for(lambda: not is_active())
    timed("after a crash of the reader, it is hidden again", lambda: is_closed(pad))
    check("and read", wait_for(lambda: clicks(pad)))

    signal_reader("STOP")
    timed("when the reader hangs, the app has it stopped", lambda: not is_active())
    timed("and hides the pad again", lambda: is_closed(pad))
    check("and reads it as before", wait_for(lambda: clicks(pad)))

    signal_app("KILL")
    timed("after a crash of the app, everybody can read it", lambda: is_open(pad) and not is_active())

    start_app()
    wait_for(lambda: is_closed(pad))
    signal_app("TERM")
    timed("when the app is closed, too", lambda: is_open(pad) and not is_active())

    for delay in (0.05, 0.15, 0.25, 0.4):
        subprocess.run(["systemctl", "start", "--no-block", UNIT], check=True)
        time.sleep(delay)
        subprocess.run(["systemctl", "stop", UNIT], check=True)
        check(f"stopped {delay} s into hiding, the pad is still there", wait_for(lambda: is_open(pad)))


def check_leaving(pad: UsbDevice) -> None:
    start_app()
    wait_for(lambda: is_closed(pad))
    subprocess.run(["systemctl", "stop", SESSION], check=True)
    timed("when the user leaves the computer, the reader ends", lambda: not is_active())
    check("and nothing of it is left", wait_for(lambda: not RECORD.exists() and not RULE.exists()))
    # Where the user's own systemd ends with the session, the app is gone already.
    run("systemctl", f"--machine={USER}@.host", "--user", "stop", APP_UNIT)
    wait_for(lambda: not app_processes())


def check_installed(files_before: set[str]) -> None:
    check("only root can change what the package installed", not (writable := package.writable_by_others(files_before)), writable)
    check("no library is missing", not (missing := package.missing_libraries()), missing)
    entry = "/usr/share/applications/io.github.gravenuance.ControllerMagic.desktop"
    check("the entry in the app menu is valid", not (complaints := run("desktop-file-validate", entry).stdout), complaints)


def check_changing_files() -> None:
    """What the package's scripts do around the time its files change, without changing them."""
    def script(name: str, *arguments: str) -> None:
        subprocess.run([f"/var/lib/dpkg/info/{package.NAME}.{name}", *arguments], check=True)

    def user_starts() -> bool:
        return in_session("systemctl", "--no-ask-password", "start", UNIT).returncode == 0

    for change in ("upgrade", "remove"):
        script("prerm", change, "99.0.0")
        check(f"during an {change}, nobody can start the service" if change == "upgrade" else "nor during a removal",
              not user_starts() and not is_active())
        script("postinst", f"abort-{change}", "99.0.0")
        check("called off, they can again", user_starts() and is_active())
        subprocess.run(["systemctl", "stop", UNIT], check=True)


def check_update(pad: UsbDevice) -> None:
    start_app()
    wait_for(lambda: is_closed(pad))
    before = app_processes()
    package.apt("install", str(package.newer(DEB)))
    check("an update installs over the running app", package.version() == "99.0.0")
    timed("which starts again by itself", lambda: len(now := app_processes()) == 1 and now != before)
    timed("and hides the pad", lambda: is_closed(pad))
    check("and reads it", wait_for(lambda: clicks(pad)))
    signal_app("TERM")
    wait_for(lambda: is_open(pad) and not is_active())


def check_removal(pad: UsbDevice, files_before: set[str]) -> None:
    start_app()
    wait_for(lambda: is_closed(pad))
    package.apt("remove", package.NAME)
    check("removing the package ends the app", not app_processes(), app_processes())
    check("and gives the pad back", wait_for(lambda: is_open(pad)))
    leftovers = sorted(package.system_files() - files_before)
    check("and leaves no file behind", not leftovers, leftovers)
    check("nor its user", not package.has_service_user())
    check("nor the way to make a virtual mouse", not readable([Path("/dev/uinput")]))


def check_removal_beside_steam() -> None:
    STEAM_RULE.write_text('KERNEL=="uinput", SUBSYSTEM=="misc", TAG+="uaccess"\n', encoding="utf-8")
    package.apt("install", str(DEB))
    start_app()
    wait_for(is_active)
    # A copy that hangs.
    signal_app("STOP")
    package.apt("remove", package.NAME)
    check("a copy that hangs doesn't outlive the package", not app_processes(), app_processes())
    check("nor keep it from being removed", not package.has_service_user() and not is_active())
    check("Steam keeps its way to make a virtual controller", readable([Path("/dev/uinput")]))


def main() -> int:
    pad = UsbDevice(0x054C, 0x0CE6, "DualSense Wireless Controller", DUALSENSE, dualsense_report())
    keyboard = UsbDevice(0x1209, 0x0001, "Test Keyboard", KEYBOARD, bytes(8))
    files_before = package.system_files()
    try:
        package.apt("install", str(DEB))
        check_installed(files_before)
        allow_like_steam()
        log_in()
        SETTINGS.parent.mkdir(parents=True, exist_ok=True)
        SETTINGS.write_text(json.dumps({"UseHidHide": True}), encoding="utf-8")
        subprocess.run(["chown", "-R", f"{USER}:", str(HOME / ".config")], check=True)
        pad.plug_in()
        keyboard.plug_in()
        wait_for(lambda: pad.nodes() and keyboard.nodes())
        check_hiding(pad, keyboard)
        check_changing_files()
        check_update(pad)
        check_leaving(pad)
        log_in()
        check_removal(pad, files_before)
        check_removal_beside_steam()
    finally:
        run("systemctl", f"--machine={USER}@.host", "--user", "stop", APP_UNIT)
        run("systemctl", "stop", UNIT, SESSION)
        for device in (pad, keyboard):
            device.unplug()
        STEAM_RULE.unlink(missing_ok=True)
        if failures:
            for log in (LOG, Path("/var/cache/controller-magic/app.log")):
                print(f"== {log}\n{log.read_text(encoding='utf-8') if log.exists() else 'missing'}")
            print(run("journalctl", "--no-pager", "-n", "80", "-u", UNIT, "-u", "polkit").stdout)
    print(f"{len(failures)} checks failed" if failures else "All checks passed")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
