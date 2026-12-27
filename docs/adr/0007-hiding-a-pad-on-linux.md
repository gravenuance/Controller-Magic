# 0007: A system service that hides the pad and reads it
**Status:** Accepted · **Date:** 2026-12-27

## Context
Linux has no HidHide. A pad is hidden by handing its device nodes to a system group and reconnecting it
(`docs/controller-stack.md`, "Hiding a pad on Linux"). That takes root, and afterwards only a process in that
group can read the pad. The app itself can't be in the group: GNOME's extension couldn't check it any more
(ADR 0006), and everything it starts would inherit the access.

The app also has to create a virtual mouse and keyboard through `/dev/uinput`, which Ubuntu keeps to root.

## Options for hiding and reading
- **A setgid reader**: any program can start it with an environment of its choice, and both .NET and SDL
  load code named in environment variables.
- **`pkexec` for each change, plus a separate reader**: two parts that have to agree, and a crash leaves the
  pad hidden until the next start.
- **A D-Bus service that runs as root all the time**: more of our code as root, and it has to check its
  callers itself.
- **One systemd service that is the reader**, and hides the pad before it starts and restores it after it
  ends.

## Decision
`controller-magic-pad.service`, started and stopped by the app through `systemctl`. It is never enabled.

- **Hidden means the service runs.** Its root steps before and after (`ExecStartPre`, `ExecStopPost`) hide
  and restore, so systemd gives the pad back however the reader ends. The reader ends itself when the app
  closes its connection, so a crash of the app gives the pad back too. A reader that hangs is stopped by the app.
- **Nothing counts as restored until it is checked.** The script records each pad before it disconnects it, tries
  again when one doesn't come back, and keeps the record until all of them have. As long as the record is there after a
  stop, the app runs the service again: systemd calls a stop a success even when the step after it failed.
- **Root code is one short Python script,** `pad_hiding.py`, that takes no input from the user: it hides every
  controller there is, now and as they arrive. It leaves alone those other programs emulate through uinput, as
  Steam does; it can't tell those made through uhid from Bluetooth pads.
- **polkit decides who may start and stop it:** a rule allows exactly those two verbs on exactly this unit,
  for whoever is logged in and active at the computer, without a password. It refuses a transient unit of that
  name, which would run anything as root.
- **The reader is an ordinary system user,** `controllermagic`, in a sandbox that opens input devices and
  nothing else. It is the app's own program with another argument, so both read a pad with the same code.
- **They talk over `/run/controller-magic/pad.sock`.** The app asks once per tick and gets the pad's state
  back. The reader answers one program at a time, only for the user who is active at the computer, and ends
  when that changes.
- **`/dev/uinput` gets a `uaccess` rule,** as Steam's own package has it.

## Consequences
- Any program of the active user can hide and restore the pad, or read it through the socket. It could read
  the pad before as well: this keeps Steam's hands off, it is no protection from hostile programs.
- Any program of the active user can create virtual keyboards. Handing the device to the app alone would
  look safer and wouldn't be: a program of the same user can load its own code into the app.
- Joysticks and wheels are hidden along with pads, since their descriptors don't tell them from cheap pads.
  A full-screen game gets all of them back.
- Steam's own controllers aren't hidden, and don't drive the app while hiding is on: their descriptors start with a
  mouse or keyboard, and a device that does is never touched.
- A program that opened `/dev/uinput` while its user was active can still use it after a switch of users. Steam's
  rule has the same gap.
- The caller of `systemctl` also picks how systemd queues the job, which the rule doesn't get to see. With
  `--job-mode=flush` it can cancel other jobs that are waiting.
- Hiding and restoring reconnects the pad each time.
- Hiding needs the installed package. A build under development reads the pad itself and shows the setting
  as unavailable.

## How it is tested
- **WSL:** an emulated USB pad (USB/IP) goes through the kernel's real HID and hidraw code, udev, polkit,
  systemd and the reader.
- **CI:** the same, on a kernel with the PlayStation driver, which WSL's lacks.
- **Only on a real desktop:** Steam, Bluetooth, the kernel's Nintendo and Xbox drivers, and locking, sleep and
  switching users.
