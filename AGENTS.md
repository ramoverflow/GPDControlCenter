# AGENTS.md — GPD Control Center

This file is the persistent engineering brief for future development sessions.
Read it before changing code, packaging, or the live system.

## Project identity

- **Product:** GPD Control Center
- **Target device:** GPD Win Max 2 **G1619-04** only (Ryzen 7 7840U, Radeon 780M)
- **Version:** `1.0.0` is intentionally frozen. Do not bump to `1.0.1` until the
  user explicitly asks.
- **License:** MIT. Root `LICENSE` is the canonical GitHub MIT template.
- **Required attribution:** `A Product Made By Deepseek+OpenCode`
  - Keep it in the main window footer, the About page, and `README.md`.
  - Do not add other AI-tool credits.
- **Copyright line:** `Copyright (c) 2026 Deepseek+OpenCode`.
- **Repo history:** fresh project history. The old HHD history and `bak/` reference
  tree were deleted intentionally. Do not reintroduce them.

## Hard architecture rules

- `src/` contains exactly **two projects**:
  - `GPDControl.Daemon` — root systemd service.
  - `GPDControl.Desktop` — Avalonia desktop UI, always runs as the desktop user.
- Shared IPC contracts live in `src/Shared/` and are linked into both projects.
  Do **not** add a third `.csproj` under `src/`.
- The daemon owns all hardware access: evdev, hidraw, UHID, IIO, hwmon,
  `/proc/acpi/call`, backlight and fan PWM.
- The UI must never read/write hardware or run as root. It talks only to the
  Unix socket.
- IPC is newline-delimited JSON-RPC 2.0 over
  `/run/gpd-control-center/daemon.sock`. No HTTP, no TCP listener.
- Socket is `root:gpdcc`, mode `0660`. Add the desktop user to `gpdcc`; a
  re-login/reboot is required before the app-grid launcher can connect.
- Use only `System.Text.Json` source generation. No reflection-based JSON,
  dynamic proxy, runtime DI, ReactiveUI, Newtonsoft, YAML, or database.
- Avalonia must remain NativeAOT safe: compiled bindings (`x:CompileBindings`),
  no runtime XAML loading, no reflection-based view locator, no third-party
  chart/control libraries that are not AOT verified.

## System safety rules (mandatory)

These rules exist because an accidental `chmod 666 /dev` made the system
unusable until reboot. Treat any command that can change path resolution,
permissions, ownership, mounts, or boot files as destructive.

- **Never** run `shutdown`, `reboot`, `poweroff`, `halt`, or
  `systemctl poweroff/reboot/suspend/hibernate`, and never schedule them.
  Power-state changes are controlled by the user only, even after a task is
  complete.
- **Never** run `chmod`, `chown`, `setfacl`, `mount`, `umount`, `swapoff`,
  `rm -rf`, or `dd` against system directories: `/`, `/dev`, `/proc`, `/sys`,
  `/run`, `/etc`, `/usr`, `/boot`, `/var`, `/home`, or their immediate
  children. This includes recursive and wildcard variants.
- **Never** change permissions of a directory to make a device node or a
  single file accessible. Device access belongs in udev rules shipped by the
  RPM (`packaging/99-gpd-control-center.rules`), not in ad-hoc `chmod`.
- **Never** pass an unquoted or unchecked variable to `chmod`, `chown`, `rm`,
  `mv`, `dd`, or `mount`. Before the command, assert that the path is
  non-empty, absolute, and the expected type:
  `[ -n "$path" ] && [ -e "$path" ]` and, for devices, `[ -c "$path" ]`.
  If the assertion fails, abort. Never let a failed expansion fall back to a
  parent directory such as `/dev/`.
- **Never** modify `/tmp` away from `1777`, and never chmod `/usr` or
  `/usr/bin`. Fedora policy keeps `/usr/bin` and `/usr/lib` at `0555`.
- If a test needs a temporary device node or permission change, prefer a
  dedicated udev rule or an already-permitted group (`gpdcc`, `input`,
  `video`). If a temporary `chmod` is unavoidable, use an explicit device
  path, verify it with `stat`, and restore the original mode immediately.
- Before running any command outside the repository build tree that changes
  permissions, ownership, mounts, services, kernel modules, or boot files,
  stop and ask the user for confirmation.
- A shell command that fails its path/type assertion must be treated as
  destructive and must not be retried with a broader path.

## Scope boundaries

Supported:

- PS4 DualShock 4 emulation over **Bluetooth** with gyro, touchpad and rumble
  passthrough (native hid-playstation-compatible UHID device).
- Xbox 360 uinput mode (no gyro).
- Native Switch Pro HID emulation over Bluetooth (VID 057E/PID 2009, Bus 0005;
  gyro and rumble passthrough; no touchpad, HD rumble or NFC). SDL/Eden
  recognises it as `Nintendo Switch Pro Controller` and reads its IMU through
  the SDL sensor API.
- TDP via ALIB/acpi_call.
- gpdfan fan curves (Auto / Manual / Full).
- WinControls v1 (mouse mode, triggers, L4/R4 gamepad mapping, vibration
  strength slider with preview, deadzones).
- CPU/GPU/fan/battery monitoring.
- Screen brightness.
- PipeWire volume via `wpctl` from the UI.
- 3D gyro cuboid preview.

Explicitly out of scope:

- Other vendors or GPD models (G1619-05, Win 4, Win Mini, Win 5, etc.).
- SteamOS overlay, QAM chords, Decky integration, Steam TDP API.
- Keyboard backlight brightness (firmware `Fn+Space` only; no software interface
  on this machine).
- In-app updates (RPM/dnf owns updates).
- CPU governor/EPP/PPD/GPU clock control.
- Per-game profiles (future work, not 1.0.0).

## Clean-room / license rules

- Do not copy source code from Handheld Daemon (LGPL), OpenWinControls /
  libOpenWinControls (GPL), or pyWinControls (GPL).
- HHD is only a behavioral/protocol reference. GPD-LinuxControls (MIT) is a
  protocol reference. Keep the reference list in `NOTICE`.
- Hardware protocol constants and HID report layouts are functional interface
  data; implement them independently.
- Never change the root license away from MIT without explicit user approval.

## Runtime layout

| Path | Purpose |
|---|---|
| `/usr/bin/gpd-daemon` | AOT daemon binary |
| `/usr/bin/gpd-control-center` | launcher/symlink to the AOT UI |
| `/usr/lib/gpd-control-center/desktop/` | UI binary + Skia/HarfBuzz libs |
| `/usr/lib/systemd/system/gpd-daemon.service` | root service |
| `/usr/lib/udev/rules.d/99-gpd-control-center.rules` | IIO/uaccess rules |
| `/usr/lib/modules-load.d/gpd-control-center.conf` | uhid/acpi_call/iio-trig-hrtimer/gpd_fan |
| `/etc/gpd-control-center/config.json` | hardware config |
| `/var/lib/gpd-control-center/` | wincontrols backup, lock |
| `/run/gpd-control-center/daemon.sock` | IPC |
| `/run/gpd-control-center/controller-emulated` | hide physical pad from SDL |
| `~/.config/gpd-control-center/ui.json` | UI-local preferences (language, closeToTray, window geometry) |
| `~/.config/autostart/gpd-control-center.desktop` | optional user autostart entry (`--minimized`) |

## Key code map

- `src/Shared/Protocol.cs` — all DTOs, JSON context, method names, version,
  footer string.
- `src/GPDControl.Daemon/Program.cs` — CLI, service composition, shutdown.
- `src/GPDControl.Daemon/IpcServer.cs` — socket, JSON-RPC, push metrics/state/gyro.
- `src/GPDControl.Daemon/ControllerService.cs` — supervisor/restart loop.
- `src/GPDControl.Daemon/Controllers/ControllerPipeline.cs` — evdev → PS4/
  Xbox/Switch Pro, IMU/orientation, touchpad/backbuttons, rumble.
- `src/GPDControl.Daemon/Controllers/IioImu.cs` — bmi260 buffer/trigger.
- `src/GPDControl.Daemon/Controllers/Ds4.cs` — Bluetooth DualShock 4 descriptor,
  input report builder and feature reports.
- `src/GPDControl.Daemon/Controllers/SwitchPro.cs` — native Switch Pro HID
  descriptor, 0x30 input reports, 0x21 subcommand replies, SPI calibration and
  rumble decode.
- `src/GPDControl.Daemon/Controllers/UhidDevice.cs` — UHID create/input/feature replies.
- `src/GPDControl.Daemon/Controllers/UinputGamepad.cs` — Xbox 360 uinput.
- `src/GPDControl.Daemon/Controllers/PhysicalPadHider.cs` — hide the built-in
  Xbox 360 pad from SDL while a virtual pad is active.
- `src/GPDControl.Daemon/TdpService.cs` — ALIB writes/AC/resume reapply.
- `src/GPDControl.Daemon/FanService.cs` — gpdfan curves/safety.
- `src/GPDControl.Daemon/WinControlsService.cs` — EC config read/write/backup.
- `src/GPDControl.Daemon/VibrationPreviewService.cs` — short physical rumble
  preview for the vibration strength slider.
- `src/GPDControl.Daemon/MonitoringService.cs` — hwmon/RAPL/amdgpu/battery.
- `src/GPDControl.Desktop/Controls/GyroCuboid.cs` — software 3D preview.
- `src/GPDControl.Desktop/Controls/XboxPadDiagram.cs` — Xbox 360 mapping
  diagram with live input highlights and gyro-driven tilt.
- `src/GPDControl.Desktop/ViewModels/ControllerViewModel.cs` — gyro subscription.
- `src/GPDControl.Desktop/Services/DaemonClient.cs` — IPC client/reconnect.
- `src/GPDControl.Desktop/Services/AppShell.cs` — UI child process lifetime and
  close/exit handling.
- `src/GPDControl.Desktop/Services/TrayHost.cs` — lightweight non-Avalonia tray
  host, single-instance socket and UI child process supervisor.
- `src/GPDControl.Desktop/Services/TrayDbusService.cs` — hand-written
  StatusNotifierItem + com.canonical.dbusmenu DBus service using
  Tmds.DBus.Protocol (no Avalonia/GPU initialization).
- `src/GPDControl.Desktop/Services/AutostartService.cs` — per-user XDG autostart
  desktop file management.
- `src/GPDControl.Desktop/Services/UiPreferences.cs` — `ui.json` language and
  close-to-tray preferences.
- `packaging/` — spec, unit, udev, modules-load, desktop/icon, default config.
- `scripts/build.sh`, `scripts/build-rpm.sh`, `scripts/install-rpm.sh`.

## Build and package

Use a workspace temp dir; do not rely on `/tmp` being writable in this environment.

```bash
mkdir -p .build
TMPDIR="$PWD/.build/tmp" DOTNET_CLI_HOME="$PWD/.build/dotnet-home" \
  dotnet build GPDControl.slnx -c Release
```

Publish/package:

```bash
TMPDIR="$PWD/.build/tmp" DOTNET_CLI_HOME="$PWD/.build/dotnet-home" \
  ./scripts/build-rpm.sh
```

The spec is a binary-packaging spec: `build-rpm.sh` publishes both AOT outputs
first, then `rpmbuild` packages them. Output:

```text
dist/x86_64/gpd-control-center-1.0.0-1.fc45.x86_64.rpm
dist/noarch/gpd-control-center-kmods-1.0.0-1.fc45.noarch.rpm
```

`scripts/build-rpm.sh` requires the vetted GPL DKMS sources at
`$GPDCC_KMOD_SRC/acpi_call-1.2.2` and `$GPDCC_KMOD_SRC/iio-trig-hrtimer-1.0`
(default `/usr/src`). They are intentionally not part of the MIT Git tree. A
release only needs the two built RPMs.

Install (unsigned local RPM):

```bash
sudo ./scripts/install-rpm.sh
# or
sudo rpm -Uvh --replacepkgs --nosignature dist/x86_64/gpd-control-center-1.0.0-*.rpm
```

The install script stops/removes old HHD services if present, backs up `/etc/hhd`,
installs the RPM, creates `gpdcc` and adds `SUDO_USER` to it, then enables/starts
`gpd-daemon`.

## Kernel module dependencies

The daemon requires these modules:

| Module | Provenance | Install source |
|---|---|---|
| `acpi_call` | nix-community/acpi_call 1.2.2, GPL-3.0 | `gpd-control-center-kmods` (DKMS) |
| `iio-trig-hrtimer` | Linux `drivers/iio/trigger/iio-trig-hrtimer.c`, GPL-2.0 | `gpd-control-center-kmods` (DKMS) |
| `gpd_fan` | Linux `drivers/hwmon/gpd-fan.c`, GPL-2.0 | `kernel-modules-core` |
| `uhid` | Linux | kernel / modules-load |

Rules:

- `gpd-control-center` (MIT) **Requires** `gpd-control-center-kmods` and
  `kernel-modules-core`. A clean install cannot silently omit TDP/IMU/fan.
- The kmods RPM is GPL, separate from the MIT userspace repo. GPL sources are
  not committed to the application repository. `scripts/build-rpm.sh` copies
  them from `GPDCC_KMOD_SRC` (default `/usr/src`) into the RPM build tree.
- The kmods `%post` runs `dkms add/build/install` for the running kernel,
  enables `dkms.service`, runs `depmod` and `modprobe`. The service rebuilds on
  future kernel updates.
- Secure Boot requires the DKMS MOK to be enrolled:
  `sudo mokutil --import /var/lib/dkms/mok.pub`, then reboot.
- `scripts/install-rpm.sh` installs both RPMs, runs `dkms autoinstall`, and ends
  with `gpd-daemon --diagnose` so missing modules are visible immediately.
- Do not re-add modules-load entries for modules that are not packaged; keep
  `packaging/gpd-control-center.conf` aligned with what the RPM guarantees.

## Service / diagnostics

```bash
sudo gpd-daemon --diagnose
sudo systemctl status gpd-daemon
sudo journalctl -u gpd-daemon -f
sudo systemctl restart gpd-daemon
```

`--reset-hardware` sets fan auto. A graceful controller stop restores the fan and
cleans the IIO trigger. If a process is SIGKILLed, the next start cleans the stale
`gpdcc` trigger.

## Hardware facts (this machine)

- DMI: `G1619-04`, BIOS 0.42, Fedora 45, kernel 7.3.x.
- Physical gamepad: `045e:028e` “Microsoft X-Box 360 pad” (`event14`).
- WinControls vendor HID: `2f24:0135`, firmware `X314K123`.
- GPD vendor interfaces, both named `Mouse for Windows`: `event4` is the mouse
  interface (`1-4:1.0`); `event5` is the keyboard interface (`1-4:1.1`).
  **Never grab event4.** Grabbing the mouse interface breaks pointer use.
  `event5` may be grabbed only by the controller pipeline while a virtual pad
  is active and WinControls custom keyboard mappings are disabled, to suppress
  internal rear-button triggers. The physical Xbox gamepad is normally grabbed.
- Touchpad: `0911:5288` (`event5`/`event6` depending on enumeration).
- IMU: IIO `bmi260` at `/sys/bus/iio/devices/iio:device0`; requires `gpdcc`
  hrtimer trigger at 400 Hz by default.
- Fan: `gpdfan` hwmon (`pwm1`, `pwm1_enable`, `fan1_input`).
- TDP: `/proc/acpi/call`, `\_SB.ALIB` buffer 0x0C.
- Backlight: `/sys/class/backlight/amdgpu_bl1`.
- TDP ranges: default 15 W, quiet 8 W, balanced 15 W, performance 25 W,
  enforced max 28 W, advanced max 32 W.
- WinControls v1 bytes 68–71 are Win 4 shoulder LED fields; firmware X314K123
  does not expose keyboard RGB. Keep RGB hidden on this device.

## Critical implementation gotchas

1. **UHID must be opened `O_NONBLOCK`.** Otherwise the controller thread blocks
   in `read(/dev/uhid)` and never reads IMU.
2. Drain all non-blocking fds every poll cycle. Do not depend on `revents`
   surviving the `poll(PollFd[])` P/Invoke marshalling.
3. IIO trigger lifecycle: detach/disable buffer before deleting/recreating the
   `gpdcc` trigger. Reusing a stale trigger directory yields a buffer with no data.
4. TDP: **do not use `/sys/power/wakeup_count`** for resume detection; this GPD
   firmware produces noisy increments. Use a wall-clock gap (>8 s) plus debounced
   AC changes.
5. Controller pipeline restart: compare the current `ControllerConfig` reference
   and exit the pipeline; the supervisor will re-open devices.
6. Fan safety: on service stop/crash, `ExecStopPost=gpd-daemon --reset-hardware`
   restores `pwm1_enable=2`. Manual curves are not allowed to run after exit.
7. WinControls writes EC config and restarts the controller. Always keep the raw
   backup in `/var/lib/gpd-control-center/wincontrols-backup.bin` before writing.
   L4/R4 use the EC macro slots (`extra_l1`/`extra_r1` = first slot; the fourth
   slot's delay is the macro start time). The EC macro engine emits repeated
   down/up pulses while a rear button is held, including for vendor gamepad
   actions, so do not write 0xFF gamepad codes for a held button. The EC also
   treats F13-F24 as its own Fn hotkey layer: F14 opens Settings, F20/F21 toggle
   microphone/touchpad, so do not use those as held gamepad triggers. Write
   RightCtrl/RightShift into slot 1 for gamepad targets, clear slots 2–4, and
   let `ControllerPipeline` latch the trigger for 120 ms and synthesize
   `L4Target`/`R4Target`. `Independent` keeps F20/F21 for external tools;
   `SystemKeys` writes SysRq/Pause; `Unchanged` leaves that side untouched.
   `ControllerPipeline.ShouldGrabBackButtons` grabs `event5` (never `event4`)
   when there are gamepad targets and MouseMode/Triggers are Unchanged; the
   disabled controller mode holds a suppression grab. The EC config persists
   across operating systems, so `WinControlsService.ReconcileBackButtons` runs
   at daemon startup, compares the rear-button slots with the saved config and
   rewrites the expected triggers if Windows WinControls or another tool left a
   different mapping. The diagnose path must not call the reconcile writer.
8. WinControls vibration strength is a 0-100% slider stored as
   `VibrationStrength` (config schema 3; legacy `Off`/`Medium`/`High` migrates
   to 0/50/100). Hardware byte 66 is kept at maximum gain (2) and the daemon
   scales physical `FF_RUMBLE` strong/weak amplitudes in software
   (`ControllerPipeline.HandleRumble`). Moving the slider schedules a debounced
   `previewVibration` RPC that opens the physical gamepad separately and plays a
   short scaled rumble; `WinControlsService.ReconcileVibrationGain` restores
   byte 66 at daemon startup if an older config left a lower preset. Do not
   write the hardware preset per slider movement (it commits the EC and
   restarts the controller). The physical gamepad evdev handle must be opened
   `O_RDWR` for `EV_FF` playback; in `struct ff_effect` (48 bytes) the rumble
   union is at offsets 16/18, and the `EV_FF` event code is the assigned effect
   id (not `FF_RUMBLE`).
9. Screen brightness: use the `brightness` value for UI percentage, not
   `actual_brightness` (the driver applies a non-linear curve).
10. `/tmp` must be `1777`. Do not chmod `/usr`; `/usr/bin` and `/usr/lib` are
   `0555` by Fedora policy. The earlier app-launch failure was caused by `/tmp`
   being `770 root:root`.
11. UI socket access requires `gpdcc` group membership. After `usermod`, the
    current GNOME session is not updated; log out/in or reboot. For development,
    launch with `sg gpdcc -c /usr/bin/gpd-control-center`.
12. `/dev` must stay `0755 root:root`. Never chmod `/dev`, even for a single
    hidraw test. Changing it to `0666` removes the execute bit and breaks every
    path lookup under `/dev`; the daemon, shell spawns and login can all fail.
    Use the packaged udev rules or `sg gpdcc` for device access instead.
13. If gyro/accel are exactly zero after repeated controller pipeline restarts,
    check `dmesg` for `bmi270_trigger_handler` / `__i2c_transfer` warnings. The
    BMI270 IRQ path can wedge after aggressive trigger teardown. Stop the
    daemon, `modprobe -r bmi270_i2c bmi270_core`, `modprobe bmi270_i2c`, then
    restart; a reboot also clears it. Do not keep cycling triggers while it is
    wedged.
14. Physical gamepad re-enumeration: the internal Xbox pad can drop off USB
    (observed on the G1619-04 with xpad), which leaves the daemon holding a
    deleted `/dev/input/event*` fd. `EvdevDevice.ReadEvents` must mark any read
    error other than `EAGAIN`/`EINTR` as `Disconnected`; `ControllerPipeline`
    exits on that condition so `ControllerService` re-runs `FindGamepad()` and
    rebinds the new event node. Never ignore read errors or keep polling a
    stale evdev fd (it spins at 100% CPU and kills all button/stick input while
    the separate IMU fd keeps gyro working).
15. Daemon work that exists only for the UI must be subscriber-gated.
    `IpcServer` push loops wait on subscriber semaphores instead of polling
    when hidden; `StateHub` subscriber counts gate monitoring sysfs sampling,
    FanService auto-mode telemetry, `PublishPadInput` and gyro orientation
    integration. Manual/Full fan curves must keep ticking while hidden for
    thermal safety. Do not reintroduce always-on 30 Hz IPC push loops.

## Gyro preview

- Gyro axes are configurable in Controller → 体感轴映射: each output axis selects
  source X/Y/Z and can be inverted. This affects both the PS4 gyro report
  and the 3D preview.
- This unit defaults to **Y inverted** because its intuitive yaw direction is
  opposite to the raw axis. The UI can override it.
- Daemon integrates the **mapped** gyro rates as a quaternion and applies an
  accelerometer up-vector correction that leaves yaw untouched. A persistent
  180° disagreement re-seeds the tilt instead of freezing the cuboid upside
  down. Because all three mapped axes drive the integration, changing
  source/invert visibly changes the preview.
- It publishes `GyroPreview` (quaternion + Euler + rates + accel) at ~60 Hz only
  while a client subscribes. Euler extraction follows the System.Numerics
  Y-up `CreateFromYawPitchRoll(yaw, pitch, roll)` convention.
- UI Controller and WinControls pages subscribe on activation and unsubscribe
  on deactivation. `DaemonClient` remembers the desired subscription and
  restores it after a reconnect; requests are serialized so page-switch races
  cannot leave the preview frozen. Deactivation must request gyro off before
  any other awaited unsubscribe so a page switch cannot reorder off/on.
- `GyroCuboid` draws a software-projected rectangular cuboid and X/Y/Z axes:
  X red, Y green, Z blue.
- `XboxPadDiagram` applies the same `GyroPreview` quaternion as an orthographic
  2D affine projection (flat card), so the Xbox 360 diagram tilts with the
  handheld while keeping live button/rear-button highlights. `PadInputState`
  also carries normalized `LeftStickX/Y` and `RightStickX/Y` (X right, Y down)
  at 30 Hz; the diagram moves each stick cap inside its base well.
- The gravity correction must right-multiply the **inverse** body-frame rotation
  (`q * axisAngle(error, -angle)`). Using the positive angle pushes the
  predicted up away from the accelerometer and causes 180° flips/re-seeds.
- If an axis is visually inverted, adjust the mapping in
  `ControllerPipeline.ProcessImu` / `UpdateOrientation`, not the UI projection.

## Controller output modes

- While any virtual controller is active (PS4/Xbox/Switch Pro), the daemon
  writes `/run/gpd-control-center/controller-emulated`. The packaged
  `99-gpd-control-center.rules` then clears `ID_INPUT_JOYSTICK` on the built-in
  USB `045e:028e` pad only, so SDL enumerates the virtual pad alone. The rule
  matches `SUBSYSTEMS=="usb"` and therefore does not touch the emulated Xbox
  uinput pad (same VID/PID) or the PS4/Switch Pro UHID nodes. Disabled mode,
  stopping the daemon, and `--restore-pad` remove the flag. The physical node
  and its permissions are untouched; the daemon keeps reading it.
  This is the same udev class trick HHD uses in `hide.py`, but this project
  only clears `ID_INPUT_JOYSTICK`, sets `ID_CLASS=gpdcc-hidden` to block SDL's
  capability-guess fallback, and never chmods the node.
- SDL only re-enumerates on udev `add`/`remove`, not `change`. The flag is
  applied with a `change` event, so restart Eden after switching modes.
- `ControllerMode.Ps4` = **Bluetooth DualShock 4** (VID 054C, PID 05C4,
  Bus 0005). Default. The kernel hid-playstation driver creates
  `Wireless Controller`, `... Motion Sensors` and `... Touchpad`; SDL2 and SDL3
  expose gyro/accel through the controller sensor API.
- `ControllerMode.Xbox` = **Xbox 360 uinput** (VID 045E, PID 028E, Bus 0003).
  No gyro; the UI hides all gyro controls and the 3D preview.
- `ControllerMode.SwitchPro` = **native Nintendo Switch Pro HID** (VID 057E,
  PID 2009, Bus 0005, name `Pro Controller`). SDL's HIDAPI switch driver opens
  the hidraw node and renames it to `Nintendo Switch Pro Controller`; gyro and
  accel are exposed through the SDL sensor API. No touchpad, HD rumble or NFC.
  The kernel's `hid-nintendo` driver also binds and creates `Pro Controller`
  and `Pro Controller (IMU)` input nodes. Keep it bound: unbinding it removes
  the hidraw node that SDL's HIDAPI switch driver needs, and SDL/Eden then lose
  the controller entirely. SDL dedupes the kernel nodes and exposes only the
  HIDAPI gamepad.
- The Switch Pro HID descriptor must keep the top-level Generic Desktop/Game Pad
  usage (1/5). SDL's HIDAPI "controllers only" filter drops a descriptor whose
  top-level usage is vendor-defined.
- Switch Pro input report 0x30 carries three 12-byte IMU samples. SDL shuffles
  the Switch axes to match PlayStation (`outX=-rawY`, `outY=rawZ`,
  `outZ=-rawX`; gyro likewise), so the report builder must invert that mapping:
  `rawX=-az`, `rawY=-ax`, `rawZ=ay`; `rawGyroX=-gz`, `rawGyroY=-gx`,
  `rawGyroZ=gy`. The 0x30 sample rate is 100 Hz in this implementation.
- Legacy enum values `DualSense`, `DualSenseCompat`, `XboxElite` are retained
  only for config migration. `ConfigStore.Validate` maps the first two to `Ps4`
  and `XboxElite` to `Xbox`. Do not expose them in the UI.
- The PS4 UHID descriptor is intentionally minimal (vendor-defined fields inside
  a top-level Generic Desktop/Game Pad collection). The top-level Game Pad usage
  is required for SDL's HIDAPI driver to identify the device.
- DS4 Bluetooth input report byte 1 **must** be `0x80` ("HID data present").
  SDL's HIDAPI driver discards every packet when that bit is clear, which makes
  the controller visible but its sensors/buttons appear dead.
- DS4 feature reports: `0x05` Bluetooth calibration, `0x02` USB calibration,
  `0x12` pairing info, `0xA3` firmware info. Raw gyro is 16 LSB/deg/s and the
  calibration ratio converts it to the kernel's 1024 LSB/deg/s normalized
  units; raw accel is 8192 LSB/g.
- After changing output mode, restart/refresh Eden; SDL controller enumeration
  is not always live in the emulator input dialog. The physical-pad hide is
  applied with a udev `change` event, and SDL ignores `change`, so this restart
  is mandatory after a mode switch.
- If Eden starts while the daemon is emulating, it should see only the virtual
  pad. If it still lists the physical pad, the daemon was started after Eden;
  restart Eden.

## UI notes

- Chinese UI; compressed bindings; Fluent theme with dark resources in `App.axaml`.
- Main window footer must remain exactly `A Product Made By Deepseek+OpenCode`.
- Pages: 概览 / TDP 与风扇 / 控制器 / WinControls / 设置.
- System tray is split into two processes so hiding really releases memory and
  VRAM. The default process (`gpd-control-center`) is a tiny tray host that
  does NOT initialize Avalonia; it owns the StatusNotifierItem/DBusMenu service
  via `Tmds.DBus.Protocol` on `org.freedesktop.StatusNotifierItem-<pid>-0`
  (GNOME AppIndicator double-click calls `Activate` once, so `Activate` toggles
  the window; single click opens the menu when a menu exists). The UI runs as
  a child `gpd-control-center --ui --control-stdin`; the host controls it via
  stdin (`show`/`hide`/`quit`). Hiding/close-to-tray terminates the UI child
  completely (Avalonia, Skia and GPU contexts die with it), so window memory
  and VRAM drop to the tray host baseline (no `/dev/dri` fds/mappings). A
  second launcher connects to the host's `$XDG_RUNTIME_DIR` Unix socket and
  sends `show` instead of starting a duplicate tray.
- Close-to-tray is configurable in Settings and persisted as `closeToTray` in
  `ui.json` (default true). The UI child exits with code 0 when closing should
  keep the tray host alive, and code 42 when close-to-tray is disabled so the
  host exits too. Window geometry is saved in `ui.json` by the UI child.
  Do not reintroduce an in-process Avalonia tray/window-hide path: it retained
  ~150 MB RSS and ~84 MB VRAM after hiding.
- Autostart writes `~/.config/autostart/gpd-control-center.desktop` with
  `Exec=/usr/bin/gpd-control-center --minimized`; `--minimized` starts with only
  the tray icon and creates the window on demand.
- Do not add an in-app updater or Steam overlay without explicit user request.
- Volume uses `wpctl` from the UI (user session), not the root daemon.
- Brightness goes through daemon IPC.

## Versioning

- `Version`, `AssemblyVersion`, `FileVersion`, `InformationalVersion` = `1.0.0`.
- RPM `Version: 1.0.0`, `Release: 1%{?dist}`.
- UI footer/About and daemon `hello` report `1.0.0`.
- Do not bump until the user explicitly authorizes `1.0.1`.

## Verification checklist

```bash
sudo gpd-daemon --diagnose
systemctl is-active gpd-daemon
stat -c '%a %n' /tmp /dev /usr/bin   # 1777, 755, 555
ls -l /run/gpd-control-center/daemon.sock
```

Manual checks:

- [ ] Closing the window with close-to-tray enabled removes the UI child
      process (window memory and VRAM fully released; tray host has no /dev/dri
      fds) while the tray icon stays alive; double-clicking the tray icon
      spawns/hides the UI child; the tray menu can show/hide and quit;
      disabling close-to-tray makes Close exit both processes.
- [ ] Enabling autostart creates
      `~/.config/autostart/gpd-control-center.desktop`; disabling removes it;
      `--minimized` launches with no window and shows the window on tray
      double-click.
- [ ] PS4 mode creates `Wireless Controller`, `... Motion Sensors` and
      `... Touchpad`; SDL2/SDL3 report `PS4 Controller` with gyro/accel sensors.
- [ ] Motion Sensors event produces data; 3D cuboid is stable at rest and rotates.
- [ ] WinControls Xbox 360 diagram follows controller motion and live left/right
      stick positions, and still highlights live pad buttons and mapped L4/R4
      controls.
- [ ] Switch Pro mode appears as `Nintendo Switch Pro Controller` on Bus 0005;
      SDL3 reports `gyro=1 accel=1` with accel ≈ 9.8 m/s² at rest.
- [ ] Eden shows exactly one emulated pad while PS4/Xbox/Switch Pro is active;
      the built-in `045e:028e` pad is hidden from SDL.
- [ ] Switching to Disabled or stopping the daemon restores the physical pad
      (`ID_INPUT_JOYSTICK=1`) and `sdl3_list` shows it again.
- [ ] L4/R4 set to Independent still generate F20/F21 on the vendor interface.
- [ ] L4/R4 mapped to A/B produce the virtual A/B buttons and highlight the
      matching button in the WinControls Xbox 360 diagram.
- [ ] Holding L4/R4 mapped to L3/R3 does not toggle the microphone, touchpad or
      GNOME Settings; event5 is logged as grabbed and the triggers stay off the
      desktop.
- [ ] Touchpad remains usable in Desktop mode.
- [ ] TDP 15/28 W applies; no repeated reapply in journal.
- [ ] Fan Auto → Manual → Full → Auto; stop daemon restores auto.
- [ ] WinControls vibration slider previews on change and test button; apply
      persists 0-100% and game rumble scales accordingly.
- [ ] WinControls apply/restore survives controller re-enumeration.
- [ ] Brightness and volume sliders work from Settings.
- [ ] Xbox mode creates a virtual pad and can revert to PS4.
- [ ] `/tmp` remains 1777, `/dev` 755, `/usr/bin` 555; normal GNOME apps launch.
