# Hardware Interfaces and Permissions

This document describes the kernel sysfs interfaces used by the toolkit, their expected formats and permissions, and the system constraints the project follows. The project uses only documented kernel sysfs interfaces; it never writes raw EC/ACPI/WMI, debugfs, or `/dev/mem`, and does not load kernel modules.

## Device identity

The supported device allowlist is checked from read-only DMI files under `/sys/class/dmi/id/`:

- `sys_vendor` = `AYANEO`
- `product_name` = `AIR 1S` or `AIR 1S Limited`

`product_family` and `board_name` are also read for status output. On unsupported devices, hardware mutations are refused and installers exit before modifying files. The installer's `AYANEO_TOOLKIT_DMI_ROOT` environment variable is a test-only override pointing at a temporary DMI directory; production uses `/sys/class/dmi/id`.

## Charge behaviour

- **Path:** `/sys/class/power_supply/BAT0/charge_behaviour`
- **Expected tokens:** `auto`, `inhibit-charge`; the file may include bracketed current selection such as `[auto] inhibit-charge` or `auto [inhibit-charge]`.
- **Validation:** the toolkit parses the advertised token list and current selection. It only writes `auto` or `inhibit-charge`, and only when both are advertised with a recognized current value. Writes are followed by readback verification; failure triggers rollback to the previous mode where possible. No raw EC fallback is used.
- **Default permission:** root-writable (`0644` on the target device); a normal user cannot write it until a udev rule changes ownership/mode.
- **Provided udev rule:** `contrib/70-ayaneo-toolkit.rules` installs to `/etc/udev/rules.d/` as a separate file and uses `RUN+=` to `chown root:wheel` and `chmod 0660` the attribute. The user who runs the CLI/app must be in the `wheel` group (or otherwise have write access). It does not modify the distribution's existing Steam LED rule.
- **Interface behavior:** changing `charge_behaviour` controls the kernel charge-behaviour token only. True bypass, battery-charging effect, wall-input wattage, and zero-drain behavior are not verified by this project; no bypass-proven claim is made. Validation at lower states of charge has not been performed. The AC-offline safeguard for the charging limit writes managed `auto` when the interface is available; manual charge operations require AC online and battery above the low-battery guard (`20%`), while the limit policy uses the AC and capacity hysteresis logic described below.

## Joystick-ring RGB LED

- **Path:** `/sys/class/leds/ayaneo:rgb:joystick_rings/`
- **Attributes read:** `brightness`, `max_brightness`, `multi_index`, `multi_intensity`, `multi_max_intensity`, and optionally `suspend_mode`.
- **Color:** RGB channels are mapped according to `multi_index` and clamped to `0..255` (and to `multi_max_intensity` when reading/validating). CLI accepts `RRGGBB`/`#RRGGBB` hex or `R G B` channels; the desktop and Decky UIs accept `#RRGGBB`/`RRGGBB`/`#AARRGGBB` (alpha ignored) and display a color wheel plus synced HEX input.
- **Write order:** `multi_intensity` is written before `brightness` so the selected color is visible. `trigger` is never written.
- **Off/dark behavior:** off sets `brightness` to 0 while preserving the stored color; turning on with no brightness specified from a dark LED uses `max_brightness`; explicit brightness values are clamped to `0..max_brightness`.
- **`suspend_mode`:** accepted values are `oem`, `keep`, `off` only when advertised and only when explicitly requested (for example the sleep-mode checkbox). Commands that only change color/brightness do not write `suspend_mode`.
- **Permissions:** `brightness` and `multi_intensity` are typically `0666` through the distribution's Steam LED udev rule. `suspend_mode` is root-writable (`0644`) by default; the optional `contrib/70-ayaneo-toolkit-led.rules` template uses `RUN+=` to `chown root:wheel` and `chmod 0660` it. Without the optional rule, a non-root `suspend_mode` write may return `permission-denied`; color/brightness are not corrupted, and the app shows the error concisely.
- **Scaling:** `brightness` is scaled by the kernel/LED driver; the toolkit's optional scale helper models the device channel maximum when computing effective output. The toolkit reads the live sysfs values rather than assuming fixed limits.
- **Known boundaries:** `suspend_mode` behavior across AC transitions and suspend/resume, and non-root `suspend_mode` support beyond the optional rule, are device/environment dependent and should be verified where needed. Uninstall scripts do not reset `suspend_mode`; restore `oem` manually if changed.

## Battery and power supply (read-only)

The toolkit reads the following attributes without writing them:

- `/sys/class/power_supply/BAT0/capacity` — battery percentage.
- `/sys/class/power_supply/BAT0/status` — kernel status (`Charging`, `Discharging`, `Full`, `Not charging`, etc.).
- `/sys/class/power_supply/ACAD/online` — AC adapter online flag.
- `/sys/class/power_supply/BAT0/energy_now`, `energy_full` — energy values in µWh from the battery/BMS.
- `/sys/class/power_supply/BAT0/power_now` — battery/BMS power in µW.

Battery metrics shown in the UIs and CLI:

- **Battery:** `{capacity}%` or `—` when unavailable.
- **BMS power:** `power_now` µW / 1,000,000 formatted to ~1 decimal, e.g. `11.3 W`, or `—`. This is BMS battery power, **not** wall-input power.
- **Charge rate:** signed `%/h` derived from `abs(power_now / energy_full * 100)` with the sign from kernel status: `Charging` → positive (`+`), `Discharging` → negative (`-`), `Full`/`Not charging` → `0.0%/h`, missing/unknown status or non-positive `energy_full` → `—`. Because the sign follows kernel status, it can be misleading if the adapter is underpowered. It is derived data, not wall input or true-bypass evidence.

Both the desktop app and Decky QAM poll these read-only metrics every 7 seconds. Polling updates live charge/limit/daemon-warning state without overwriting unsaved LED or Min/Max form values.

## Runtime locks and background daemon

- **Lock directory:** `/run/ayaneo-toolkit` mode `0770 root:wheel`.
- **Lock files:** `charge.lock`, `led.lock`, `daemon.lock` mode `0660 root:wheel`.
- **Template:** `contrib/70-ayaneo-toolkit-tmpfiles.conf` installs to `/etc/tmpfiles.d/70-ayaneo-toolkit.conf`; `systemd-tmpfiles --create` creates the directory/files and they are recreated at boot. This is a separate manual `sudo` step. If the directory is missing, lock operations fail immediately with a clear missing-directory error; there is no world-writable `/tmp` fallback.
- **Serialization:** charge mutations lock `charge.lock`; LED mutations lock `led.lock`; the daemon holds `daemon.lock` for its lifetime for single-instance protection. Lock timeouts/contention surface as structured errors.
- **User service:** `contrib/ayaneo-toolkitd.service` runs `%h/.local/bin/ayaneo-toolkit daemon --interval 15` under `~/.config/systemd/user/`. The installer enables/starts it when the user bus is available. It starts with the logged-in user session by default; linger is not enabled automatically.
- **Daemon probe:** `DaemonProbe` opens `/run/ayaneo-toolkit/daemon.lock` read-only with non-blocking exclusive sharing. A held lock means running; a free or missing lock file means not-running; missing directory/permission error/symlink/directory path reports unknown. The probe never creates or modifies files. `status` exposes `daemon: {running, status, error}`; the UIs show `Limit inactive: background service not running` only when Charge Limit is enabled and the daemon is not `running`.

## Persisted state

State follows XDG (`$XDG_CONFIG_HOME`, default `~/.config`) under `ayaneo-toolkit/`:

- `state.json` — manual charge desired mode.
- `led-state.json` — LED brightness, color, and optional suspend mode.
- `limit-state.json` — charging-limit enabled flag and upper/lower thresholds (defaults 80/70).

Files are written atomically via temporary file + rename. Separate state files allow limit policy, manual charge state, and LED state to coexist without overwriting each other. The daemon's managed charge writes preserve manual `state.json`. A root Decky backend or root process defaults to a different XDG config root; the Decky backend explicitly targets the resolved owner's home/config and drops CLI subprocess privileges to that owner.

## System constraints

- No raw EC, WMI/ACPI, debugfs, `/dev/mem`, custom kernel patches/modules, `setuid` helpers, world-writable sysfs, or `rpm-ostree` layering.
- No edits to distribution-owned udev rules; custom rules and tmpfiles configuration live in separate `/etc` files installed manually with `sudo`.
- No hardware write is performed merely by opening the app/plugin, loading status, refreshing, or polling; writes occur only on explicit user/CLI actions or daemon policy enforcement.
