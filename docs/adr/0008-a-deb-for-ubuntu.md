# 0008: A .deb for Ubuntu, built by a script of our own
**Status:** Accepted · **Date:** 2026-12-27

## Context
On Linux the app needs more than its own files. Access to `/dev/uinput`, the service that hides
controllers ([0007](0007-hiding-a-pad-on-linux.md)) and the GNOME extension
([0006](0006-gnome-shell-extension.md)) each belong in a system folder that only root can write.

## Options
- **Snap or Flatpak**: update by themselves, but their sandbox allows no polkit rule, udev rule or system
  service of this kind.
- **AppImage or a tarball with an install script**: nothing tracks the files, so updating and removing them
  is our own code.
- **A .deb**: Ubuntu's own format. `apt` brings the dependencies, and updates and removes the files.

For building it, debhelper and similar tools bring conventions for packages in Ubuntu's own archive, among
them building without the network, which a .NET app doesn't do.

## Decision
A `.deb`, put together by `ControllerMagic.Linux/package/build_deb.py` with `dpkg-deb`.

- **The app comes with its own .NET** and goes to `/usr/lib/controller-magic` as separate files. A single
  file would unpack its libraries into the user's home folder, and the pad reader, a system user, has none.
- **Installing** makes the system user, gives whoever is logged in access to `/dev/uinput`, and starts
  nothing. The app starts at login from its own first start on, as on Windows.
- **Updating** gives hidden controllers back with the old files, and afterwards sends every running copy
  the signal for Restart. Otherwise an old app would talk to a new reader.
- **While files change, nobody can start the hiding service.** The app and its user may do so at any time,
  so systemd refuses it for that long, through a drop-in in `/run`.
- **Removing** ends the running copies, gives the controllers back, and takes the system user and its log
  along. What the app keeps in home folders stays, as a package may not touch those.
- **Starting the app while it runs opens Settings**, through `org.freedesktop.Application.Activate` on the
  bus name it has for the extension. That is the way in on a desktop without a tray.
- **One version for both apps**, in `Directory.Build.props`, and one tag releases them.

## Consequences
- The package is made for Ubuntu 26.04 and 26.10 on x64. Other Debian-like systems may work and aren't tested.
- Nobody updates it automatically: each version is a download from GitHub. An apt repository would solve
  that, and needs a signing key that is looked after.
- The dependencies in `package/control` are written by hand. CI installs the package on a bare Ubuntu image
  and looks for what is missing (`package_is_complete.py`).
- GNOME finds the extension at the next login only.
- An update that brings another major version of .NET could end a running app instead of restarting it, as the
  old process would load new libraries. It then starts at the next login.
- .NET's security fixes reach users with our next release only, as on Windows.
