"""Runs the published Linux app against a virtual Xbox pad and reads what its virtual mouse and keyboard do.

Needs root, udev, /dev/uinput and python3-evdev, and changes the test user's home folder and udev's runtime
rules, so run it only in a throwaway system:
    python3 pad_drives_desktop.py <path to controller-magic> <a normal user>
Exits 0 when every check holds.
"""
import pwd
import select
import shutil
import signal
import subprocess
import sys
import time
from collections.abc import Callable
from pathlib import Path

import evdev
from evdev import ecodes as e

APP, USER = Path(sys.argv[1]).resolve(), sys.argv[2]
HOME = Path(pwd.getpwnam(USER).pw_dir)
PAD_NAME = "Microsoft X-Box 360 pad"
DEVICE_NAME = "Controller Magic"
RULE = Path("/run/udev/rules.d/71-controllermagic-test.rules")
LOG = HOME / ".cache/ControllerMagic/app.log"
LOCK = LOG.with_name("instance.lock")
SETTINGS = HOME / ".config/ControllerMagic/settings.json"
AUTOSTART = HOME / ".config/autostart/controller-magic.desktop"
WAIT = 10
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


def give_access() -> None:
    """Stands in for the access a desktop login or the installer gives the user."""
    RULE.parent.mkdir(parents=True, exist_ok=True)
    RULE.write_text(f'KERNEL=="event*", SUBSYSTEM=="input", ATTRS{{name}}=="{PAD_NAME}", OWNER="{USER}"\n')
    subprocess.run(["udevadm", "control", "--reload"], check=True)
    subprocess.run(["setfacl", "-m", f"u:{USER}:rw", "/dev/uinput"], check=True)


def start() -> subprocess.Popen[str]:
    """The app in a terminal session of its own, with only the environment a login sets."""
    return subprocess.Popen(["setsid", "setpriv", "--reuid", USER, "--regid", USER, "--init-groups", str(APP)],
                            env={"HOME": str(HOME), "PATH": "/usr/bin:/bin"}, cwd="/", stderr=subprocess.PIPE, text=True)


def plug() -> evdev.UInput:
    axis = evdev.AbsInfo(0, -32768, 32767, 16, 128, 0)
    keys = [e.BTN_SOUTH, e.BTN_EAST, e.BTN_NORTH, e.BTN_WEST, e.BTN_TL, e.BTN_TR, e.BTN_SELECT, e.BTN_START, e.BTN_MODE,
            e.BTN_THUMBL, e.BTN_THUMBR]
    return evdev.UInput({e.EV_KEY: keys, e.EV_ABS: [(a, axis) for a in (e.ABS_X, e.ABS_Y, e.ABS_RX, e.ABS_RY)]},
                        name=PAD_NAME, vendor=0x045E, product=0x028E, version=0x110)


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

    check("A is the left button", press(pad, device, e.BTN_SOUTH) == [(e.BTN_LEFT, 1), (e.BTN_LEFT, 0)])
    check("X is the right button", press(pad, device, e.BTN_X) == [(e.BTN_RIGHT, 1), (e.BTN_RIGHT, 0)])
    check("Start is Enter", press(pad, device, e.BTN_START) == [(e.KEY_ENTER, 1), (e.KEY_ENTER, 0)])
    check("the right stick's button is Ctrl+click", press(pad, device, e.BTN_THUMBR) ==
          [(e.KEY_LEFTCTRL, 1), (e.BTN_LEFT, 1), (e.BTN_LEFT, 0), (e.KEY_LEFTCTRL, 0)])


    press(pad, device, e.BTN_THUMBL)
    check("the left stick's button leaves the mouse working", press(pad, device, e.BTN_SOUTH) == [(e.BTN_LEFT, 1), (e.BTN_LEFT, 0)])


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
    leftovers = files_at_home() - before - {LOG, LOCK, SETTINGS, AUTOSTART}
    check("and nothing else is left in the home folder", not leftovers, ", ".join(map(str, leftovers)))


def main() -> None:
    for folder in (".cache", ".config", ".local"):
        shutil.rmtree(HOME / folder, ignore_errors=True)
    before = files_at_home()

    subprocess.run(["setfacl", "-b", "/dev/uinput"], check=True)
    refused = start()
    check("without access to uinput it says so and exits", refused.wait(WAIT) == 1)
    message = refused.stderr.read()
    check("in one line", message.count("\n") == 1 and "/dev/uinput" in message, message.strip())
    check("and doesn't set itself to start at login", not AUTOSTART.exists())

    give_access()
    app = start()
    device = wait_for(find_device)
    if not device:
        check("the app makes a virtual mouse", False, LOG.read_text() if LOG.exists() else "no log")
        return
    pad = plug()
    check_device(device)
    check_input(pad, device)
    check_files(before)

    second = start()
    check("a second copy, in another session, exits quietly", second.wait(WAIT) == 0 and second.stderr.read() == "")
    check("and the first keeps running", app.poll() is None)

    set_pad(pad, e.EV_KEY, e.BTN_SOUTH, 1)
    held = read(device, 2, lambda event: event.type == e.EV_KEY)
    app.send_signal(signal.SIGTERM)
    released = read(device, 2)
    check("the logout signal ends it", app.wait(WAIT) == 0)
    check("and releases a held mouse button", keys(held + released) == [(e.BTN_LEFT, 1), (e.BTN_LEFT, 0)], keys(held + released))
    check("and its device is gone", wait_for(lambda: not find_device(), 2) is True)
    check("the log says so", "Controller Magic stopped" in LOG.read_text())

    killed = start()
    check("it starts again", bool(wait_for(find_device)))
    killed.kill()
    killed.wait()
    after_kill = start()
    check("also after being killed", bool(wait_for(lambda: after_kill.poll() is None and find_device(), 5)))
    after_kill.terminate()
    after_kill.wait(WAIT)

    log = LOG.read_text()
    print(log, flush=True)
    check("nothing else went wrong", log.count("[Error]") == 1 and "[Warning]" not in log)
    check_unwritable_cache()


main()
print(f"{len(failures)} failed" if failures else "All checks passed")
sys.exit(1 if failures else 0)
