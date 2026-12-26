# 0004: One repo, with a shared core for Windows and Linux
**Status:** Accepted · **Date:** 2026-12-26

## Context
Controller Magic is being ported to Ubuntu. Reading the controller (SDL), the settings, the log and
the timing rules don't depend on Windows; the tray, the windows, HidHide, Core Audio and sending
input do. Until now both kinds sat in one WinForms project, which can't run on Linux.

## Options
- **A second repo for Linux**: every fix to the shared rules would have to be made twice.
- **One app on a cross-platform UI toolkit**: replaces a Windows interface that works, before
  anything runs on Linux.
- **One repo with a shared library**: each system keeps its own app, and both use the same rules.

## Decision
`ControllerMagic.Core` (`net11.0`) holds everything that runs on both systems, and calls the system
only through interfaces such as `ISystemVolume` and `IControllerPowerOff`; `PollerPlatform` lists
the ones the poll loop needs. The Windows app implements them with Win32, and
`ControllerMagic.Linux` with what the Linux kernel and desktop offer.

## Consequences
- The core has no reference to WinForms, so using it there doesn't compile. A Win32 call does, and
  fails the `linux` CI job only when a test reaches it.
- The packages the Windows app ships are all referenced, and locked, in the core. The Linux app adds
  those of its windows, at exact versions but without a lock ([0005](0005-avalonia-for-the-linux-windows.md)).
