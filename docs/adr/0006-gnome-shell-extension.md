# 0006: An extension for GNOME Shell
**Status:** Accepted · **Date:** 2026-12-27

## Context
The app stands down for full-screen games, has shortcuts for videos, and moves a window opened from the
taskbar to the cursor's screen. For that it has to know the window in front and move windows. Ubuntu 26.04
has GNOME 50 on Wayland only, where no app can see another app's windows.

## Options
- **X11 through XWayland**: sees only X11 apps. Browsers, where videos play, are Wayland apps by now.
- **GNOME's own interfaces**: `org.gnome.Shell.Introspect` answers GNOME's own parts only, the portals
  don't cover windows, and Mutter has no protocol for them. The accessibility interface tells neither
  full screen nor the place of a window.
- **An existing extension**: those that can move windows let every program read all titles.
- **An extension of our own**: runs inside GNOME Shell, which knows all of it.

## Decision
An extension of our own, `controller-magic@gravenuance.github.io`, which comes with the app.

- **It passes on only what the features need.** Of the window in front: its number, process, screen, whether
  it is an app's own window and whether it is full screen; its title and class only while it is. On request:
  the cursor's screen, whether the cursor is on the top bar or dock, and the numbers of the open windows with
  whether they are minimized. It can move a window to another screen, nothing else.
- **It answers Controller Magic alone.** The caller must own the app's name on the session bus and run from
  `/usr/lib/controller-magic/controller-magic`, which only the installer can write. Signals go to that
  caller, not to everyone on the bus.
- **The app turns it on once,** at its first start. Whoever turns it off keeps it off.

## Consequences
- That check keeps out programs that just ask. It can't stop one that is out to spy: a program of the same
  user can watch the session bus, or load its own code into Controller Magic.
- GNOME looks for new extensions at login, so it works after the first log-out and login. Without it the
  rest of the app works as usual.
- `metadata.json` names the GNOME versions it was tested with, and GNOME doesn't load it in others. Each
  new one needs a run of `gnome_tells_about_windows.py` and a release.
- Copies run from another folder, such as a build under development, get no answers.
- Other desktops than GNOME have none of this.
