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

## Scope boundaries

Supported:

- PS4 DualShock 4 emulation over **Bluetooth** with gyro, touchpad and rumble
  passthrough (native hid-playstation-compatible UHID device).
- Xbox 360 uinput mode (no gyro).
- Switch Pro uinput mode over Bluetooth (VID 057E/PID 2009, Bus 0005; no gyro,
  SDL/Eden recognises it as a Switch Pro Controller).
- TDP via ALIB/acpi_call.
- gpdfan fan curves (Auto / Manual / Full).
- WinControls v1 (mouse mode, triggers, L4/R4, vibration, deadzones).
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
| `~/.config/gpd-control-center/ui.json` | UI-local preferences (optional) |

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
- `src/GPDControl.Daemon/Controllers/UhidDevice.cs` — UHID create/input/feature replies.
- `src/GPDControl.Daemon/Controllers/UinputGamepad.cs` — Xbox 360 / Switch Pro uinput.
- `src/GPDControl.Daemon/TdpService.cs` — ALIB writes/AC/resume reapply.
- `src/GPDControl.Daemon/FanService.cs` — gpdfan curves/safety.
- `src/GPDControl.Daemon/WinControlsService.cs` — EC config read/write/backup.
- `src/GPDControl.Daemon/MonitoringService.cs` — hwmon/RAPL/amdgpu/battery.
- `src/GPDControl.Desktop/Controls/GyroCuboid.cs` — software 3D preview.
- `src/GPDControl.Desktop/ViewModels/ControllerViewModel.cs` — gyro subscription.
- `src/GPDControl.Desktop/Services/DaemonClient.cs` — IPC client/reconnect.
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
- GPD vendor backbutton interface: `event4`, name `Mouse for Windows`.
  **Do not grab event4.** It is a composite HID interface and grabbing it can
  break mouse/keyboard use. Only the physical Xbox gamepad should be grabbed.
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
8. Screen brightness: use the `brightness` value for UI percentage, not
   `actual_brightness` (the driver applies a non-linear curve).
9. `/tmp` must be `1777`. Do not chmod `/usr`; `/usr/bin` and `/usr/lib` are
   `0555` by Fedora policy. The earlier app-launch failure was caused by `/tmp`
   being `770 root:root`.
10. UI socket access requires `gpdcc` group membership. After `usermod`, the
    current GNOME session is not updated; log out/in or reboot. For development,
    launch with `sg gpdcc -c /usr/bin/gpd-control-center`.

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
- UI Controller page subscribes on activation and unsubscribes on deactivation.
  `DaemonClient` remembers the desired subscription and restores it after a
  reconnect; requests are serialized so page-switch races cannot leave the
  preview frozen.
- `GyroCuboid` draws a software-projected rectangular cuboid and X/Y/Z axes:
  X red, Y green, Z blue.
- The gravity correction must right-multiply the **inverse** body-frame rotation
  (`q * axisAngle(error, -angle)`). Using the positive angle pushes the
  predicted up away from the accelerometer and causes 180° flips/re-seeds.
- If an axis is visually inverted, adjust the mapping in
  `ControllerPipeline.ProcessImu` / `UpdateOrientation`, not the UI projection.

## Controller output modes

- `ControllerMode.Ps4` = **Bluetooth DualShock 4** (VID 054C, PID 05C4,
  Bus 0005). Default. The kernel hid-playstation driver creates
  `Wireless Controller`, `... Motion Sensors` and `... Touchpad`; SDL2 and SDL3
  expose gyro/accel through the controller sensor API.
- `ControllerMode.Xbox` = **Xbox 360 uinput** (VID 045E, PID 028E, Bus 0003).
  No gyro; the UI hides all gyro controls and the 3D preview.
- `ControllerMode.SwitchPro` = **Switch Pro uinput** (VID 057E, PID 2009,
  Bus 0005, name `Nintendo Switch Pro Controller`). SDL/Eden recognises it as a
  Switch Pro Controller. It is a generic gamepad: no gyro, no touchpad.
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
  is not always live in the emulator input dialog.

## UI notes

- Chinese UI; compressed bindings; Fluent theme with dark resources in `App.axaml`.
- Main window footer must remain exactly `A Product Made By Deepseek+OpenCode`.
- Pages: 概览 / TDP 与风扇 / 控制器 / WinControls / 设置.
- Do not add a tray icon, in-app updater, or Steam overlay without explicit user request.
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
stat -c '%a %n' /tmp           # must be 1777
ls -l /run/gpd-control-center/daemon.sock
```

Manual checks:

- [ ] PS4 mode creates `Wireless Controller`, `... Motion Sensors` and
      `... Touchpad`; SDL2/SDL3 report `PS4 Controller` with gyro/accel sensors.
- [ ] Motion Sensors event produces data; 3D cuboid is stable at rest and rotates.
- [ ] Switch Pro mode appears as `Nintendo Switch Pro Controller` and SDL sees a
      gamepad on Bus 0005.
- [ ] Back buttons L4/R4 still generate F20/F21 on the vendor interface.
- [ ] Touchpad remains usable in Desktop mode.
- [ ] TDP 15/28 W applies; no repeated reapply in journal.
- [ ] Fan Auto → Manual → Full → Auto; stop daemon restores auto.
- [ ] WinControls apply/restore survives controller re-enumeration.
- [ ] Brightness and volume sliders work from Settings.
- [ ] Xbox mode creates a virtual pad and can revert to PS4.
- [ ] `/tmp` remains 1777; normal GNOME apps launch.
