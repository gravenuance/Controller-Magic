"""USB devices that exist only in this process, plugged into the kernel through its USB/IP driver (vhci_hcd).

Unlike a uinput pad they go through the kernel's real USB, HID and hidraw code, so hiding can be tested without hardware.
Needs root and the vhci_hcd module.
"""

import queue
import re
import socket
import struct
import subprocess
import threading
import time
from pathlib import Path

VHCI = Path("/sys/devices/platform/vhci_hcd.0")
FULL_SPEED = 2
SUBMIT, UNLINK, SUBMITTED, UNLINKED = 1, 2, 3, 4
# seqnum, devid, direction, endpoint; then flags, length, start frame, packets, interval, setup.
REQUEST = struct.Struct(">IIIII5i8s")
REPLY = struct.Struct(">IIIII5i8x")
CONNECTION_RESET, BROKEN_PIPE = -104, -32
REPORT_INTERVAL = 0.008

# The parts of a DualSense's descriptor that the kernel and SDL look at: sticks and triggers, a hat, 15 buttons,
# vendor data that fills the report to 64 bytes, and the reports SDL reads its serial number and firmware from.
DUALSENSE = bytes.fromhex(
    "05010905a101 8501 093009310932093509330934 150026ff00 75089506 8102 0600ff0920 9501 8102"
    "05010939 15002507 3500463b01 6514 75049501 8142 6500 05091901290f 15002501 7501950f 8102"
    "0600ff0921 950d 8102 0600ff0922 150026ff00 75089534 8102"
    "8502 0923 952f 9102 8505 0933 9528 b102 8509 0924 9513 b102 8520 0926 953f b102 c0"
)
KEYBOARD = bytes.fromhex("05010906a101 050719e029e7 15002501 75019508 8102 95017508 8101 95067508 150025650507 19002965 8100 c0")
CROSS = 0x20


def dualsense_report(buttons: int = 0) -> bytes:
    """A report of an untouched pad: sticks centered, hat released, no finger on the touchpad."""
    report = bytearray(64)
    report[0:9] = bytes([1, 128, 128, 128, 128, 0, 0, 0, 0x08 | buttons])
    report[33] = report[37] = 0x80
    return bytes(report)


class UsbDevice:
    """One device with one HID interface; it repeats its report for as long as it is plugged in, as a pad does."""

    def __init__(self, vendor: int, product: int, name: str, descriptor: bytes, report: bytes) -> None:
        self.vendor, self.product, self.name = vendor, product, name
        self.descriptor, self.report = descriptor, report
        self.port: int | None = None

    def plug_in(self) -> None:
        subprocess.run(["modprobe", "vhci-hcd"], check=True)
        lines = (VHCI / "status").read_text(encoding="ascii").splitlines()
        # Free ports of the hub for devices below USB 3 have the state 4.
        self.port = next(int(line.split()[1]) for line in lines if re.match(r"hs\s+\d+\s+004\s", line))
        self.waiting: queue.Queue[int] = queue.Queue()
        self.unlinked: set[int] = set()
        self.plugged = True
        self.sending = threading.Lock()
        self.socket, kernel_side = socket.socketpair(socket.AF_UNIX, socket.SOCK_STREAM)
        device_id = self.port + 1
        for work in (self._answer, self._report):
            threading.Thread(target=work, daemon=True).start()
        with kernel_side:
            (VHCI / "attach").write_text(f"{self.port} {kernel_side.fileno()} {device_id} {FULL_SPEED}", encoding="ascii")

    def unplug(self) -> None:
        if self.port is not None:
            self.plugged = False
            (VHCI / "detach").write_text(str(self.port), encoding="ascii")
            self.port = None
            self.socket.close()

    def hid(self) -> Path | None:
        """Its folder in sysfs once the kernel knows it."""
        found = Path("/sys/bus/hid/devices").glob(f"0003:{self.vendor:04X}:{self.product:04X}.*")
        return next(iter(found), None)

    def nodes(self) -> list[Path]:
        """Its device files, once there is one of each kind the kernel makes for it."""
        if not (hid := self.hid()):
            return []
        inputs = [Path("/dev/input", path.name) for path in hid.glob("input/input*/event*")]
        raw = [Path("/dev", path.name) for path in hid.glob("hidraw/hidraw*")]
        return sorted([*inputs, *raw]) if inputs and raw else []

    def _receive(self, size: int) -> bytes:
        data = b""
        while len(data) < size:
            if not (part := self.socket.recv(size - len(data))):
                raise ConnectionError
            data += part
        return data

    def _answer(self) -> None:
        try:
            while True:
                command, sequence, _, inwards, endpoint, *numbers, setup = REQUEST.unpack(self._receive(REQUEST.size))
                if command == UNLINK:
                    self.unlinked.add(numbers[0])
                    self._send(UNLINKED, sequence, CONNECTION_RESET)
                    continue
                length = numbers[1]
                data = b"" if inwards else self._receive(length)
                if endpoint == 0:
                    answer = self._control(setup)
                    self._send(SUBMITTED, sequence, 0 if answer is not None else BROKEN_PIPE,
                               (answer or b"")[:length] if inwards else b"", len(data))
                elif inwards:
                    self.waiting.put(sequence)
                else:
                    self._send(SUBMITTED, sequence, 0, length=len(data))
        except OSError:
            return

    def _report(self) -> None:
        while self.plugged:
            time.sleep(REPORT_INTERVAL)
            try:
                sequence = self.waiting.get(timeout=0.2)
                if sequence not in self.unlinked:
                    self._send(SUBMITTED, sequence, 0, self.report)
            except queue.Empty:
                continue
            except OSError:
                return

    def _send(self, command: int, sequence: int, status: int, data: bytes = b"", length: int = 0) -> None:
        with self.sending:
            self.socket.sendall(REPLY.pack(command, sequence, 0, 0, 0, status, len(data) or length, 0, 0, 0) + data)

    def _control(self, setup: bytes) -> bytes | None:
        """The answer to a control request, empty for one that only has to be taken, None for one it doesn't know."""
        kind, request, value, _, length = struct.unpack("<BBHHH", setup)
        match kind, request, value >> 8:
            case 0x80, 0x06, 1:  # The device's descriptor, then those of its setup, texts and reports.
                return struct.pack("<BBHBBBBHHHBBBB", 18, 1, 0x0200, 0, 0, 0, 64, self.vendor, self.product, 0x0100, 1, 2, 0, 1)
            case 0x80, 0x06, 2:
                hid = struct.pack("<BBHBBBH", 9, 0x21, 0x0111, 0, 1, 0x22, len(self.descriptor))
                endpoints = struct.pack("<BBBBHB", 7, 5, 0x81, 3, 64, 4) + struct.pack("<BBBBHB", 7, 5, 0x02, 3, 64, 4)
                interface = struct.pack("<9B", 9, 4, 0, 0, 2, 3, 0, 0, 0) + hid + endpoints
                return struct.pack("<BBHBBBBB", 9, 2, 9 + len(interface), 1, 1, 0, 0x80, 50) + interface
            case 0x80, 0x06, 3:
                text = {0: "\u0409", 1: "Emulated", 2: self.name}.get(value & 0xFF, "").encode("utf-16-le")
                return bytes([2 + len(text), 3]) + text
            case 0x81, 0x06, 0x22:
                return self.descriptor
            case 0xA1, 0x01, _:  # A feature report.
                return bytes([value & 0xFF]) + bytes(length - 1)
            case (0x00 | 0x01 | 0x21), _, _:
                return b""
        return None
