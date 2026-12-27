"""What pad_hiding.py takes for a controller. Runs anywhere with symlinks: python3 -m unittest test_pad_hiding"""

import sys
import tempfile
import unittest
from pathlib import Path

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

    def test_keyboard_that_claims_every_key_stays(self) -> None:
        self.assertFalse(pad_hiding.is_pad(self.node("usb1/1-5/input/input6", "event6", keys=" ".join(["ffffffffffffffff"] * 12))))


if __name__ == "__main__":
    unittest.main()
