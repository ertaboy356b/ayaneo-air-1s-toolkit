# Ayaneo Air 1S Toolkit

A Linux toolkit for the **AYANEO Air 1S** handheld: a standalone Avalonia desktop app, a JSON CLI, a background charging-limit daemon, and an optional Decky Loader Quick Access Menu plugin. It controls the kernel-exposed charging behaviour and joystick-ring RGB LED sysfs interfaces, and displays read-only battery metrics.

The project uses one shared C# Core library and CLI as the single implementation of hardware access, validation, persistence, and charging-limit policy. The desktop app calls Core directly; the Decky plugin calls the installed CLI.

> **Not affiliated with or endorsed by AYANEO, Valve, Decky Loader, or Bazzite.** Use at your own risk; see [Safety and limitations](#safety-and-limitations).

## Features

- **Charge behaviour / Bypass Charging** — reads and changes `/sys/class/power_supply/BAT0/charge_behaviour` between `auto` and `inhibit-charge` (only advertised modes are accepted). When Charge Limit is OFF, Bypass Charging is a user-controlled manual toggle. When Charge Limit is ON, manual controls are locked and the daemon owns charge behaviour.
- **Joystick-ring RGB LED** — controls `/sys/class/leds/ayaneo:rgb:joystick_rings`: on/off, brightness (0–255), RGB color via `multi_intensity`, with optional `suspend_mode` (`oem`/`keep`/`off`) when advertised. Color can be chosen with a compact color wheel or a synced `#RRGGBB` field. Writes `multi_intensity` before `brightness`; never writes `trigger`.
- **Charging limit with hysteresis daemon** — configurable upper/lower thresholds (defaults 80% / 70%; bounds 1–100%, lower < upper, gap ≥ 5 points), persisted separately in `limit-state.json`. The `ayaneo-toolkitd.service` user daemon enforces on a 15-second tick: at/above upper → managed `inhibit-charge`; at/below lower → managed `auto`; between → hold; AC offline → fail-safe `auto`; errors/malformed state fail safe without crashing. Disabling the limit unlocks manual controls and the daemon restores the persisted manual mode.
- **Daemon status warning** — read-only lock probe of `/run/ayaneo-toolkit/daemon.lock`; both UIs show `Limit inactive: background service not running` when Charge Limit is ON and the daemon is not running/unknown.
- **Battery metrics header** — read-only battery percentage, BMS battery power (`power_now` in W), and derived charge rate (`%/h`) in the desktop app and Decky QAM, refreshed every 7 seconds without overwriting unsaved form fields.
- **Desktop app (Avalonia)** — compact 300×500 window, native tray icon with Show/Quit and close-to-tray, optional `--minimized`/`--tray` autostart entry, prompt exit on OS shutdown/logout and termination signals, full-width stacked controls, color wheel + HEX sync, custom Min/Max preservation across errors/actions/polling, concise threshold-inclusive Apply confirmation, and daemon warning.
- **Decky Loader plugin** — QAM UI with native `@decky/ui` controls for controller/OSK/slider navigation; full-width stacked layout with HEX-first RGB, visual-only non-focusable color wheel, slider containment, sleep-toggle form preservation, battery metrics card, daemon warning, and live charge/limit/Bypass refresh after the daemon tick. The Python backend is CLI-only (no shell/sysfs writes) and drops privileges to the owner when running as root.
- **Installer and uninstaller** — hardened `contrib/install-app.sh` with an AYANEO Air 1S DMI guard, preflight checks, staged copy, launcher/desktop/autostart setup, automatic user daemon install/enable when `systemctl --user` is available (or a clear fallback instruction), and state-preserving reinstall. Uninstall restores charge `auto`, LED off, and LED color `0 0 0`, clears state, and removes user files.

## Hardware and OS requirements

- **Device:** AYANEO Air 1S or AIR 1S Limited. Device identity is checked via read-only DMI (`sys_vendor` = `AYANEO`, `product_name` = `AIR 1S` or `AIR 1S Limited`). Installers refuse other devices.
- **OS:** Linux x64 on an immutable desktop distribution such as Bazzite. The release binaries are self-contained for `linux-x64`.
- **Kernel interfaces:**
  - `/sys/class/power_supply/BAT0/charge_behaviour` exposing `auto` and `inhibit-charge`.
  - `/sys/class/leds/ayaneo:rgb:joystick_rings` with `brightness`, `multi_intensity`, and optionally `suspend_mode`.
  - `/sys/class/power_supply/BAT0/{capacity,status,energy_full,power_now}` and `/sys/class/power_supply/ACAD/online` for read-only metrics.
- **Permissions:** non-root charge changes need the provided udev rule (`0660 root:wheel`); the runtime lock directory needs the provided tmpfiles configuration; LED `brightness`/`multi_intensity` are normally writable through the Steam LED rule, while `suspend_mode` requires the optional LED udev rule. See [docs/INSTALL.md](docs/INSTALL.md) and [docs/HARDWARE.md](docs/HARDWARE.md).

## Installation

Full instructions are in [docs/INSTALL.md](docs/INSTALL.md). From a release zip:

```bash
unzip ayaneo-air-1s-toolkit-v0.1.0-linux-x64.zip
cd ayaneo-air-1s-toolkit-v0.1.0-linux-x64
bash contrib/install-app.sh publish/cli publish/app
```

The installer needs no sudo for user files; it installs the CLI and app under `~/.local/lib/`, launchers under `~/.local/bin/`, a desktop entry, a minimized autostart entry, and enables the user daemon when `systemctl --user` works. It prints the separate manual `sudo` commands for any missing `/etc/udev/rules.d/` and `/etc/tmpfiles.d/` prerequisites. The included `INSTALL.md` quickstart summarizes the steps.

From source, publish first:

```bash
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet publish src/AyaneoAir1SToolkit.Cli/AyaneoAir1SToolkit.Cli.csproj -c Release -r linux-x64 --self-contained true -o publish/cli
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet publish src/AyaneoAir1SToolkit.App/AyaneoAir1SToolkit.App.csproj -c Release -r linux-x64 --self-contained true -o publish/app
bash contrib/install-app.sh publish/cli publish/app
```

`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` is only needed in environments without ICU (for example, minimal containers). The Decky plugin is installed separately by copying `decky/ayaneo-decky-plugin/` (four files: `plugin.json`, `main.py`, `package.json`, `dist/index.js`) into the Decky plugins directory, or using `decky/ayaneo-decky-plugin.zip`, then reloading/restarting Decky. Keep `dist/index.js` at `dist/index.js` — do not flatten it. The plugin requires the installed CLI at `~/.local/bin/ayaneo-toolkit` (or an absolute `AYANEO_TOOLKIT_CLI` path).

## Usage overview

### Desktop app

Launch **Ayaneo Air 1S Toolkit** from the application menu or run `~/.local/bin/ayaneo-air1s-toolkit`. Normal launch opens the main window; `--minimized` / `--tray` starts hidden in the tray when a tray host is available. The window shows the battery metrics header, Charge Limit checkbox and Apply button, Min/Max thresholds, Bypass Charging toggle, LED toggle/brightness/color wheel/HEX field, sleep-mode LED checkbox, and Refresh. Closing the window hides it to the tray; use the tray menu to Show or Quit. OS shutdown/logout requests and termination signals (`SIGTERM`/`SIGINT`/`SIGHUP`/`SIGQUIT`) are allowed to exit promptly instead of being blocked by close-to-tray behavior.

### CLI

`~/.local/bin/ayaneo-toolkit` prints JSON with `schemaVersion: 1`. Exit codes: `0` success, `1` usage error, `2` unsupported device/refused operation (for example `managed-by-charging-limit`), `3` runtime/state/permission error.

```bash
ayaneo-toolkit status
ayaneo-toolkit capabilities
ayaneo-toolkit charge status
ayaneo-toolkit charge set auto|inhibit-charge
ayaneo-toolkit charge toggle
ayaneo-toolkit charge apply
ayaneo-toolkit charge clear

ayaneo-toolkit led status
ayaneo-toolkit led set --on [--brightness 0..255] [--color '#RRGGBB' | 'R G B'] [--suspend-mode oem|keep|off]
ayaneo-toolkit led set --off
ayaneo-toolkit led apply
ayaneo-toolkit led clear

ayaneo-toolkit limit status
ayaneo-toolkit limit enable [--upper 85 --lower 75]
ayaneo-toolkit limit set --upper 85 --lower 75
ayaneo-toolkit limit disable
ayaneo-toolkit limit clear

ayaneo-toolkit daemon [--interval 15] [--max-ticks N]
```

`status` includes device/battery metrics, current charge behaviour, LED state, charging-limit state, and a read-only `daemon` lock-probe result (`running`: `true`/`false`/`null`). Writes are serialized with `/run/ayaneo-toolkit/{charge,led,daemon}.lock`; missing lock directory or permission problems return structured errors.

### Decky QAM plugin

After installing the plugin and reloading Decky, open the Quick Access Menu. The plugin provides Charge Limit/threshold controls and Apply, Bypass Charging, LED and brightness, HEX-first color with preview and visual-only wheel, sleep-mode LED toggle, Refresh, the battery metrics header, and the daemon-inactive warning. Controller focus order covers the native interactive controls; the ColorWheel is pointer/touch only and skipped by controller/Tab navigation. If the CLI is missing, the plugin shows `cli-not-found`; install the CLI or point `AYANEO_TOOLKIT_CLI` at it and Refresh.

## Build and test

Requirements: .NET SDK 10.0.401 (pinned by `global.json`), Node.js/npm for the Decky plugin, and Python 3 for backend tests/smoke.

```bash
# Automated suite (read-only hardware checks by default)
bash contrib/test-all.sh

# Decky plugin only
cd decky
npm ci
npm run typecheck
npm run test:frontend
npm run test:backend
npm run build   # keep committed dist/index.js in sync
```

`contrib/test-all.sh` runs `dotnet restore/build/test`, self-contained CLI/App publish checks, shell syntax checks, udev rule verification when available, Decky typecheck/frontend/backend tests/build (verifying `dist/index.js` is unchanged), and a Desktop-mode Decky backend live smoke against a freshly published temporary CLI. Pass `--write` only when explicit permission to perform a safe hardware smoke has been given (LED color/brightness and manual charge with temporary XDG state and baseline restore); `--skip-smoke` omits the live smoke. Set `DOTNET=/path/to/dotnet` or `NPM=/path/to/npm` to override tools. See [docs/TESTING.md](docs/TESTING.md).

## Repository structure

- `src/AyaneoAir1SToolkit.Core/` — hardware probe, charge/LED/limit controllers, state stores, file locks, daemon policy/probe, battery metrics.
- `src/AyaneoAir1SToolkit.Cli/` — JSON CLI front end (`ayaneo-toolkit`).
- `src/AyaneoAir1SToolkit.App/` — Avalonia desktop UI, view model, color wheel, tray/startup policy.
- `tests/AyaneoAir1SToolkit.Tests/` — C# unit/script/CLI tests.
- `decky/` — Decky Loader plugin: `main.py`, `src/` TypeScript/React sources and pure logic modules, committed `dist/index.js`, `tests/`, `plugin.json`, `package.json`.
- `contrib/` — install/uninstall scripts, desktop/autostart entries, systemd user unit, udev/tmpfiles templates, and `test-all.sh`.
- `docs/` — installation, architecture, hardware interfaces, testing, release notes, and scope/non-goals.

## Uninstall

From a source checkout, run the bundled uninstaller as your normal user:

```bash
bash contrib/uninstall-app.sh
```

This stops/removes the user service, restores charge `auto`, turns the LED off, resets LED color to `0 0 0`, clears persisted state, and removes the launchers, desktop/autostart entries, installed app/CLI directories, and an empty config directory. Remove the Decky plugin folder separately through Decky. Use `bash contrib/uninstall-user-service.sh` to remove only the background service. System `/etc/udev/rules.d/70-ayaneo-toolkit*.rules`, `/etc/tmpfiles.d/70-ayaneo-toolkit.conf`, and `/run/ayaneo-toolkit` locks are left in place; remove them manually with `sudo` if desired. Uninstall does not reset LED `suspend_mode` (restore `oem` before removing the optional LED rule if needed).

For the binary release (`install.sh` package without `contrib/`), follow the manual uninstall steps in `README.txt`: disable/remove the user service, run the CLI restore commands (`limit disable`/`clear`, `charge set auto`, `led set --off`, `led set --color "0 0 0"`, optional `led set --suspend-mode oem`, `charge clear`, `led clear`) while the CLI and udev rules still exist, then remove `~/.local/lib/ayaneo-toolkit`, `~/.local/lib/ayaneo-air1s-toolkit`, the launcher/desktop/autostart entries, user data, and root-owned plugin/udev/tmpfiles/lock files as appropriate. See [docs/INSTALL.md](docs/INSTALL.md).

## Safety and limitations

- **Charge-behaviour token control only.** The charge interface changes the kernel `charge_behaviour` token (`auto` / `inhibit-charge`). True hardware bypass or a specific battery-effect has **not** been proven; lower-SoC (60–70%) validation has not been performed. No wall-input wattage, zero-drain, or true-bypass claim is made.
- **Charge Limit requires the daemon.** Thresholds are persisted by the CLI/app, but enforcement happens on the `ayaneo-toolkitd.service` 15-second tick. If the service is not running, the UIs warn that the limit is inactive. The daemon starts in the logged-in user session by default; enable linger separately if it must run before login.
- **Tie-breakers:** Charge Limit wins over manual Bypass when enabled; disable Charge Limit to unlock manual controls. AC offline and malformed state fail safe to `auto` where possible.
- **Battery metrics are read-only estimates.** Power is the BMS battery value (`power_now`), not wall input. Charge rate is derived from `power_now` / `energy_full` and the kernel status sign, which can be misleading if the adapter is underpowered.
- **Privilege model:** an unprivileged installer and app/CLI; no raw EC, WMI/ACPI, debugfs, `/dev/mem`, kernel modules/patches, `setuid`, world-writable sysfs, or `rpm-ostree` layering. `/etc` changes for udev rules and tmpfiles are separate manual `sudo` steps.
- **Deferred/device-dependent areas:** AC unplug/replug and ≤70% hysteresis crossing, LED `suspend_mode` privileged behavior and AC/suspend reset, next-login autostart execution, tray behavior under every desktop environment, and Decky Game Mode/root/XDG ownership/controller/visual behavior should be verified on the target device when used. Steam stylesheet class names used for Decky slider containment may change with Steam updates.
- The software is provided **as-is**, without warranty. See [LICENSE](LICENSE) (CC0-1.0 Universal). See [docs/UNSUPPORTED.md](docs/UNSUPPORTED.md) for explicit non-goals.

## Documentation

- [Installation](docs/INSTALL.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Hardware interfaces and permissions](docs/HARDWARE.md)
- [Testing](docs/TESTING.md)
- [Release notes](docs/RELEASE_NOTES.md)
- [Scope and non-goals](docs/UNSUPPORTED.md)
- [License (CC0-1.0)](LICENSE)
