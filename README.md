# Controller Magic

If you know Controller Companion, you'll be familiar with what this does.
It turns an Xbox, PlayStation, Nintendo (or any other SDL-recognized) controller into a mouse, keyboard, and media
remote outside of fullscreen games — a background tray app, not a window you keep open.

![UI](/eg.png)

## Features

- **Mouse control** — left stick moves the cursor, with tunable deadzone, sensitivity, an
  acceleration curve, and a hold-time speed ramp-up. Right stick scrolls (vertical and
  horizontal).
- **Touchpad mouse** — on a DualSense or DualShock 4 the touchpad works like a laptop's: slide to
  move the cursor, tap to click (tap twice to double-click), hold a finger still to right-click,
  and press the pad down to hold the left button for dragging. While you use a stick, a button
  or a trigger, and for a moment after, the touchpad is ignored, so a resting thumb can't move
  the cursor.
- **On-screen keyboard** — click the left stick to bring up a radial daisywheel keyboard, driven
  entirely by the controller: left stick picks a direction, the shoulder buttons and triggers
  cycle through letters and layers, A commits. On a DualSense or DualShock 4 the touchpad drives
  the wheel too: slide a finger out from the centre to pick a letter, click the pad to type it.
  Clicking the pad also types the letter picked with the stick, like A. Each letter typed shows
  large in the middle of the wheel and fades away.
- **Fullscreen-aware** — controller input is normally suppressed while a game has focus (so it
  doesn't fight with in-game controller support), except for an allowed list of apps (browsers,
  media players, Steam, Explorer) where mouse/keyboard control keeps working.
- **Streaming shortcuts** — inside a recognized streaming service (Netflix, Prime Video, Disney+,
  etc.) or Edge, the D-pad becomes arrow keys, the shoulder buttons skip to the next/previous
  episode, and X presses "Skip Intro".
- **Sound output switching** — hold the right trigger and press D-pad Up or Down to switch
  Windows to the next or previous connected sound output (speakers, headset, a monitor's
  speakers). The name of the output now in use shows briefly at the bottom of the screen.
- **Volume** — hold the left trigger and press D-pad Up or Down to turn the volume up or down;
  keep the D-pad held to keep changing it. The new level shows briefly at the bottom of the
  screen.
- **Controller lights** — on a DualSense or DualShock 4, the lightbar shows orange for mouse
  control, green while the on-screen keyboard is open, and red for mouse control on low battery.
  With several connected, they all show the same colour. A fullscreen game keeps its own lightbar
  colour. A DualSense's white LEDs under the touchpad stay off.
- **Bluetooth range guard** — if a PlayStation controller goes quiet (usually from being too far
  away), it is treated as let go rather than stuck on its last input, so the cursor doesn't drift
  off and no button stays held.
- **Turns an idle controller off** — a wireless PlayStation controller left unused for 15 minutes
  is switched off, as Steam would do if "Use HidHide" didn't hide it from Steam. Adjustable in
  Settings, or set to Never.
- **Starts with Windows** — on by default, toggleable from Settings.
- **Use HidHide** (optional, off by default) — stops the Guide/Home/Steam button from opening
  Xbox Game Bar or Steam's Big Picture mode, so it's free to be used for something else, and
  stops the left stick/D-pad from also driving Windows' built-in gamepad UI focus navigation
  (which otherwise fights with using the stick as a mouse). While it's on, other programs see no
  controller; a fullscreen game gets the real one back. Needs a one-time HidHide download
  (fetched and installed automatically behind an admin prompt the first time it's turned on)
  and may be blocked by some anti-cheat systems (BattlEye, EasyAntiCheat) while it's active. A
  controller that was already connected when hiding started (Steam grabs it at login) stays
  visible until it reconnects - a warning icon beside "Use HidHide" in Settings shows when you
  need to turn it off and on once.
- **Right-click (or double-click) the tray icon** for Settings, Pause, Restart, and Exit.
  Pause stops everything Controller Magic does (mouse, keyboard, media buttons, HidHide, idle
  power-off) and leaves the controller as if the app weren't running, until you pick Resume.
  Restarting the app always starts it unpaused.

Deadzones, sensitivity, the acceleration curve, ramp-up time, touchpad speed, the idle turn-off time, and both
app/service lists are all adjustable from Settings.

## Where data lives

| What | Folder | Variable |
|---|---|---|
| Settings (`settings.json`) | `%LocalAppData%\ControllerMagic` | none |
| Log (`app.log`) and downloaded drivers | `%LocalAppData%\ControllerMagic` | `CONTROLLERMAGIC_CACHE_DIR` |
| Driver installers copied for the elevated install | `%ProgramData%\ControllerMagic\drivers` (admin-only, fixed on purpose) | none |

Set `CONTROLLERMAGIC_CACHE_DIR` to an absolute path to move the log and the driver downloads; a
relative path is ignored and logged. The folder is read when the app starts.

## Building

Requires the [.NET 11 SDK](https://dotnet.microsoft.com/download) on Windows.

```
dotnet build "Controller Magic.slnx"
```

To produce the distributable, self-contained single-file executable:

```
dotnet publish "Controller Magic/Controller Magic.csproj" -p:PublishProfile=win-x64
```

The result lands in `Controller Magic/bin/Release/net11.0-windows/publish/win-x64/` and needs no
.NET runtime installed on the machine it runs on.

`ControllerMagic.Core` holds the code that doesn't depend on Windows, such as reading the controller
and the settings. A Linux version is being built on it; there is none to download yet.

## Verifying a download

Each GitHub Release ships the zip, the standalone exe and `SHA256SUMS.txt`, and both binaries carry
signed build provenance tying them to the tagged workflow run:

```
sha256sum -c --ignore-missing SHA256SUMS.txt
gh attestation verify ControllerMagic-<tag>-win-x64.exe -R gravenuance/Controller-Magic
```

## Running

Run the built (or published) executable directly — it has no window, just a tray icon. A second
launch while it's already running quietly exits instead of opening twice.

## Testing

```
dotnet test "Controller Magic.slnx"
```

On Linux, the Windows app and its tests don't build. The shared part and the Linux app, which is still
being written, do:

```
dotnet test --project tests/ControllerMagic.Core.Tests
dotnet test --project tests/ControllerMagic.Linux.Tests  # needs the packages dbus and python3-dbusmock
```
