"""Hides every controller from the user's programs, or gives them back: the root part of controller-magic-pad.service.

    pad_hiding.py hide      before the pad reader starts
    pad_hiding.py restore   after it ends
    pad_hiding.py is-pad <sysfs path>   asked by the udev rule while hiding is on; exits 0 for a controller

docs/adr/0007-hiding-a-pad-on-linux.md has the design, docs/controller-stack.md what udev needs and why.
"""

import grp
import re
import signal
import subprocess
import sys
import time
from collections.abc import Iterator
from pathlib import Path

SYS = Path("/sys")
GROUP = "controllermagic"
# After the rules that grant access (60-steam-input, 70-*), before 73-seat-late, which acts on the uaccess tag.
RULE_FILE = Path("/run/udev/rules.d/72-controller-magic-hide.rules")
# Exists from before anything is hidden until all of it is back, which the app looks at. Lists the devices with their
# drivers, as one that failed to reconnect has no device nodes to find it by, and with their modalias.
RECORD = Path("/run/controller-magic-hiding")
BIND_ATTEMPTS = 3
# The desktop reads a pad's touchpad as root, so no permission stops it from moving the cursor a second time.
RULES = """\
ACTION=="remove", GOTO="controller_magic_end"
SUBSYSTEM!="input|hidraw", GOTO="controller_magic_end"
KERNEL!="event*|js*|hidraw*", GOTO="controller_magic_end"
PROGRAM!="/usr/bin/python3 -I {script} is-pad %S%p", GOTO="controller_magic_end"
TAG-="uaccess", OWNER:="root", GROUP:="{group}", MODE:="0660", RUN:="/usr/bin/setfacl -b $devnode"
ENV{{ID_INPUT_TOUCHPAD}}=="1", ENV{{LIBINPUT_IGNORE_DEVICE}}="1"
LABEL="controller_magic_end"
"""

DEVICE_NODE = re.compile(r"event\d+|js\d+|hidraw\d+")
HID_DEVICE = re.compile(r"[0-9A-F]{4}:[0-9A-F]{4}:[0-9A-F]{4}\.[0-9A-F]{4}")

GENERIC_DESKTOP = 0x01
JOYSTICK, GAMEPAD = 0x04, 0x05
APPLICATION = 0x01
KEY_A, BTN_SOUTH = 30, 0x130


def first_application(descriptor: bytes) -> tuple[int, int] | None:
    """The usage page and usage of a HID report descriptor's first application, which says what the device is."""
    page = usage = 0
    at = 0
    while at < len(descriptor):
        prefix = descriptor[at]
        if prefix == 0xFE:  # A long item: its size is in the next byte.
            if at + 1 >= len(descriptor):
                return None
            at += 3 + descriptor[at + 1]
            continue
        size = (0, 1, 2, 4)[prefix & 0x03]
        value = int.from_bytes(descriptor[at + 1 : at + 1 + size], "little")
        match prefix & 0xFC:
            case 0x04:
                page = value
            case 0x08:
                # A usage of four bytes carries its page.
                page, usage = (value >> 16, value & 0xFFFF) if size == 4 else (page, value)
            case 0xA0 if value == APPLICATION:
                return page, usage
        at += 1 + size
    return None


def has_key(capabilities: str, code: int) -> bool:
    """Whether the kernel's list of a device's keys, hexadecimal words with the highest first, has this one."""
    words = capabilities.split()[::-1]
    word, bit = divmod(code, 64)
    return word < len(words) and bool(int(words[word], 16) >> bit & 1)


def is_pad(node: Path) -> bool:
    """Whether a device node, given by its folder in sysfs, belongs to a real controller."""
    # A virtual one is what another program makes of a pad, such as Steam for a game.
    if node.is_relative_to(SYS / "devices/virtual/input"):
        return False
    if hid := next((parent for parent in node.parents if HID_DEVICE.fullmatch(parent.name)), None):
        # Alone, as a keyboard can claim a pad's buttons and must never be disconnected.
        usage = first_application((hid / "report_descriptor").read_bytes())
        return usage in ((GENERIC_DESKTOP, JOYSTICK), (GENERIC_DESKTOP, GAMEPAD))
    keys = node / "device/capabilities/key"
    if not keys.is_file():
        return False
    capabilities = keys.read_text(encoding="ascii")
    return has_key(capabilities, BTN_SOUTH) and not has_key(capabilities, KEY_A)


def pad_nodes() -> Iterator[Path]:
    for link in [*(SYS / "class/input").glob("*"), *(SYS / "class/hidraw").glob("*")]:
        try:
            if DEVICE_NODE.fullmatch(link.name) and is_pad(node := link.resolve(strict=True)):
                yield node
        except OSError as error:
            # Unplugged meanwhile.
            print(f"{link.name}: {error}", file=sys.stderr)


def driven_device(node: Path) -> Path | None:
    """The device whose driver made this node: the HID device, or the USB interface of an Xbox pad."""
    return next((parent for parent in node.parents if (parent / "driver").is_symlink()), None)


def tell_driver(driver: Path, action: str, device: Path) -> None:
    (driver / action).write_text(device.name, encoding="ascii")


def reconnect(device: Path, driver: Path) -> bool:
    """Has the kernel take the pad away and bring it back, which closes every open connection to it."""
    for attempt in range(BIND_ATTEMPTS):
        try:
            if (device / "driver").exists():
                tell_driver(driver, "unbind", device)
            tell_driver(driver, "bind", device)
            return True
        except OSError as error:
            if not device.exists():
                return True  # Unplugged.
            print(f"{device.name} didn't reconnect: {error}", file=sys.stderr)
            time.sleep(0.5 * (attempt + 1))
    return (device / "driver").exists()


def modalias(device: Path) -> str:
    """The make and model of a device, as the kernel names them; empty when it is gone or has none."""
    try:
        return (device / "modalias").read_text(encoding="utf-8").strip()
    except OSError:
        return ""


def recorded_devices() -> dict[Path, Path]:
    """The recorded devices that are still there. Another one can have taken the place of an Xbox pad, whose path is
    that of its USB port."""
    lines = RECORD.read_text(encoding="utf-8").splitlines() if RECORD.exists() else []
    recorded = [(Path(device), Path(driver), kind) for device, driver, kind in (line.split("\t") for line in lines)]
    return {device: driver for device, driver, kind in recorded if device.exists() and modalias(device) == kind}


def udevadm(*arguments: str) -> None:
    try:
        subprocess.run(["/usr/bin/udevadm", *arguments], check=False, timeout=6)
    except subprocess.TimeoutExpired as error:
        # What it should have done is checked afterwards.
        print(error, file=sys.stderr)


def device_file(node: Path) -> Path:
    properties = (node / "uevent").read_text(encoding="utf-8").splitlines()
    return Path("/dev", next(line for line in properties if line.startswith("DEVNAME=")).removeprefix("DEVNAME="))


def group_of(node: Path) -> int:
    return device_file(node).stat().st_gid


def misplaced_nodes(hidden: bool, group: int) -> Iterator[str]:
    """The controllers' device files that are in our group and shouldn't be, or the other way round."""
    for node in pad_nodes():
        try:
            if (group_of(node) == group) != hidden:
                yield node.name
        except OSError as error:
            # Unplugged meanwhile.
            print(f"{node.name}: {error}", file=sys.stderr)


def apply_rules(hidden: bool, group: int) -> list[str]:
    """Reconnects every controller under the current rules, and returns what isn't as it should be afterwards."""
    udevadm("control", "--reload")
    devices = recorded_devices() | {
        device: (device / "driver").resolve() for node in pad_nodes() if (device := driven_device(node))
    }
    RECORD.write_text(
        "".join(f"{device}\t{driver}\t{modalias(device)}\n" for device, driver in devices.items()), encoding="utf-8"
    )
    wrong = [device.name for device, driver in devices.items() if not reconnect(device, driver)]
    udevadm("settle", "--timeout=5")
    return [*wrong, *misplaced_nodes(hidden, group)]


def hide() -> None:
    group = grp.getgrnam(GROUP).gr_gid
    RECORD.touch(mode=0o600)
    RULE_FILE.parent.mkdir(parents=True, exist_ok=True)
    RULE_FILE.write_text(RULES.format(script=Path(__file__).resolve(), group=GROUP), encoding="utf-8")
    # The reader then doesn't start, and systemd has this script restore what was hidden.
    if wrong := apply_rules(hidden=True, group=group):
        sys.exit(f"Couldn't hide {', '.join(wrong)}")


def restore() -> None:
    if not RECORD.exists():
        return
    RULE_FILE.unlink(missing_ok=True)
    # The record stays then, for the next run to repair.
    if wrong := apply_rules(hidden=False, group=grp.getgrnam(GROUP).gr_gid):
        sys.exit(f"Couldn't give back {', '.join(wrong)}")
    RECORD.unlink()


def main() -> int:
    match sys.argv[1:]:
        case ["hide" | "restore" as action]:
            # systemd stops the service also in the middle of this, and a pad must not stay without its driver.
            signal.signal(signal.SIGTERM, signal.SIG_IGN)
            hide() if action == "hide" else restore()
        case ["is-pad", path]:
            return 0 if is_pad(Path(path)) else 1
        case _:
            print(__doc__, file=sys.stderr)
            return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
