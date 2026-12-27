"""Checks that the installed package brought everything the app needs. Only means something on a bare Ubuntu, such as its
container image, where nothing else has installed it:
    python3 package_is_complete.py
Exits 0 when nothing is missing.
"""

import ctypes
import shutil
import subprocess
import sys

import package

# Loaded by name while the app runs, so no tool finds them in its files.
LIBRARIES = ("libX11.so.6", "libXcursor.so.1", "libXext.so.6", "libXi.so.6", "libXrandr.so.2", "libICE.so.6", "libSM.so.6")
PROGRAMS = ("modprobe", "pactl", "python3", "setfacl", "systemctl", "udevadm")


def can_load(library: str) -> bool:
    try:
        ctypes.CDLL(library)
    except OSError:
        return False
    return True


def main() -> int:
    missing = package.missing_libraries()
    missing += [library for library in LIBRARIES if not can_load(library)]
    missing += [program for program in PROGRAMS if not shutil.which(program)]
    if missing:
        print("Missing:", *missing, sep="\n  ")
        return 1

    # A container has no /dev/uinput. That the app can say so shows that it runs.
    app = subprocess.run([package.NAME], check=False, capture_output=True, text=True, timeout=30)
    if app.returncode != 1 or "/dev/uinput" not in app.stderr:
        print(f"The app ended with {app.returncode}: {app.stderr}")
        return 1

    print("Nothing is missing")
    return 0


if __name__ == "__main__":
    sys.exit(main())
