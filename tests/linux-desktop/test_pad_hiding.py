"""What pad_hiding.py takes for a controller. Runs anywhere with symlinks: python3 -m unittest test_pad_hiding"""

import contextlib
import io
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "ControllerMagic.Linux/system"))
# The copy that runs in WSL has both folders side by side.
sys.path.insert(1, str(Path(__file__).resolve().parent / "system"))
import pad_hiding

GAMEPAD, JOYSTICK, KEYBOARD = (1, 5), (1, 4), (1, 6)
# Bits 0x130 and up, as the kernel shows them for an Xbox pad.
XBOX_KEYS = "7cdb000000000000 0 0 0 0"
KEYBOARD_KEYS = "10000 0 0 0 fffffffffffffffe"


class FirstApplication(unittest.TestCase):
    def check(self, descriptor: str, expected: tuple[int, int] | None) -> None:
        self.assertEqual(pad_hiding.first_application(bytes.fromhex(descriptor)), expected)

    def test_dualsense_starts_with_a_gamepad(self) -> None:
        self.check("0501 0905 a101 8501 0930", GAMEPAD)

    def test_switch_pro_has_another_item_before_its_usage(self) -> None:
        self.check("0501 1500 0904 a101 8530", JOYSTICK)

    def test_keyboard_that_has_a_gamepad_later_is_a_keyboard(self) -> None:
        self.check("0501 0906 a101 0507 c0 0501 0905 a101 c0", KEYBOARD)

    def test_usage_of_four_bytes_carries_its_page(self) -> None:
        self.check("0b 05000100 a101", GAMEPAD)

    def test_physical_collection_does_not_count(self) -> None:
        self.check("0501 0901 a100 0905 a101", GAMEPAD)

    def test_long_item_is_skipped(self) -> None:
        self.check("fe 02 10 a101 0501 0905 a101", GAMEPAD)

    def test_cut_off_descriptor_has_none(self) -> None:
        for descriptor in ("", "05", "0501 0905", "0501 0905 a1", "fe"):
            self.check(descriptor, None)


class IsPad(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        original = pad_hiding.SYS
        self.addCleanup(setattr, pad_hiding, "SYS", original)
        pad_hiding.SYS = Path(folder.name)

    def node(self, device: str, name: str, keys: str = "", descriptor: str = "") -> Path:
        """A device node's folder, whose `device` leads to the folder above it, as in sysfs."""
        node = pad_hiding.SYS / "devices" / device / name
        node.mkdir(parents=True)
        if keys:
            (node / "device/capabilities").mkdir(parents=True)
            (node / "device/capabilities/key").write_text(keys + "\n", encoding="ascii")
        if descriptor:
            hid = next(parent for parent in node.parents if pad_hiding.HID_DEVICE.fullmatch(parent.name))
            (hid / "report_descriptor").write_bytes(bytes.fromhex(descriptor))
        return node

    def test_hidraw_of_a_gamepad(self) -> None:
        self.assertTrue(pad_hiding.is_pad(self.node("usb1/0003:054C:0CE6.0001/hidraw", "hidraw0", descriptor="05010905a101")))

    def test_bluetooth_gamepad_lives_under_the_virtual_devices(self) -> None:
        node = self.node("virtual/misc/uhid/0005:054C:0CE6.0002/input/input9", "event9", descriptor="05010905a101")
        self.assertTrue(pad_hiding.is_pad(node))

    def test_xbox_pad_has_no_hid_device(self) -> None:
        self.assertTrue(pad_hiding.is_pad(self.node("usb1/1-4/1-4:1.0/input/input5", "event5", keys=XBOX_KEYS)))

    def test_pad_another_program_emulates_stays(self) -> None:
        self.assertFalse(pad_hiding.is_pad(self.node("virtual/input/input7", "event7", keys=XBOX_KEYS)))

    def test_keyboard_stays(self) -> None:
        hid = "usb1/0003:1209:0001.0003"
        self.assertFalse(pad_hiding.is_pad(self.node(f"{hid}/input/input3", "event3", KEYBOARD_KEYS, "05010906a101")))
        self.assertFalse(pad_hiding.is_pad(self.node(f"{hid}/hidraw", "hidraw3")))

    def test_keyboard_with_a_pad_among_its_inputs_stays(self) -> None:
        node = self.node("usb1/0003:1209:0002.0004/input/input8", "event8", XBOX_KEYS, "05010906a101c005010905a101c0")
        self.assertFalse(pad_hiding.is_pad(node))

    def test_keyboard_that_claims_every_key_stays(self) -> None:
        self.assertFalse(pad_hiding.is_pad(self.node("usb1/1-5/input/input6", "event6", keys=" ".join(["ffffffffffffffff"] * 12))))


class Reconnecting(unittest.TestCase):
    """hide and restore with two pads, where the kernel's side of sysfs is played by this class."""

    OURS, THEIRS = os.getgid() + 1, os.getgid()

    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.driver = self.root / "drivers/playstation"
        self.driver.mkdir(parents=True)
        self.failing_binds = 0
        self.pads = [self.root / f"devices/0003:054C:0CE6.000{number}" for number in (1, 2)]
        for pad in self.pads:
            pad.mkdir(parents=True)
            (pad / "driver").symlink_to(self.driver)
            (pad / "modalias").write_text("hid:b0003g0001v0000054Cp00000CE6\n", encoding="utf-8")
        for name, value in {
            "RECORD": self.root / "record", "RULE_FILE": self.root / "rules.d/hide.rules", "tell_driver": self.tell_driver,
            "udevadm": mock.Mock(), "group_of": self.group_of,
            "pad_nodes": lambda: [pad / "hidraw/hidraw0" for pad in self.pads if (pad / "driver").exists()],
        }.items():
            self.enterContext(mock.patch.object(pad_hiding, name, value))
        self.enterContext(mock.patch("grp.getgrnam", return_value=mock.Mock(gr_gid=self.OURS)))
        self.enterContext(mock.patch("time.sleep"))
        self.enterContext(contextlib.redirect_stderr(io.StringIO()))

    def group_of(self, _: Path) -> int:
        return self.OURS if pad_hiding.RULE_FILE.exists() else self.THEIRS

    def tell_driver(self, driver: Path, action: str, device: Path) -> None:
        if action == "unbind":
            (device / "driver").unlink()
        elif self.failing_binds:
            self.failing_binds -= 1
            raise OSError("the pad didn't answer")
        else:
            (device / "driver").symlink_to(driver)

    def connected(self) -> list[bool]:
        return [(pad / "driver").exists() for pad in self.pads]

    def test_a_bind_that_fails_once_is_tried_again(self) -> None:
        self.failing_binds = 1
        pad_hiding.hide()
        self.assertEqual(self.connected(), [True, True])

    def test_a_pad_that_does_not_come_back_fails_the_hiding_and_restore_repairs_it(self) -> None:
        self.failing_binds = pad_hiding.BIND_ATTEMPTS
        with self.assertRaises(SystemExit) as failure:
            pad_hiding.hide()
        after_hide = self.connected()
        pad_hiding.restore()
        self.assertIn("0003:054C:0CE6.0001", str(failure.exception))
        self.assertEqual(after_hide, [False, True])
        self.assertEqual(self.connected(), [True, True])
        self.assertFalse(pad_hiding.RECORD.exists())

    def test_a_restore_that_failed_is_finished_by_the_next(self) -> None:
        pad_hiding.hide()
        self.failing_binds = pad_hiding.BIND_ATTEMPTS
        with self.assertRaises(SystemExit):
            pad_hiding.restore()
        pad_hiding.restore()
        self.assertEqual(self.connected(), [True, True])
        self.assertFalse(pad_hiding.RECORD.exists())

    def test_another_device_in_the_place_of_a_recorded_pad_is_left_alone(self) -> None:
        self.failing_binds = pad_hiding.BIND_ATTEMPTS
        with self.assertRaises(SystemExit):
            pad_hiding.hide()
        (self.pads[0] / "modalias").write_text("usb:v1209p0001\n", encoding="utf-8")
        pad_hiding.restore()
        self.assertEqual(self.connected(), [False, True])
        self.assertFalse(pad_hiding.RECORD.exists())

    def test_a_pad_unplugged_during_the_last_check_does_not_fail_it(self) -> None:
        with mock.patch.object(pad_hiding, "group_of", side_effect=FileNotFoundError("event5")):
            pad_hiding.hide()
        self.assertEqual(self.connected(), [True, True])

    def test_pads_the_rule_did_not_reach_fail_the_hiding(self) -> None:
        with mock.patch.object(pad_hiding, "group_of", return_value=self.THEIRS), self.assertRaises(SystemExit):
            pad_hiding.hide()


if __name__ == "__main__":
    unittest.main()
