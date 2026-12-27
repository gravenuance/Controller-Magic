"""Installs, updates and removes the Ubuntu package, and looks at what it puts into the system. Needs root."""

import os
import stat
import subprocess
import tempfile
from pathlib import Path

NAME = "controller-magic"
FOLDER = Path("/usr/lib/controller-magic")
PROGRAM = FOLDER / "controller-magic"
SERVICE_USER = "controllermagic"
# Where apt and the system itself keep notes about any package.
OTHERS_NOTES = ("/var/lib/dpkg", "/var/lib/apt", "/var/lib/systemd", "/var/cache/apt", "/var/log", "/var/tmp")


def apt(*arguments: str) -> None:
    subprocess.run(["apt-get", "-qy", "--no-install-recommends", "--allow-downgrades", *arguments], check=True, cwd="/",
                   env={"DEBIAN_FRONTEND": "noninteractive", "PATH": "/usr/sbin:/usr/bin:/sbin:/bin"})


def newer(package: Path) -> Path:
    """The same package under a later version."""
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder, "root")
        subprocess.run(["dpkg-deb", "--raw-extract", package, root], check=True)
        control = root / "DEBIAN/control"
        lines = control.read_text(encoding="utf-8").splitlines()
        control.write_text("\n".join("Version: 99.0.0" if line.startswith("Version:") else line for line in lines) + "\n", encoding="utf-8")
        changed = package.with_name("newer.deb")
        subprocess.run(["dpkg-deb", "--root-owner-group", "-Zgzip", "-z1", "--build", root, changed], check=True)
    return changed


def version() -> str:
    """Empty unless it is installed completely."""
    status, _, number = subprocess.run(["dpkg-query", "-W", "-f", "${db:Status-Abbrev}|${Version}", NAME], check=False,
                                       capture_output=True, text=True).stdout.partition("|")
    return number if status.strip() == "ii" else ""


def writable_by_others(files_before: set[str]) -> list[str]:
    """Those of the package's own files that somebody but root could change or that would run as root."""
    paths = subprocess.run(["dpkg", "-L", NAME], check=True, capture_output=True, text=True).stdout.splitlines()
    found = []
    for path in set(paths) - files_before - {"/."}:
        details = os.lstat(path)
        allowed = 0 if stat.S_ISLNK(details.st_mode) else details.st_mode & (stat.S_IWGRP | stat.S_IWOTH | stat.S_ISUID | stat.S_ISGID)
        if details.st_uid or details.st_gid or allowed:
            found.append(path)
    return found


def missing_libraries() -> list[str]:
    # .NET's tracing, which it does without where LTTng isn't installed.
    libraries = [path for path in FOLDER.glob("*.so") if path.name != "libcoreclrtraceptprovider.so"]
    linked = [subprocess.run(["ldd", path], check=False, capture_output=True, text=True).stdout for path in (PROGRAM, *libraries)]
    return [line.strip() for output in linked for line in output.splitlines() if "not found" in line]


def left_behind(files_before: set[str]) -> list[str]:
    """The files that are new since then. Other programs write to /var at any time, so there only those with the app's name count."""
    def is_ours(path: str) -> bool:
        return not path.startswith("/var/") or "controllermagic" in path.lower().replace("-", "")

    return sorted(path for path in system_files() - files_before if is_ours(path))


def system_files() -> set[str]:
    found = set()
    for top in ("/etc", "/usr", "/var"):
        for folder, folders, files in os.walk(top):
            folders[:] = [name for name in folders if not os.path.join(folder, name).startswith(OTHERS_NOTES)]
            found.update(os.path.join(folder, name) for name in (*folders, *files))
    return found


def has_service_user() -> bool:
    return subprocess.run(["getent", "passwd", SERVICE_USER], check=False, stdout=subprocess.DEVNULL).returncode == 0
