"""Builds the Ubuntu package from the published Linux app:
    dotnet publish ControllerMagic.Linux -c Release -r linux-x64 --self-contained -o <app>
    python3 ControllerMagic.Linux/package/build_deb.py <app> <folder for the .deb>
Prints the path of the package. Needs dpkg-deb. docs/adr/0008-a-deb-for-ubuntu.md has the reasons.
"""

import re
import shutil
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

PACKAGE = Path(__file__).resolve().parent
LINUX = PACKAGE.parent
REPO = LINUX.parent
APP_ID = "io.github.gravenuance.ControllerMagic"
UUID = "controller-magic@gravenuance.github.io"
PROGRAMS = {"usr/lib/controller-magic/controller-magic", "DEBIAN/postinst", "DEBIAN/prerm", "DEBIAN/postrm"}


def version() -> str:
    found = re.search(
        r"<Version>(\d+\.\d+\.\d+)</Version>", (REPO / "Directory.Build.props").read_text(encoding="utf-8")
    )
    if not found:
        raise SystemExit("Directory.Build.props has no version like 1.2.3")
    return found[1]


def icon() -> bytes:
    """The PNG inside controller.ico, which holds that one picture."""
    ico = (REPO / "Controller Magic/controller.ico").read_bytes()
    count, width, size, offset = struct.unpack_from("<4xHB7xII", ico)
    png = ico[offset : offset + size]
    # The format writes 256 as 0.
    if (count, width) != (1, 0) or not png.startswith(b"\x89PNG"):
        raise SystemExit("controller.ico is no longer a single 256x256 PNG")
    return png


def fill(root: Path, app: Path) -> None:
    installed = root / "usr/lib/controller-magic"
    shutil.copytree(app, installed, ignore=shutil.ignore_patterns("notices"))
    shutil.copytree(app / "notices", root / "usr/share/doc/controller-magic")
    shutil.copytree(LINUX / "gnome-shell" / UUID, root / "usr/share/gnome-shell/extensions" / UUID)
    for source, target in {
        REPO / "LICENSE": "usr/share/doc/controller-magic/copyright",
        LINUX / "system/pad_hiding.py": "usr/lib/controller-magic/pad_hiding.py",
        LINUX / "system/controller-magic-pad.service": "usr/lib/systemd/system/controller-magic-pad.service",
        LINUX / "system/controller-magic.sysusers": "usr/lib/sysusers.d/controller-magic.conf",
        LINUX / "system/50-controller-magic.rules": "usr/share/polkit-1/rules.d/50-controller-magic.rules",
        LINUX / "system/70-controller-magic-uinput.rules": "usr/lib/udev/rules.d/70-controller-magic-uinput.rules",
        PACKAGE / f"{APP_ID}.desktop": f"usr/share/applications/{APP_ID}.desktop",
        PACKAGE / "postinst": "DEBIAN/postinst",
        PACKAGE / "prerm": "DEBIAN/prerm",
        PACKAGE / "postrm": "DEBIAN/postrm",
    }.items():
        (root / target).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, root / target)

    picture = root / f"usr/share/icons/hicolor/256x256/apps/{APP_ID}.png"
    picture.parent.mkdir(parents=True)
    picture.write_bytes(icon())

    # A checkout and a build have all kinds of modes, above all one made on Windows.
    for path in root.rglob("*"):
        path.chmod(0o755 if path.is_dir() or path.relative_to(root).as_posix() in PROGRAMS else 0o644)
    root.chmod(0o755)
    (root / "usr/bin").mkdir()
    (root / "usr/bin/controller-magic").symlink_to("../lib/controller-magic/controller-magic")

    kilobytes = sum(path.lstat().st_size for path in root.rglob("*")) // 1024
    control = (PACKAGE / "control").read_text(encoding="utf-8")
    (root / "DEBIAN/control").write_text(
        f"{control}Version: {version()}\nInstalled-Size: {kilobytes}\n", encoding="utf-8"
    )


def main() -> None:
    app, folder = Path(sys.argv[1]), Path(sys.argv[2])
    package = folder / f"controller-magic_{version()}_amd64.deb"
    with tempfile.TemporaryDirectory() as staging:
        fill(Path(staging, "package"), app)
        subprocess.run(
            ["dpkg-deb", "--root-owner-group", "--build", Path(staging, "package"), package],
            check=True,
            stdout=sys.stderr,
        )
    print(package)


if __name__ == "__main__":
    main()
