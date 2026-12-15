# GPD Control Center

[English](README.md) | 简体中文

面向 **GPD Win Max 2（G1619-04，Ryzen 7 7840U / Radeon 780M）** 的 Linux 控制中心。

GPD Control Center 使用原生 .NET 11 实现，替代厂商工具链：

- **GPDControl.Daemon** — 以 root 运行的 systemd 服务，负责手柄模拟、
  WinControls、TDP/ALIB、风扇曲线、硬件监控和屏幕亮度。
- **GPDControl.Desktop** — Avalonia 12 桌面界面，只通过本地 Unix socket
  与守护进程通信，始终以桌面用户身份运行。

## 功能

- **TDP** — ALIB 功耗限制，安静 / 均衡 / 性能 / 自定义预设，TDP Boost，
  温度目标，4–28 W（高级模式最高 32 W）。
- **风扇** — 固件自动、全速，或平滑的自定义 Edge/Tctl 曲线。
- **控制器** — 蓝牙 DualShock 4（PS4），支持体感、触摸板和震动透传；
  原生蓝牙 Switch Pro，支持体感和震动；Xbox 360 uinput（无体感，界面会
  隐藏体感选项）。模拟手柄激活时会从 SDL 中隐藏内置 Xbox 360 手柄，
  游戏只会看到一个控制器。
- **体感预览 / 轴映射** — 由真实 IMU 驱动的 3D 长方体预览和 X/Y/Z 轴；
  每个体感轴可选择来源 X/Y/Z 并单独翻转，同时作用于 PS4 报告和预览。
- **WinControls** — 鼠标模式、扳机映射、震动强度滑动条（0-100%，拖动时自动短震预览，也可点击按钮重复测试）、死区。L4/R4 可映射为任意
  Xbox 360 按键（A/B/X/Y、LB/RB、LT/RT、L3/R3、Back/Start/Guide、
  方向键）。守护进程使用中性命名的 EC 触发键并独占厂商键盘接口，触发键
  不会进入桌面，因此不会触发固件热键；目标按键按住时保持稳定。界面提供
  实时 Xbox 360 示意图，会跟随手柄的体感姿态转动以及左右摇杆的当前位置
  移动，按下背键时会高亮对应映射的按键。首次写入前会备份原始 EC 配置。
- **监控** — CPU/GPU 温度、占用率、频率、封装功耗、风扇转速、电池和显存。
- **屏幕亮度** — 直接控制 `amdgpu_bl1`。
- **音量** — 桌面界面通过 PipeWire/WirePlumber 的 `wpctl` 调节。
- **系统托盘与开机启动** — 关闭窗口时可最小化到系统托盘（可在设置中配置）。
  轻量托盘宿主进程负责 StatusNotifierItem/菜单，Avalonia 窗口运行在子进程中；
  隐藏到托盘时会结束该子进程，从而完全释放窗口占用的内存和显存（再次显示会
  启动新的界面进程）。双击托盘图标显示或隐藏窗口，右键托盘可显示菜单或退出。
  可选的开机启动会在 `~/.config/autostart` 中创建用户启动项，并在登录后
  以托盘模式静默启动。

SteamOS 叠加层、Decky TDP 集成、手柄 QAM 组合键、其他掌机品牌和键盘
背光控制不在本项目范围内。

## 界面截图

![概览](docs/screenshots/overview.png)

| TDP 与风扇 | 控制器 |
| :---: | :---: |
| ![TDP 与风扇](docs/screenshots/tdp-fan.png) | ![控制器](docs/screenshots/controller.png) |
| 功耗预设、温度目标与风扇曲线 | PS4 / Switch Pro 模拟、体感映射和 3D 实时预览 |

| WinControls | 设置 |
| :---: | :---: |
| ![WinControls](docs/screenshots/wincontrols.png) | ![设置](docs/screenshots/settings.png) |
| EC 背键映射与实时 Xbox 360 示意图 | 语言、托盘与开机启动、亮度、音量、诊断与日志 |

## 支持设备

仅支持 **GPD Win Max 2 `G1619-04`**。在其他机器上，守护进程会报告
“不支持设备”，不会写入硬件。

明确不支持：G1619-05、Win 4、Win Mini、Win 5 等其他 GPD 型号。

## 架构

- `src/GPDControl.Daemon` — 唯一的硬件访问层：evdev、hidraw、UHID、IIO、
  hwmon、`/proc/acpi/call`、背光和风扇 PWM。
- `src/GPDControl.Desktop` — Avalonia 桌面界面，不直接读写硬件，也不以
  root 运行。
- `src/Shared` — 两个项目共享的 IPC 协议定义。
- IPC 使用基于 Unix socket 的按行 JSON-RPC 2.0：
  `/run/gpd-control-center/daemon.sock`，不监听 HTTP/TCP。
- socket 权限为 `root:gpdcc`、`0660`。

## 安装

构建并安装两个 RPM：

```bash
./scripts/build-rpm.sh
sudo ./scripts/install-rpm.sh
```

安装由两个包组成：

- `gpd-control-center` — MIT 许可的用户态守护进程和界面。
- `gpd-control-center-kmods` — GPL 的 DKMS 内核模块源码，包含
  `acpi_call` 和 `iio-trig-hrtimer`。主包硬依赖该包，因此正常安装不会
  静默丢失 TDP 或体感功能。

`gpd-control-center-kmods` 会在 `%post` 中为当前内核编译模块，并启用
`dkms.service`，以便后续内核升级时自动重建。GPL 内核模块源码不在 MIT
应用仓库中，只随 kmods RPM 分发。

`gpd_fan` 是 Fedora 内核自带的模块，由 `kernel-modules-core` 提供。
启用 Secure Boot 时，需要在重启前注册 DKMS MOK：

```bash
sudo mokutil --import /var/lib/dkms/mok.pub
sudo reboot
```

`install-rpm.sh` 会在检测到旧 Handheld Daemon 服务时先停止它，然后安装
RPM、创建 `gpdcc` 用户组并启用 `gpd-daemon`。安装后需要把桌面用户加入
`gpdcc` 组：

```bash
sudo usermod -aG gpdcc "$USER"
```

之后注销并重新登录（或重启），界面才能打开守护进程 socket。

## 从源码构建

要求：.NET 11 SDK、clang、zlib-devel、rpm-build。

```bash
mkdir -p .build
TMPDIR="$PWD/.build/tmp" DOTNET_CLI_HOME="$PWD/.build/dotnet-home" \
  dotnet build GPDControl.slnx -c Release
```

单独发布两个 AOT 程序：

```bash
dotnet publish src/GPDControl.Daemon -c Release -r linux-x64 -p:PublishAot=true -o artifacts/daemon
dotnet publish src/GPDControl.Desktop -c Release -r linux-x64 -p:PublishAot=true -o artifacts/desktop
```

打包 RPM：

```bash
TMPDIR="$PWD/.build/tmp" DOTNET_CLI_HOME="$PWD/.build/dotnet-home" \
  ./scripts/build-rpm.sh
```

`build-rpm.sh` 需要本机已准备好经过审核的 GPL DKMS 源码：

```text
$GPDCC_KMOD_SRC/acpi_call-1.2.2
$GPDCC_KMOD_SRC/iio-trig-hrtimer-1.0
```

`GPDCC_KMOD_SRC` 默认是 `/usr/src`。这些源码刻意不放入 MIT Git 仓库。

输出：

```text
dist/x86_64/gpd-control-center-1.0.0-1.fc45.x86_64.rpm
dist/noarch/gpd-control-center-kmods-1.0.0-1.fc45.noarch.rpm
```

## 资源占用

守护进程是一个小型 NativeAOT 进程。以下数据在参考机器（GPD Win Max 2
G1619-04，Ryzen 7 7840U，Fedora 45）上测得，条件为 Switch Pro 模拟、
IMU 采样运行、桌面界面已连接：

| 指标 | 数值 |
| --- | ---: |
| CPU（界面连接时） | 单核约 2.1% |
| CPU（隐藏到托盘，Switch Pro + 800 Hz IMU） | 单核约 1.7% |
| 常驻内存（RSS） | 17.8 MiB |
| 比例内存（PSS） | 15.2 MiB |
| memory cgroup（当前 / 峰值） | 12.9 / 14.2 MiB |
| 线程数 | 13 |
| 打开的文件描述符 | 13 |
| 守护进程二进制（AOT） | 4.9 MiB |
| 桌面界面安装大小（AOT + Skia/HarfBuzz） | 37 MiB |

在 30 秒和 60 秒的重复采样中，RSS 与 PSS 保持不变；3D 体感预览以
60 Hz 推送时也没有增长。CPU 主要来自控制器线程（IMU 采样和 100 Hz
模拟 HID 报告），风扇、TDP 和监控线程各自远低于单核 1%。桌面界面隐藏或
断开时，IPC 推送循环会阻塞等待订阅信号，仅界面需要的监控采样、自动风扇
遥测、手柄输入预览发布和体感姿态积分都会暂停，只剩控制器管线继续运行。

## 使用

界面包含五个页面：概览 / TDP 与风扇 / 控制器 / WinControls / 设置。

### TDP 与风扇

- 预设：安静、均衡、性能、自定义。
- “TDP 上限”决定 STAPM/skin 目标；“允许 TDP Boost”开启时允许短时间
  提高到 fast/slow 限制。
- 风扇支持固件自动、全速和自定义曲线。守护进程退出或崩溃时，
  `ExecStopPost` 会把风扇恢复为固件自动模式。

### 控制器

输出模式：

- **PS4** — 蓝牙 DualShock 4（VID 054C / PID 05C4 / Bus 0005）。默认模式。
  内核 `hid-playstation` 会创建 `Wireless Controller`、体感节点和触摸板
  节点；SDL2/SDL3 可通过 sensor API 读取体感和加速度。
- **Xbox 360** — uinput（VID 045E / PID 028E / Bus 0003）。没有体感。
- **Switch Pro** — 原生蓝牙 Switch Pro HID（VID 057E / PID 2009 /
  Bus 0005），SDL 会识别为 `Nintendo Switch Pro Controller`。体感和震动
  可用；不支持触摸板、HD 震动和 NFC。
- **禁用** — 不创建虚拟手柄。

切换到任意模拟模式后，内置 `045e:028e` 手柄会从 SDL 中隐藏。SDL 只在
udev `add`/`remove` 时重新枚举，因此切换模式后需要重启 Eden。停止守护
进程或切换到“禁用”会恢复内置手柄。

### WinControls

可调整鼠标模式、扳机、L4/R4、震动强度和死区。震动强度使用 0-100% 滑动条，
拖动或点击“测试震动”会立即按当前强度短震预览；硬件增益保持最大，实际震动
幅度由守护进程按滑动条百分比缩放（游戏内震动透传同样生效）。应用配置会写入
GPD EC，并在写入前把原始配置备份到
`/var/lib/gpd-control-center/wincontrols-backup.bin`。

EC 配置会跨操作系统保留。守护进程启动时会检查背键槽位；如果 Windows
WinControls 或其他工具留下了不同的映射，会自动恢复自己的触发键。
游戏手柄映射使用 RightCtrl/RightShift 作为内部触发键，并独占厂商键盘接口，
因此触发键不会进入桌面。

## 运行路径

| 路径 | 用途 |
|---|---|
| `/usr/bin/gpd-daemon` | 守护进程 AOT 二进制 |
| `/usr/bin/gpd-control-center` | 启动器/符号链接 |
| `/usr/lib/gpd-control-center/desktop/` | 界面二进制及 Skia/HarfBuzz 库 |
| `/usr/lib/systemd/system/gpd-daemon.service` | root systemd 服务 |
| `/usr/lib/udev/rules.d/99-gpd-control-center.rules` | IIO/uaccess 规则 |
| `/usr/lib/modules-load.d/gpd-control-center.conf` | 需要加载的内核模块 |
| `/etc/gpd-control-center/config.json` | 硬件配置 |
| `/var/lib/gpd-control-center/` | WinControls 备份、锁文件 |
| `/run/gpd-control-center/daemon.sock` | IPC socket |
| `/run/gpd-control-center/controller-emulated` | 隐藏内置手柄的运行时标记 |

## 诊断

```bash
sudo gpd-daemon --diagnose
systemctl status gpd-daemon
journalctl -u gpd-daemon -f
systemctl restart gpd-daemon
```

- `--reset-hardware` 会把风扇恢复为自动模式。
- `--restore-pad` 会移除“隐藏内置手柄”的标记并刷新 udev。
- 正常停止控制器时，守护进程会恢复风扇并清理 IIO trigger。进程被
  SIGKILL 后，下次启动会清理残留的 `gpdcc` trigger。
- UI 无法连接 socket 时，确认当前桌面会话已加入 `gpdcc` 组；修改用户组
  后需要重新登录。开发时可以临时使用：
  `sg gpdcc -c /usr/bin/gpd-control-center`。

内核模块依赖：

| 模块 | 来源 | 安装包 |
|---|---|---|
| `acpi_call` | nix-community/acpi_call 1.2.2，GPL-3.0 | `gpd-control-center-kmods`（DKMS） |
| `iio-trig-hrtimer` | Linux `drivers/iio/trigger/iio-trig-hrtimer.c`，GPL-2.0 | `gpd-control-center-kmods`（DKMS） |
| `gpd_fan` | Linux `drivers/hwmon/gpd-fan.c`，GPL-2.0 | `kernel-modules-core` |
| `uhid` | Linux 内核 | 内核 / modules-load |

## 安全说明

- 本项目只面向 GPD Win Max 2 `G1619-04`，不在其他设备上写硬件。
- 风扇手动曲线不会在守护进程退出后继续运行；服务停止时会恢复自动模式。
- WinControls 写入前会保留原始 EC 配置备份。
- 本项目不会执行关机、重启、休眠或修改系统目录权限的操作。
- 内核模块和 DKMS 由 RPM/dnf 管理；应用本身不提供在线更新。

## 许可

MIT，详见 [LICENSE](LICENSE)。

内核模块 `acpi_call`（GPL-3.0）和 `iio-trig-hrtimer`（GPL-2.0）以独立的
`gpd-control-center-kmods` 包分发，不属于 MIT 用户态代码。

A Product Made By Deepseek+OpenCode
