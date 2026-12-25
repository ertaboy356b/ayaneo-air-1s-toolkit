# Scope and Non-Goals

This project targets the AYANEO Air 1S / AIR 1S Limited on Linux using documented kernel sysfs interfaces. The following are intentionally unsupported or not claimed:

## Hardware and access

- Devices other than AYANEO Air 1S / AIR 1S Limited (DMI vendor `AYANEO`, product `AIR 1S` or `AIR 1S Limited`).
- Raw EC access, WMI/ACPI methods, debugfs, `/dev/mem`, custom kernel patches or modules, `setuid` helpers, or world-writable sysfs attributes.
- `rpm-ostree` layering or modifying distribution-owned Steam udev rules under `/usr/lib/udev/rules.d/`.
- Automatic `sudo` or automatic modification of `/etc` by the installer. The installer only prints manual commands for missing udev rules and tmpfiles configuration.
- Automatic sudo/user setup for LED `suspend_mode` beyond the optional rule template; `suspend_mode` AC reset/suspend behavior is device-dependent and not guaranteed.

## Charge behaviour and battery effects

- True hardware bypass, charging-cutoff proof, battery-health preservation, wall-input power measurement, or zero-battery-drain claims. The toolkit controls the `charge_behaviour` kernel token only.
- Lower-SoC (for example 60–70%) validation claims; this validation is not included or proven.
- Any guarantee that `inhibit-charge` stops battery charging or that `auto` resumes it in every firmware/kernel state.
- Charge Limit enforcement while `ayaneo-toolkitd.service` is not running. Thresholds are persisted state; the daemon performs enforcement on its tick.
- Manual Bypass Charging while Charge Limit is enabled (Charge Limit wins by design).
- AC unplug/replug and ≤70% hysteresis crossing device validation; only the implemented fail-safe behavior is provided.
- Battery capacity/health/firmware calibration or direct BMS programming.

## LED

- Direct control of LED `trigger` or kernel LED triggers.
- RGB colors beyond the device's advertised `multi_index` / channel limits.
- Guaranteed non-root `suspend_mode` writes without the optional udev rule, or resetting `suspend_mode` on uninstall.
- Full visual/ring confirmation across every firmware/brightness level.

## Battery metrics

- Wall-input wattage, charger/adapter power negotiation telemetry, or true-bypass inference.
- Perfect charge-rate accuracy when the adapter is underpowered or kernel `status`/`power_now` values are stale; the charge rate is derived and its sign follows kernel status.
- Historical battery logging or long-term statistics.

## Desktop, tray, and Decky

- Window managers/compositors other than a standard Linux desktop with user systemd and tray host support; KDE tray appearance and tray host behavior may vary.
- Silent handling of a missing tray host without an exception; the tray fallback catches tray-creation errors and otherwise expects a tray host. Close-to-tray behavior depends on the desktop environment.
- Next-login autostart execution guarantees across all desktop setups (the installer writes the XDG autostart entry; actual login launch depends on the desktop session).
- Steam Gaming Mode/Decky Loader runtime, root flag/API behavior, XDG ownership, controller/OSK/slider rendering, or visual layout guarantees on every Steam/Decky version. The plugin uses native controls and scoped CSS that depend on Steam/Decky; hashed Steam CSS classes may change.
- Direct HTML5 Gamepad API polling or custom controller focus replacement; Steam GamepadUI owns focus for native controls. The color wheel is pointer/touch only and intentionally skipped by controller/Tab navigation.
- Guaranteed single-source state if a root process and a non-root process are misconfigured with different `HOME`/`XDG_CONFIG_HOME` locations; the Decky backend drops privileges and targets the resolved owner config, but environment overrides must be correct.
- Windows, macOS, ARM, or non-Linux platforms.

## Software support

- No warranty, compatibility guarantee with future kernels/distributions/Steam updates, or endorsement/affiliation with AYANEO, Valve, Decky Loader, or Bazzite.
- Real-device hardware smoke tests are opt-in; automated tests are hermetic and use simulated sysfs/temp directories unless explicitly run on hardware.
