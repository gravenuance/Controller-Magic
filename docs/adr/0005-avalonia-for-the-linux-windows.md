# 0005: Avalonia for the windows on Linux
**Status:** Accepted · **Date:** 2026-12-26

## Context
WinForms doesn't run on Linux, so the tray menu, the Settings window and later the keyboard wheel need
another toolkit there. They should look like the Windows version's.

## Options
- **GTK**: looks at home on Ubuntu, but its C# bindings are maintained by few people, it has no tray
  icon since version 4, and its own look would have to be worked against.
- **Avalonia**: C#, draws everything itself, so it can match the Windows version, and has a tray icon.

## Decision
Avalonia, in `ControllerMagic.Linux` only; the Windows app keeps WinForms. The colours (`Palette`) and
the sliders with their names, ranges and readings (`SliderDefinition`) are in the core and used by
both. Layout, controls and other texts exist twice, so a change to one Settings window has to be made
in the other.

- **Fonts:** Segoe UI, Consolas and the Windows icon font can't be passed on. Selawik (Microsoft's open
  font with Segoe UI's measurements), Inconsolata and Fluent UI System Icons stand in for them.
- **Two settings have other names:** "Start at login" for "Start with Windows", and "Hide from other
  apps" for "Use HidHide", which is a Windows driver.
- **X11, drawn without the graphics driver:** GNOME shows it through XWayland. For one small window the
  driver would cost more memory than it saves work.
- **Menu icons are grey:** the desktop draws the menu, light or dark, and grey can be read on both.

## Consequences
- The tray icon needs a desktop that shows app indicators. Ubuntu comes with the extension for it; on
  plain GNOME there is no icon, and `killall -USR1` and `-USR2` stay the way to pause and restart.
- Without `DISPLAY` the app runs without tray and window. If the X server ends while the app runs, Xlib ends
  the app too; it saves its settings first.
