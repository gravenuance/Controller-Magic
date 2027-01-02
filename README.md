# Controller Magic

If you know Controller Companion, you'll be familiar with what this does.
It turns an Xbox, PlayStation, Nintendo (or any other SDL-recognized) controller into a mouse, keyboard, and media
remote outside of fullscreen games — a background tray app, not a window you keep open. It runs on
Windows and on Ubuntu 26.04 and 26.10.

![UI](/eg.png)

## Features

- **Mouse control** — left stick moves the cursor, with tunable deadzone, sensitivity, an
  acceleration curve, and a hold-time speed ramp-up. Right stick scrolls (vertical and
  horizontal).
- **Touchpad mouse** — on a DualSense or DualShock 4 the touchpad works like a laptop's: slide to
  move the cursor, tap to click (tap twice to double-click), hold a finger still to right-click,
  press the pad down to hold the left button for dragging, and slide two fingers to scroll up/down
  and left/right. While you use a stick, a button or a trigger, and for a moment after, the
  touchpad is ignored, so a resting thumb can't move the cursor or scroll.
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

## On Ubuntu

Every [release](https://github.com/gravenuance/Controller-Magic/releases) after 1.16.1 has a `.deb`.
Download it and install it from the folder it is in:

```
sudo apt install ./controller-magic_*_amd64.deb
```

Log out and in once, so that GNOME finds the extension that comes with it. Then start Controller Magic
from the app grid. From then on it starts at login, which you can turn off in Settings.

Most of the above holds there too. What differs:

- **Hide from other apps** takes the place of "Use HidHide". It needs no download, and also works for a
  controller that was connected before.
- **The GNOME extension** tells the app which window is in front, whether it is full screen, and which
  screen the cursor is on. Without it, or on another desktop, the controller also moves the cursor
  in full-screen games.
- **Settings** opens from the tray icon, or by starting Controller Magic again while it runs. On a desktop
  without a tray, `killall -USR1 controller-magic` pauses and resumes it, and `-USR2` restarts it.

An update installs the same way, and a running copy restarts itself. `sudo apt remove controller-magic`
removes it, except for what it keeps in your home folder.

If something doesn't work, these logs say more:

```
less ~/.cache/ControllerMagic/app.log
journalctl -b -u controller-magic-pad.service   # hiding
```

## Where data lives

On Windows:

| What | Folder | Variable |
|---|---|---|
| Settings (`settings.json`) | `%LocalAppData%\ControllerMagic` | none |
| Log (`app.log`) and downloaded drivers | `%LocalAppData%\ControllerMagic` | `CONTROLLERMAGIC_CACHE_DIR` |
| Driver installers copied for the elevated install | `%ProgramData%\ControllerMagic\drivers` (admin-only, fixed on purpose) | none |

On Ubuntu:

| What | Folder | Variable |
|---|---|---|
| Settings (`settings.json`) | `~/.config/ControllerMagic` | `XDG_CONFIG_HOME` |
| Log (`app.log`) | `~/.cache/ControllerMagic` | `XDG_CACHE_HOME`, `CONTROLLERMAGIC_CACHE_DIR` |
| Start at login (`controller-magic.desktop`) | `~/.config/autostart` | `XDG_CONFIG_HOME` |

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

`ControllerMagic.Core` holds the code both systems share, such as reading the controller and the settings,
and `ControllerMagic.Linux` is the Ubuntu app. Its package is built on Ubuntu:

```
dotnet publish ControllerMagic.Linux -c Release -r linux-x64 --self-contained -o /tmp/app
python3 ControllerMagic.Linux/package/build_deb.py /tmp/app .
```

## Verifying a download

Each GitHub Release ships the zip, the standalone exe, the `.deb` and `SHA256SUMS.txt`. The first three
carry signed build provenance tying them to the tagged workflow run:

```
sha256sum -c --ignore-missing SHA256SUMS.txt
gh attestation verify ControllerMagic-<tag>-win-x64.exe -R gravenuance/Controller-Magic
gh attestation verify controller-magic_<version>_amd64.deb -R gravenuance/Controller-Magic
```

## Running

Run the built (or published) executable directly — it has no window, just a tray icon. A second
launch while it's already running quietly exits instead of opening twice; on Ubuntu it opens Settings.

## Testing

```
dotnet test "Controller Magic.slnx"
```

On Linux, the Windows app and its tests don't build. The shared part and the Linux app do:

```
dotnet test --project tests/ControllerMagic.Core.Tests
dotnet test --project tests/ControllerMagic.Linux.Tests  # needs the packages dbus and python3-dbusmock
```

The scripts in `tests/linux-desktop` run the installed package on a virtual desktop, in GNOME Shell and with an
emulated controller. They change the system they run on, so they are for throwaway ones, such as CI's.
`pad_drives_desktop.py` also passes in a throwaway WSL distribution: as root, install what `.github/workflows/ci.yml`
installs for it, run `umount /tmp/.X11-unix && mkdir -p /tmp/.X11-unix && chmod 1777 /tmp/.X11-unix`, then
`systemctl unmask systemd-udevd.service systemd-udevd-control.socket systemd-udevd-kernel.socket` and
`systemctl start systemd-udevd`.

## License

[MIT](LICENSE). The libraries, fonts and icons that come with the apps have their own; see the
`THIRD-PARTY-NOTICES.txt` of each.
