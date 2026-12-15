# GPD Control Center

[English](README.md) | [简体中文](README.zh-CN.md)

A focused Linux control center for the **GPD Win Max 2 (G1619-04, Ryzen 7 7840U)**.

GPD Control Center replaces the vendor utility workflow with a native .NET 11
cluster:

- **GPDControl.Daemon** — root systemd service. Owns controller emulation,
  WinControls, TDP/ALIB, fan curves, monitoring and screen brightness.
- **GPDControl.Desktop** — Avalonia 12 desktop UI. Talks to the daemon over a
  local Unix socket and never runs as root.

## Features

- **TDP** — ALIB limits, Quiet/Balanced/Performance/Custom presets, Boost,
  temperature target, 4–28 W (advanced up to 32 W).
- **Fan** — firmware auto, full speed, or smooth manual Edge/Tctl curves.
- **Controller** — Bluetooth DualShock 4 (PS4) with gyro, touchpad and rumble
  passthrough; native Bluetooth Switch Pro with gyro and rumble; Xbox 360
  uinput (no gyro, gyro UI hidden). The built-in Xbox 360 pad is hidden from
  SDL while a virtual pad is active, so games see only one controller.
- **Gyro preview / axis mapping** — live 3D cuboid with X/Y/Z axes, driven by
  the real IMU. Each gyro axis can select its source X/Y/Z and be inverted; this
  applies to both the PS4 report and the preview.
- **WinControls** — mouse mode, trigger mapping, vibration strength slider
  (0-100%, with live vibration preview while adjusting), deadzones. L4/R4
  can be mapped to any Xbox 360 button (A/B/X/Y, LB/RB, LT/RT, L3/R3,
  Back/Start/Guide, D-pad). The daemon synthesizes the mapped button from a
  neutral EC trigger and grabs the vendor keyboard interface, so trigger keys
  never reach the desktop and the mapped button stays held instead of pulsing
  or toggling firmware hotkeys. The UI shows a live Xbox 360 diagram that
  follows the controller's gyro orientation and live left/right stick
  positions, and highlights the mapped button when a rear button is pressed.
  The original EC configuration is backed up before the first write.
- **Monitoring** — CPU/GPU temperature, usage, clocks, package power, fan RPM,
  battery, VRAM.
- **Screen brightness** — direct `amdgpu_bl1` control.
- **Volume** — PipeWire/WirePlumber via `wpctl` from the desktop UI.
- **System tray & autostart** — closing the window can minimize to the system
  tray (configurable in Settings). A tiny tray-host process owns the
  StatusNotifierItem/menu and the Avalonia window runs as a child process;
  hiding to the tray terminates that child, so window memory and VRAM are
  released completely (the next show starts a fresh UI process). Double-click
  the tray icon to show or hide the window and right-click for the menu/quit.
  Optional login autostart writes a user entry under `~/.config/autostart` and
  starts hidden in the tray.

SteamOS overlays, Decky TDP integration, gamepad QAM chords, other handheld
vendors and keyboard backlight control are intentionally out of scope.

## Screenshots

![Overview](docs/screenshots/overview.png)

| TDP & fan | Controller |
| :---: | :---: |
| ![TDP & fan](docs/screenshots/tdp-fan.png) | ![Controller](docs/screenshots/controller.png) |
| Power presets, temperature target and fan curves | PS4 / Switch Pro emulation, gyro mapping and live 3D preview |

| WinControls | Settings |
| :---: | :---: |
| ![WinControls](docs/screenshots/wincontrols.png) | ![Settings](docs/screenshots/settings.png) |
| EC-backed mouse, trigger, rear-button mapping and live Xbox 360 diagram | Language, tray & autostart, brightness, volume, diagnostics and logs |

## Install

Build artifacts and both RPMs:

```bash
./scripts/build-rpm.sh
sudo ./scripts/install-rpm.sh
```

The install consists of two packages:

- `gpd-control-center` — MIT userspace daemon/UI.
- `gpd-control-center-kmods` — GPL DKMS sources for `acpi_call` and
  `iio-trig-hrtimer`. The main package has a hard dependency on it, so a clean
  install cannot silently lose TDP or gyro.

`gpd-control-center-kmods` builds the modules for the running kernel in its
`%post` and enables `dkms.service` for future kernel updates. The GPL kernel
sources are not part of the MIT Git tree; they are shipped in the kmods RPM.

`gpd_fan` is an in-tree Fedora module provided by `kernel-modules-core`. With
Secure Boot enabled, enroll the DKMS MOK before rebooting:

```bash
sudo mokutil --import /var/lib/dkms/mok.pub
sudo reboot
```

`install-rpm.sh` stops the old Handheld Daemon service if present, installs the
RPM, creates the `gpdcc` group and enables `gpd-daemon`. Add your desktop user
to the group once:

```bash
sudo usermod -aG gpdcc "$USER"
```

Log out/in (or reboot) so the UI can open the daemon socket.

## Build

Requirements: .NET 11 SDK, clang, zlib-devel, rpm-build.

```bash
dotnet publish src/GPDControl.Daemon -c Release -r linux-x64 -p:PublishAot=true -o artifacts/daemon
dotnet publish src/GPDControl.Desktop -c Release -r linux-x64 -p:PublishAot=true -o artifacts/desktop
```

## Resource usage

The daemon is a small NativeAOT process. Measured on the reference unit
(GPD Win Max 2 G1619-04, Ryzen 7 7840U, Fedora 45) with Switch Pro emulation,
IMU sampling and the desktop UI connected:

| Metric | Value |
| --- | ---: |
| CPU, UI connected | ~2.1 % of one core |
| CPU, hidden in tray (Switch Pro + 800 Hz IMU) | ~1.7 % of one core |
| Resident memory (RSS) | 17.8 MiB |
| Proportional memory (PSS) | 15.2 MiB |
| Memory cgroup (current / peak) | 12.9 / 14.2 MiB |
| Threads | 13 |
| Open file descriptors | 13 |
| Daemon binary (AOT) | 4.9 MiB |
| Desktop UI install size (AOT + Skia/HarfBuzz) | 37 MiB |

RSS and PSS stayed constant across repeated 30 s and 60 s samples, including
while the 3D gyro preview streamed at 60 Hz. CPU time is dominated by the
controller thread (IMU sampling plus 100 Hz emulated HID reports); fan, TDP and
monitoring threads each use well below 1 % of a core. When the desktop UI is
hidden/disconnected, IPC push loops block on subscriber signals and UI-only
work (monitoring sampling, auto-fan telemetry, pad preview publishing, gyro
orientation integration) stops; only the controller pipeline keeps running.

## Notes

- Supported device: `G1619-04` only. The daemon reports an unsupported-device
  status instead of writing hardware on other machines.
- WinControls writes the GPD EC configuration and restarts the controller for
  a few seconds. A raw backup is stored in `/var/lib/gpd-control-center/`.
  The EC config persists across operating systems. On startup the daemon checks
  the rear-button slots and restores its own trigger mapping if Windows
  WinControls or another tool left a different mapping behind. Gamepad mappings
  use RightCtrl/RightShift as internal triggers and grab the vendor keyboard
  interface, so the triggers do not reach the desktop.
- Vibration strength is stored as a 0-100% value and previewed through a short
  physical rumble when the slider changes (or with the test button). The EC
  vibration gain is kept at maximum and the daemon scales the physical rumble
  amplitude in software, so both previews and in-game passthrough respond to
  fine-grained strength changes without committing the EC on every slider move.
- Fan control restores the firmware automatic mode when the daemon stops.
- `acpi_call`, `iio-trig-hrtimer` and `gpd_fan` kernel modules are required.
  They are expected to be provided by the distribution or DKMS; they are not
  bundled in the RPM.

## License

MIT. See [LICENSE](LICENSE).

A Product Made By Deepseek+OpenCode
