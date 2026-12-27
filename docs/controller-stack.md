# Controller stack: what each dependency does and what replaces it

Written 2026-12-21; decisions taken the same day. Every pad is read through SDL3, the XInput reader goes, and the virtual Xbox pad (ViGEmBus) goes. HidHide stays, driven by the app's own wrapper instead of its NuGet package. That takes the app from 7 direct packages (8 counting transitive ones, per `dotnet list package --include-transitive`) to 1: ppy.SDL3-CS. HidHide becomes the only driver. Every pad family (Xbox, PlayStation, Nintendo, USB and Bluetooth) keeps working, because SDL3 reads all three.

## Decision 1: no virtual Xbox pad

The virtual pad stood in for the real one while HidHide hid it, so other programs saw a pad without a Guide button. Fullscreen games don't need it: when the foreground window fills a monitor and isn't a watched process, the app un-hides the real pad and stands down (`FullscreenWatcher`, `ControllerPoller.RunTick`), so the game reads it directly.

What is lost: windowed games, games that aren't in the foreground, and fullscreen watched processes (by default browsers and Steam, so cloud gaming in a browser too) read the virtual pad today. It carries the buttons, triggers and right stick, with the left stick and D-pad held neutral because the app is using them. Without it, these programs see no pad while HidHide is on, and they get the real pad back when hiding is turned off.

HidHide stays for the desktop. It hides the pad so the app's own bindings are the only thing acting on it, and so Steam's Guide button doesn't open Big Picture (ADR 0003). The user chose this on 2026-12-21.

What goes with ViGEmBus: `VigemBridge.cs`, `VirtualPadReportMapper.cs`, `VirtualPadRetry`, the ViGEmBus half of `DriverInstaller` and `DriverDependency`, the ViGEm parts of the elevated install (`DriverInstallProtocol`'s `Vigem` kind, arguments and exit-code bits, `ElevatedDriverInstall`, `DriverPackages`), the Settings driver check, and the virtual-pad slot exclusion that B117 and B118 fixed. `GamepadPassthroughController` shrinks to hiding and un-hiding the pad. The `IsVirtual` filter stays, so virtual pads that other tools create are never put on the block list.

## Decision 2: the app's own HidHide wrapper

The app used six members of `HidHideControlService`: `IsInstalled`, `IsActive`, `ApplicationPaths`, `AddApplicationPath`, `BlockedInstanceIds` and `AddBlockedInstanceId`. A wrapper opens the HidHide control device and sends it the IOCTLs that get and set the allow list, the block list and the active flag. That's about 100 lines and no package, and the app still reads the current state before changing it, as it does now. The user had no preference between the options, so this takes the recommended one.

The options not taken:

- **Running HidHideCLI**, as DualPad does (`--app-reg`, `--dev-hide`, `--cloak-on`). It needs no P/Invoke, but it starts a process for every change and depends on finding the CLI's install path. Reading the current state means parsing the CLI's text output.
- **Keeping the package and using only its control service.** That drops the two JSON packages, but `Nefarius.Utilities.DeviceManagement` and `Nefarius.Vicius.Abstractions` stay, because the HidHide package depends on them itself.

The wrapper is `HidHideControlDevice.cs` (the control device), `MultiString.cs` (the driver's list format) and `DeviceTree.cs` (the CfgMgr32 lookups). The driver replaces a list whole, so `HidHideBridge` always writes back every entry it read plus its own.

Installing HidHide used to ask Nefarius's update server for the latest release. The installer now uses a pinned release URL (`DriverPackages.HidHideUrl`), checked against the same Authenticode signer. The cost is bumping that URL by hand when HidHide releases.

## Per dependency

| Package | Version | Licence | What it does here | Decision |
|---|---|---|---|---|
| ppy.SDL2-CS (with SDL2) | 1.0.741-alpha | SDL: zlib; bindings: not stated in the package | Reads PlayStation and Nintendo pads, with touchpad, lightbar, player LEDs (a raw DualSense effects packet) and battery | **Replaced** with ppy.SDL3-CS 2026.1217.0 (SDL 3.5.0: zlib; bindings: MIT) |
| Vortice.XInput | 3.8.3 | MIT | Reads Xbox pads through XInput | **Drop**: SDL3 reads Xbox pads, wired and wireless |
| Nefarius.ViGEm.Client | 1.21.256 | MIT | Drives the virtual Xbox 360 pad | **Drop** (decision 1) |
| Nefarius.Drivers.HidHide | 3.5.1 | MIT | Hides the real pad and downloads the HidHide installer (`HidHideSetupProvider`) | **Replace** with the app's own wrapper (decision 2) |
| Nefarius.Utilities.DeviceManagement | 6.2.0 | MIT | Two calls: interface path to instance ID, and enumerating devices by interface GUID | **Replace** with two CfgMgr32 P/Invokes |
| NJsonSchema.Annotations | 11.6.2 | MIT | Nothing directly: present only so `HidHideSetupProvider`'s response can be deserialized | **Drop** with the setup provider |
| Newtonsoft.Json | 13.0.4 | MIT | Same as above | **Drop** with the setup provider |

All licences except SDL2-CS's bindings come from the packages' own `.nuspec` files, as does the SDL3-CS bindings' MIT. `Nefarius.Vicius.Abstractions`, the eighth package, arrives through the HidHide package and goes with it.

### SDL2 to SDL3

SDL3 (zlib) has HIDAPI drivers for PS4, PS5, Switch Pro, Joy-Con and Xbox pads, and reads XInput and DirectInput pads itself. ppy.SDL3-CS (MIT) comes from the same maintainer as the SDL2 bindings the app used (osu!), so the reader ported function for function. The reader is ported (`Sdl3PadReader.cs`); the pinned ppy.SDL3-CS 2026.1217.0 bundles SDL 3.5.0, not the 3.4.x this doc first assumed. The hint `SDL_HINT_JOYSTICK_HIDAPI_PS5_RUMBLE`, set only to switch a Bluetooth DualSense to its full reports, became `SDL_HINT_JOYSTICK_ENHANCED_REPORTS` (confirmed in the bindings and the native library). That SDL has no Raw Input or Windows.Gaming.Input joystick driver, so the USER-object leak's hint is gone; the reader turns the GameInput driver off. Xbox pads come through SDL's XInput backend, which reports an `XInput#` placeholder instead of a device path (checked with a wired Hori pad, SDL's default hints), so `HidHideBridge` still hides every physical XInput pad when one is in use. SDL3 has no accelerometer-timestamp getter, so the Bluetooth range guard takes its stamp from the accelerometer sensor events.

One reader doesn't by itself prevent B116 (an idle pad taking over from the one in use): whichever pad SDL lists first would win. The reader therefore keeps every pad open, and `ActivePadSelector` moves control only on a new button press, or to a pad that has just connected while the current one has pressed nothing since it got control (a pad without a device path never takes over this way from one that has it, since it may be a mirror).

Idle power-off drops the Bluetooth link through `BluetoothApis.dll` (ADR 0003). SDL3 has no call that switches a pad off, so that P/Invoke stays.

### If a virtual pad is ever needed again

ViGEmBus was archived on 2 Nov 2023 after a trademark dispute and gets no more updates (https://docs.nefarius.at/projects/ViGEm/End-of-Life/), though it is signed and still works. A new virtual pad would use **VIIPER** (https://github.com/Alia5/VIIPER) instead. It emulates USB devices in user space over USB/IP and covers Xbox 360, DS4, DualSense, Switch 2 Pro, keyboard and mouse, with a C# client on NuGet (`Viiper.Client`, MIT). Its core is GPL-3.0 and runs as a separate process, and it needs the usbip-win2 kernel driver. It is young, and the date of its last commit wasn't verified.

## Reference projects

| Project | Licence | What it shows | Use |
|---|---|---|---|
| [alerm04/DualPad](https://github.com/alerm04/DualPad) | MIT | A DualSense-to-Xbox tray app in C#. Its core has one package (Nefarius.ViGEm.Client): it reads raw HID through about 115 lines of `hid.dll`, `setupapi.dll` and `kernel32.dll` P/Invokes with its own DualSense protocol code and Bluetooth CRC32, and drives HidHide through HidHideCLI | It is lean because it supports only the DualSense. Reading Xbox and Nintendo pads the same way would mean owning their protocols too, which is what SDL3 already does |
| [schmaldeo/DS4Windows](https://github.com/schmaldeo/DS4Windows) | GPL-3.0 | Raw HID parsing in C# for DS4, DualSense, Switch Pro and Joy-Con, USB and Bluetooth. Archived 5 Mar 2026 | Read for ideas only: GPL code can't be copied into this MIT app |
| [libsdl-org/SDL](https://github.com/libsdl-org/SDL) `src/joystick/hidapi/` | zlib | The permissively licensed reference for each pad's report format | Read when a pad misbehaves under SDL3 |
| Linux `drivers/hid/hid-playstation.c`, `hid-nintendo.c` | GPL-2.0 | The authoritative report-format documentation | Read only |

Rejected as the input layer: **GameInput** (a C++ API that needs a redistributable, and its Nintendo support is new) and **parsing HID reports ourselves** (we would own every quirk of every pad).

## Linux port

The chosen stack also moves a later Linux port closer:

| Job | Windows | Linux |
|---|---|---|
| Read the pad | SDL3 | SDL3 (same code) |
| Send mouse and key input | `SendInput`, `SetCursorPos` | A virtual device through `/dev/uinput` (below) |
| Hide the real pad | HidHide | A udev rule plus reconnecting the pad's driver (below) |
| Switch an idle Bluetooth pad off | `BluetoothApis.dll` | BlueZ `Device1.Disconnect` over D-Bus |
| See and move other apps' windows | `user32.dll` | An extension for GNOME Shell (below) |

### Sending input on Linux

Wayland lets no program read or place the cursor, so the Linux app makes a virtual mouse and keyboard through the kernel's uinput and moves the cursor in steps. `tests/linux-desktop/pad_drives_desktop.py` checks the whole path, from a virtual pad to the events that device sends.

- **One device for both.** A Ctrl+click has to arrive in order, which two devices don't guarantee.
- **The device has a Tab key it never uses.** udev only calls a device a keyboard when it has every key code from 1 (Esc) to 31 (S).
- **A click's modifier is held 30 ms longer.** libinput, which most desktops read input through, reports the release of a click under 25 ms that much later, so Ctrl would be up first.
- **The user needs write access to `/dev/uinput`,** which Ubuntu gives only to root. The installer has to arrange it.

Still to be seen on a real desktop: how the desktop's own pointer acceleration feels on top of the stick's curve. Windows avoids that by placing the cursor.

### Sound on Linux

`SoundServer` runs `pactl`, which every Ubuntu desktop has and which works with PipeWire and PulseAudio alike. The desktop script checks it on a real sound server with two outputs that play to nowhere.

- **A step sets every channel's volume itself.** `pactl set-sink-volume +6%` adds the same amount to each, which shifts the balance, and goes over 100%.
- **Sockets with nothing plugged in are left out.** A graphics card can list an output for each of its sockets; `pactl` marks the port "not available".
- **Only outputs that the sound card's current profile offers are listed.** On some computers HDMI and the speakers belong to one card with a profile for each; switching between those needs the desktop's own settings.

### Switching an idle pad off on Linux

`BluezPowerOff` runs `busctl`, which comes with systemd, asks BlueZ for its devices and calls `Disconnect` on the connected one with the pad's address. BlueZ allows this to every user. `BluezBusTests` checks it with the real `busctl` and a mock BlueZ.

- **`busctl`'s JSON isn't used.** Up to systemd 259.5, which Ubuntu 26.04 came with, it fails as soon as BlueZ lists a device with manufacturer data.
- **A pad on USB is left alone.** BlueZ may know its address from an earlier pairing, but doesn't list it as connected.
- **The address comes from the kernel when SDL has none** (`LinuxInputDevice`). SDL reports it only for a pad it reads through hidraw, which Ubuntu doesn't allow without Steam's udev rules. The kernel has it for every Bluetooth pad, so Xbox pads can be switched off too, which they can't on Windows.

Still to be seen on a real desktop: a real PlayStation and a real Xbox pad switching off.

### Windows and the cursor on Linux

On Wayland only the desktop knows which window is in front, whether it is full screen and where the cursor is, so the app has an extension for GNOME Shell (ADR 0006). `ControllerMagic.Linux/gnome-shell` holds the extension, `ShellExtension` the app's end, and `GnomeWindows.cs` what the shared code makes of it. `tests/linux-desktop/gnome_tells_about_windows.py` runs both ends in a real GNOME Shell with two virtual screens.

- **The extension waits for the app's name on the session bus,** then sends the app a signal for each change of the window in front. The app asks for the cursor's screen and the list of windows only when it needs them.
- **The focus stays where it is during a click on the dock.** So the window in use at the click isn't one the click brought up (`TaskbarClickFollower`). On Windows the taskbar takes the focus.
- **A screen goes by its connector's name, such as DP-1.** With differently scaled screens, X11 coordinates aren't the desktop's.
- **Borderless games count as full screen.** GNOME makes an X11 window of the screen's size full screen by itself.
- **While GNOME's overview is open, nothing counts as full screen,** so the pad works there.

Still to be seen on a real desktop: Steam and Proton games, and locking and unlocking the screen.

### Hiding a pad on Linux

Hiding works on Ubuntu 26.04 without a driver of our own. In a proof of concept on 2026-12-26, the steps below hid a real DualSense on USB from a normal user's programs, while a reader of ours kept the pad. It ran in WSL, so Steam itself hasn't been tried yet, and a test rule stood in for the access a desktop login gives the user. Virtual Xbox pads were hidden with the same kind of rule plus `udevadm trigger`, which leaves connections that are already open working.

The device nodes are handed to a system group, `controllermagic`, which the installer has to create (`groupadd --system`). The app's pad reader runs in that group and the user's account must not be in it, or Steam would keep its access. Hiding takes root and three steps:

1. Write this rule to `/run/udev/rules.d/72-controllermagic-hide.rules`, creating the folder if it is missing. This example matches every USB DualSense, by the HID parent's name:

   ```
   ACTION!="remove", SUBSYSTEM=="input|hidraw", KERNEL=="event*|js*|hidraw*", KERNELS=="0003:054C:0CE6.*", TAG-="uaccess", OWNER:="root", GROUP:="controllermagic", MODE:="0660", RUN:="/usr/bin/setfacl -b $devnode"
   ```

2. Run `udevadm control --reload`.
3. Unbind the pad from its HID driver and bind it again, through `unbind` and `bind` in the driver's sysfs folder. The kernel then drops every open connection, so a program that was already reading the pad loses it.

Restoring deletes the rule and repeats steps 2 and 3. Nothing has to keep running while a pad is hidden. It stays hidden when it is unplugged and plugged in again, and a reboot clears `/run`.

What to avoid. The first point wasn't tested, the rest come from the tests:

- **`EVIOCGRAB` isn't enough.** It stops other readers of the input device but not of the hidraw node, which Steam's own udev rules open for PlayStation and Nintendo pads.
- **`RUN` has to be final (`:=`).** With `RUN+=`, later rules could still match the `uaccess` tag that this rule had removed. The test's stand-in rule gave the user access back 18 of 20 times on the hidraw node, 20 of 20 on the joystick node and 0 of 20 on the event node. Ubuntu's own `73-seat-late.rules` matched and queued its step too. With `RUN:=` it was 0 of 20 on all three.
- **Permissions alone don't close a connection.** Without step 3, a program that ignores udev events keeps reading until the pad reconnects.
- **Don't recreate device nodes by hand.** The kernel doesn't delete a node it didn't make, so it outlives the pad and blocks its return.
- **Don't match `hidrawN`.** The number can change when a pad reconnects while its old node is still open. Telling two identical pads apart needs the USB port or the Bluetooth address.

InputPlumber was considered and rejected: it offers other programs a virtual pad, which Steam would see too, and it is GPL-3.0.

**Go for the next step**, a test on a real desktop from a live USB stick. It has to answer what WSL can't:

- Whether Steam loses the pad, and the Guide button no longer opens Big Picture.
- Whether hiding holds against the access a real desktop login gives, also after locking the screen, switching users and sleep.
- Whether step 3 works over Bluetooth, and with the kernel's `hid-playstation` and `hid-nintendo` drivers. WSL used `hid-generic`.
- Whether a game that is already fullscreen sees the pad drop out when it gets it back, since each hide or restore reconnects the pad.
- How to do step 3 for Xbox pads on USB. Their `xpad` driver is a USB driver, not a HID one.
