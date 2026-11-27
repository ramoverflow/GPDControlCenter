# Kernel module dependencies

`gpd-control-center` needs three modules on this Fedora image:

| Module | Source | License | Packaging |
|---|---|---|---|
| `gpd_fan` | Linux kernel (`drivers/hwmon/gpd-fan.c`) | GPL-2.0 | Provided by `kernel-modules-core` |
| `acpi_call` | https://github.com/nix-community/acpi_call (1.2.2) | GPL-3.0 | DKMS, `gpd-control-center-kmods` |
| `iio-trig-hrtimer` | Linux `drivers/iio/trigger/iio-trig-hrtimer.c` (v7.2.13) | GPL-2.0-only | DKMS, `gpd-control-center-kmods` |

The two out-of-tree modules are **GPL kernel code**, so their sources are not
part of the MIT userspace repository. `gpd-control-center-kmods` is a separate
GPL RPM. The main MIT RPM has a hard dependency on it, so a clean install cannot
silently end up without TDP or gyro.

## Building the kmods RPM

The build host needs the already-vetted DKMS source trees:

- `/usr/src/acpi_call-1.2.2`
- `/usr/src/iio-trig-hrtimer-1.0`

or set `GPDCC_KMOD_SRC` to a directory containing both. `scripts/build-rpm.sh`
copies them into the RPM build tree; it does not copy them into the Git repo.

## Secure Boot

With Secure Boot enabled, DKMS signs modules with its local MOK. The machine
must have that MOK enrolled:

```bash
sudo mokutil --import /var/lib/dkms/mok.pub
sudo reboot
```

Without enrollment the modules build but cannot load. `gpd-daemon --diagnose`
reports the missing interfaces.
