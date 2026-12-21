# Controller stack: what each dependency does and what could replace it

Written 2026-12-21. Recommendation: read every pad through SDL3 and drop the XInput reader. Keep ViGEmBus and HidHide, but talk to HidHide directly instead of through its NuGet package. That takes the app from 7 direct packages to 2 (ppy.SDL3-CS and Nefarius.ViGEm.Client) and from 8 resolved packages, counting transitive ones, to 2. Every pad family (Xbox, PlayStation, Nintendo, USB and Bluetooth) keeps working, because SDL3 already reads all three.

The decisions marked **Pick** below are yours. Each one lists the options with the recommended one first.

## Pick 1: do games still need the virtual Xbox pad?

The virtual pad (ViGEmBus) exists so a game that only understands Xbox pads sees one, while HidHide hides the real pad so the game doesn't get every press twice.

- **Yes, keep the virtual pad (recommended unless you say otherwise).** Games that don't support PlayStation or Nintendo pads natively keep working. ViGEmBus and HidHide stay installed.
- **No, desktop control only.** Mouse, keyboard and media control don't need a virtual pad, so ViGEmBus and its package go. HidHide then has only one job left: hiding the pad from Steam so the Guide button doesn't open Big Picture (ADR 0003). If you don't need that either, HidHide goes too and the app needs no drivers at all.
- **Optional.** Keep both, but install and start them only when the "virtual pad" setting is on. This costs a code path that is off for most sessions and so gets less testing.

## Per dependency

| Package | Version | Licence | What it does here | Recommendation |
|---|---|---|---|---|
| ppy.SDL2-CS (with SDL2) | 1.0.741-alpha | SDL: zlib; bindings: not stated in the package | Reads PlayStation and Nintendo pads, with touchpad, lightbar, player LEDs, battery and rumble | **Replace** with ppy.SDL3-CS |
| Vortice.XInput | 3.8.3 | MIT | Reads Xbox pads through XInput | **Drop**: SDL3 reads Xbox pads, wired and wireless |
| Nefarius.ViGEm.Client | 1.21.256 | MIT | Drives the virtual Xbox 360 pad | **Keep** (or drop under Pick 1) |
| Nefarius.Drivers.HidHide | 3.5.1 | MIT | Hides the real pad (6 calls on `HidHideControlService`) and downloads the HidHide installer (`HidHideSetupProvider`) | **Replace** with a small wrapper over HidHide's control device (Pick 2) |
| Nefarius.Utilities.DeviceManagement | 6.2.0 | MIT | Two calls: interface path to instance ID, and enumerating devices by interface GUID (`HidHideBridge.cs:97,113`) | **Replace** with two CfgMgr32 P/Invokes |
| NJsonSchema.Annotations | 11.6.2 | MIT | Nothing directly: present only so `HidHideSetupProvider`'s response can be deserialized | **Drop** with the setup provider |
| Newtonsoft.Json | 13.0.4 | MIT | Same as above | **Drop** with the setup provider |

All licences except SDL2-CS's bindings come from the packages' own `.nuspec` files.

The HidHide package is the reason step 8 can't stop at removing our own references. `Nefarius.Drivers.HidHide` itself depends on `Nefarius.Utilities.DeviceManagement` and `Nefarius.Vicius.Abstractions` (`dotnet list package --include-transitive`; its Microsoft dependencies come from the .NET 11 framework). While it stays, DeviceManagement stays with it. Removing the package is what removes the rest.

### SDL2 to SDL3

SDL3 (zlib, 3.4.22 stable since 1 Dec 2026) has HIDAPI drivers for PS4, PS5, Switch Pro, Joy-Con and Xbox pads, and covers XInput, Windows.Gaming.Input and Raw Input itself. ppy.SDL3-CS comes from the same maintainer as the SDL2 bindings the app uses now (osu!), so the reader ports function for function. One reader for every pad also removes the XInput-versus-SDL choice that caused B116.

What to check during the port:

- The virtual pad must not be read back as a real one. Filter it by VID/PID `045E:028E` and by its device path.
- Idle power-off drops the Bluetooth link through `BluetoothApis.dll` (ADR 0003). SDL3 has no call that switches a pad off, so that P/Invoke probably stays.

### Talking to HidHide (Pick 2)

The app uses six members of `HidHideControlService`: `IsInstalled`, `IsActive`, `ApplicationPaths`, `AddApplicationPath`, `BlockedInstanceIds` and `AddBlockedInstanceId`.

- **Own wrapper over the HidHide control device (recommended).** Open the device, then send it the IOCTLs that get and set the allow list, the block list and the active flag. That's about 100 lines and no package, and the app still reads the current state before changing it, as it does now.
- **Run HidHideCLI**, as DualPad does (`--app-reg`, `--dev-hide`, `--cloak-on`). This needs no P/Invoke, but it starts a process for every change and depends on finding the CLI's install path. Reading the current state means parsing the CLI's text output.
- **Keep the package and stop using only its setup provider.** That drops the two JSON packages, but DeviceManagement and Vicius.Abstractions stay.

Installing HidHide currently asks Nefarius's update server for the latest release (`DriverInstaller.cs:122-129`). Without the package, the installer would use a pinned release URL checked against the same Authenticode signer, which is how ViGEmBus is installed already (`DriverInstaller.cs:31`). The cost is bumping that URL by hand when HidHide releases.

### ViGEmBus

The driver was archived on 2 Nov 2023 after a trademark dispute and gets no more updates (https://docs.nefarius.at/projects/ViGEm/End-of-Life/), but it is signed and works. x360ce v4 still bundles it, so it isn't only this app relying on it. Keep it until it stops working.

When it does, the exit path is **VIIPER** (https://github.com/Alia5/VIIPER). It emulates USB devices in user space over USB/IP and covers Xbox 360, DS4, DualSense, Switch 2 Pro, keyboard and mouse. It has a C# client on NuGet (`Viiper.Client`, MIT). Its core is GPL-3.0 and runs as a separate process, and it needs the usbip-win2 kernel driver, so it would replace one driver with another. It is young, and I couldn't verify the date of its last commit.

## Reference projects

| Project | Licence | What it shows | Use |
|---|---|---|---|
| [alerm04/DualPad](https://github.com/alerm04/DualPad) | MIT | A DualSense-to-Xbox tray app in C#. Its core has one package (Nefarius.ViGEm.Client): it reads raw HID through about 115 lines of `hid.dll`, `setupapi.dll` and `kernel32.dll` P/Invokes with its own DualSense protocol code and Bluetooth CRC32, and drives HidHide through HidHideCLI | It is lean because it supports only the DualSense. Reading Xbox and Nintendo pads the same way would mean owning their protocols too, which is what SDL3 already does. Worth borrowing: the HidHideCLI option above |
| [schmaldeo/DS4Windows](https://github.com/schmaldeo/DS4Windows) | GPL-3.0 | Raw HID parsing in C# for DS4, DualSense, Switch Pro and Joy-Con, USB and Bluetooth. Archived 5 Mar 2026 | Read for ideas only: GPL code can't be copied into this MIT app |
| [libsdl-org/SDL](https://github.com/libsdl-org/SDL) `src/joystick/hidapi/` | zlib | The permissively licensed reference for each pad's report format | Read when a pad misbehaves under SDL3 |
| Linux `drivers/hid/hid-playstation.c`, `hid-nintendo.c` | GPL-2.0 | The authoritative report-format documentation | Read only |

Rejected as the input layer: **GameInput** (a C++ API that needs a redistributable, and its Nintendo support is new) and **parsing HID reports ourselves** (we would own every quirk of every pad).

## Linux port

The recommended stack also moves a later Linux port closer:

| Job | Windows | Linux |
|---|---|---|
| Read the pad | SDL3 | SDL3 (same code) |
| Virtual pad | ViGEmBus | `uinput` |
| Hide the real pad | HidHide | `EVIOCGRAB` on the evdev node, or a udev rule |
| Switch an idle Bluetooth pad off | `BluetoothApis.dll` | BlueZ `Device1.Disconnect` over D-Bus |
