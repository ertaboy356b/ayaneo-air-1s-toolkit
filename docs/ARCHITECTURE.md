# Architecture

## Overview

The toolkit has four layers built around one shared Core:

1. **Core library** (`src/AyaneoAir1SToolkit.Core`) — all hardware probing, sysfs validation/writes, state persistence, file locking, charging-limit policy, daemon probing, and battery metric derivation.
2. **CLI** (`src/AyaneoAir1SToolkit.Cli`, executable `ayaneo-toolkit`) — JSON interface over Core.
3. **Desktop app** (`src/AyaneoAir1SToolkit.App`, Avalonia) — compact GUI that calls Core directly.
4. **Decky plugin** (`decky/`) — React/TypeScript QAM UI with a Python backend that calls only the CLI (no sysfs or shell writes in Python/JS).

The desktop app and Decky plugin do not duplicate hardware safety logic. Both surface the same concepts: charge behaviour (manual Bypass or limit-managed), LED color/brightness/sleep mode, charging-limit thresholds, daemon status, and read-only battery metrics.

## Core

- **Hardware probe and allowlist** — reads DMI identity (`sys_vendor`, `product_name`, `product_family`, `board_name`). Only `AYANEO` + `AIR 1S` or `AIR 1S Limited` is supported; other devices are reported as unsupported and mutations are refused. Hardware paths are centralized in `HardwarePaths`/`HardwareProbe`.
- **ChargeController** — reads `/sys/class/power_supply/BAT0/charge_behaviour` and accepts only advertised `auto` / `inhibit-charge` tokens. Manual writes persist the desired mode in `state.json`. Writes verify readback and serialize through `/run/ayaneo-toolkit/charge.lock`. Manual operations are refused with `managed-by-charging-limit` while a charging limit is enabled. `SetModeManaged` is the internal policy-only write used by the daemon and does not overwrite the manual `state.json`.
- **LedController** — validates and controls `/sys/class/leds/ayaneo:rgb:joystick_rings`: `brightness` clamped to `max_brightness`, RGB channels per `multi_index`/`multi_max_intensity`, and optional `suspend_mode` (`oem`/`keep`/`off` only when advertised). Writes `multi_intensity` before `brightness`; never writes `trigger`. State persists in `led-state.json`; lock is `/run/ayaneo-toolkit/led.lock`. Persisted `ApplyPersisted` is lenient for unavailable `suspend_mode` so brightness/color still apply with a warning.
- **LimitController** — validates thresholds (defaults 80/70; each 1–100, lower < upper, gap ≥ 5) and persists `{enabled, upperPercent, lowerPercent}` in `limit-state.json`. Limit state is separate from manual charge state. Enabling/disable only changes persisted limit state; actual charge-behaviour writes are done by the daemon tick.
- **State stores** — atomic JSON writes via temp file + rename in the XDG config directory (`$XDG_CONFIG_HOME/ayaneo-toolkit/` or `~/.config/ayaneo-toolkit/`), with separate files for charge, LED, and limit state. Malformed persisted state is reported as a structured persistence error rather than silently discarded.
- **File locks** — `ExclusiveFileLock` opens lock files under `/run/ayaneo-toolkit` without creating the directory or falling back to `/tmp`. Missing directory, timeouts, and symlinks produce clear errors. The tmpfiles template defines the directory (`0770 root:wheel`) and lock files (`0660 root:wheel`).
- **DaemonRunner** — enforces persisted state on a 15-second default tick (configurable interval/count for tests). On startup it applies persisted LED state, then either enforces the charging limit or applies the persisted manual charge mode unless the limit is enabled. Each tick:
  - detects AC transitions and reapplies persisted LED state; when the limit is disabled it also reapplies persisted manual charge state;
  - with the limit enabled: AC online and capacity ≥ upper → managed `inhibit-charge`; capacity ≤ lower → managed `auto`; between thresholds → hold; AC offline → fail-safe `auto` if currently inhibiting; missing charge status/interface or malformed limit state → log and fail-safe `auto` where possible;
  - when the limit transitions from enabled to disabled, restores persisted manual charge state (`manual-charge-restored`) or reports `limit-disabled`;
  - writes JSON-line startup/tick/shutdown logs when given a log writer.
  The daemon holds `/run/ayaneo-toolkit/daemon.lock` for its lifetime and handles SIGINT/SIGTERM gracefully.
- **DaemonProbe** — read-only, non-blocking exclusive probe of the daemon lock file: held lock → `running`; free/missing lock file → `not-running`; missing dir, permission failure, symlink, or malformed path → `unknown` with an error string. It never creates or modifies files.
- **BatteryMetrics** — formats read-only battery data: capacity `%` or `—`; BMS power `power_now` µW / 1e6 in W (~1 decimal) or `—`; signed `%/h` from `power_now`/`energy_full` and kernel status (Charging positive, Discharging negative, Full/Not charging zero, missing/unknown/zero energy full → `—`). Tooltips document that power is BMS battery power (not wall input) and that the derived charge rate sign follows kernel status and can mislead if the adapter is underpowered.

## CLI

`CliRunner` implements `status`, `capabilities`, `charge`, `led`, `limit`, and `daemon` commands with JSON documents (`schemaVersion: 1`) on stdout and concise errors on stderr. Exit codes are 0 (success), 1 (usage), 2 (unsupported device or refused operation such as `managed-by-charging-limit`/invalid thresholds), and 3 (runtime, lock, timeout, permission, persistence, or malformed-state errors). Error codes are stable strings in the JSON where applicable (`managed-by-charging-limit`, `invalid-thresholds`, `permission-denied`, `busy`, `timeout`, `read-back-mismatch`, `persistence-failed`, etc.). `status` additively includes `battery.metrics` and `daemon` lock-probe fields.

## Desktop app (Avalonia)

- `ToolkitViewModel` wraps Core controllers, moves Core calls off the UI thread, and exposes bindable state/messages; tests inject simulated hardware via internal constructors.
- `UiSyncPolicy`/`UiSyncContext` decide which form fields may be synchronized from status:
  - initial load and explicit Refresh sync LED and Min/Max fields;
  - successful Limit Apply syncs the saved thresholds while preserving unsaved LED fields;
  - validation/backend errors, LED Apply, sleep toggle, manual Bypass, and background polling preserve user-entered Min/Max (and unsaved LED fields as applicable).
- `RefreshMetricsAsync` refreshes read-only battery metrics plus live daemon/charge/limit state on a 7-second `DispatcherTimer`, skipped when a refresh is already in flight; it does not rewrite Min/Max or LED form controls. `UpdatePollingUi` updates live Charge Limit/Bypass/warning controls after the daemon tick.
- The UI is a compact 300×500 stacked layout: read-only battery metrics header at the top, Charge Limit/Apply + daemon warning, Min/Max fields, Bypass Charging toggle (active only when Charge Limit is OFF), LED toggle/brightness, color wheel + preview + HEX field, sleep-mode LED checkbox, Apply/Refresh buttons, concise message line. Hex accepts `#RRGGBB`/`RRGGBB`/8-digit `#AARRGGBB` (alpha ignored); invalid input shows `invalid-color: use #RRGGBB` and does not write hardware.
- Tray/startup logic lives in `TrayWindowController`, `AppShutdownState`, and `StartupOptions`: normal launch shows the window; `--minimized`/`--tray` starts hidden only when a tray is available; a genuine user close (`WindowCloseReason.WindowClosing`) hides to tray when available and quits normally on tray failure/Quit; OS/application shutdown close reasons (`OSShutdown`/`ApplicationShutdown`) are never cancelled or hidden and trigger shutdown cleanup. POSIX signal handlers (`SIGTERM`/`SIGINT`/`SIGHUP`/`SIGQUIT`) cancel default termination, request one-shot shutdown state, stop metrics polling, dispose the tray icon, and post UI-thread lifetime shutdown; a 1.5-second fallback exits if the UI dispatcher cannot complete shutdown. `desktop.ShutdownRequested` never cancels, `desktop.Exit` cleanup is idempotent, and `ShutdownMode.OnExplicitShutdown` is changed before explicit shutdown so hidden/visible tray apps exit promptly. Tray creation is wrapped in a try/catch and falls back to closing the window on failure.
- App Apply success messages include saved thresholds, e.g. `Charge Limit on: upper 85% / lower 75%` or `Charge Limit off: upper 85% / lower 75%`.

## Decky Loader plugin

### Python backend (`decky/main.py`)

- Exposes `get_status`, `get_charge_status`, `get_led_status`, `get_limit_status`, `apply_led`, `apply_limit`, and `set_manual_charge` callables.
- All hardware writes go through the shared CLI using `subprocess.run` with a list of arguments (no shell), a 10-second timeout, and `asyncio.to_thread` off the Decky event loop.
- Input validation allowlists booleans/integers/enums and validates colors/hex and threshold bounds before invoking the CLI; it maps CLI exit codes and error codes into structured `{success, data, error}` responses.
- Owner resolution: absolute `AYANEO_TOOLKIT_HOME` > `decky.DECKY_USER_HOME` > `AYANEO_TOOLKIT_USER`/`DECKY_USER`/`SUDO_USER` non-root passwd entry > `Path.home()`. `AYANEO_TOOLKIT_CLI` overrides the CLI path; `AYANEO_TOOLKIT_XDG_CONFIG_HOME` overrides config root. Relative overrides are ignored.
- When running as root (Decky `flags: ["root"]`), the CLI subprocess is launched with the resolved non-root owner's uid/gid and supplementary groups, and with owner `HOME`/`XDG_CONFIG_HOME`, avoiding root-owned config/state files and enabling `wheel` access to the charge udev rule. If no non-root owner can be resolved, it returns `owner-identity-unresolved` rather than writing root-owned state.
- `apply_led` accepts full hex color (including optional alpha which is ignored) and optional allowlisted `suspend_mode` (`oem|keep|off`) only when the sleep-mode checkbox requests it; color-only applies omit `suspend_mode`. Without the optional LED rule, a permission error is returned concisely without corrupting color/brightness.

### Frontend (`decky/src`)

- `index.tsx` uses native `@decky/ui` controls (`ToggleField`, `SliderField`, `TextField`, `ButtonItem`) so Steam GamepadUI provides focus traversal, D-pad/A/Enter, on-screen keyboard, sliders, and focus rings. Controls are stacked full-width in compact cards; `HEX` TextField is at the top of the Color section as the primary controller RGB control, followed by a preview swatch and a visual-only non-focusable `ColorWheel` (pointer/touch only; no `tabIndex`/controller/keyboard handlers; skipped by controller/Tab order).
- Controller focus order is Charge Limit → Min → Max → Apply → Bypass (disabled/skipped when limit ON) → LED → Brightness → HEX → Sleep → Apply LED → Refresh. Visual-only elements are not in the focus order.
- `layoutCss.js` scopes native Card/Field/SliderField min-width overrides inside `.aytk-card` so slider track/thumb/focus outline and cards fit without clipping; it intentionally does not use `overflow: hidden`. Hashed Steam class names are referenced by the scoped CSS and may need updates if Steam changes them.
- `statusFormUpdate` controls which form fields sync from status: initial load/Refresh sync both; LED Apply syncs LED only; Limit success syncs thresholds only; errors, Manual Bypass, and polling preserve unsaved fields. `handleSleepChange` builds its request from current form values via `buildSleepLedRequest` and does not call `load`/`applyStatus`, so unsaved LED fields are preserved; invalid hex returns a concise error with no write; the sleep checkbox restores on failure.
- Polling runs every 7 seconds and updates metrics, live `charge.current`/limit state, and daemon warning via `polledStatusUpdate` without overwriting form fields. Manual Apply/Refresh update full status+metrics.
- Pure logic modules (`colorLogic`, `controllerLogic`, `layoutCss`, `ledFormLogic`, `batteryLogic`, `limitWarningLogic`) are unit tested with `node:test`; the built `dist/index.js` is committed and checked by the test suite.

## Safety and precedence model

- **Charge Limit wins:** while `limit-state.json` has `enabled: true`, manual charge writes are refused with `managed-by-charging-limit`; manual Bypass is disabled in both UIs. Disabling Charge Limit unlocks manual controls and lets the daemon restore persisted manual `state.json`.
- **Daemon is the enforcing agent:** limit changes save state and take effect on the daemon tick. UIs warn when Charge Limit is ON and the lock probe reports the daemon is not running/unknown.
- **No raw hardware:** only documented kernel sysfs attributes are read/written. There is no raw EC, WMI/ACPI, debugfs, `/dev/mem`, kernel module loading, `setuid`, world-writable sysfs, or `rpm-ostree` layering. No `/tmp` lock fallback.
- **Privilege boundaries:** unprivileged user install and app/CLI; system udev/tmpfiles setup is separate manual `sudo`; Decky root subprocess drops to owner. LED `brightness`/`multi_intensity` rely on the distribution's Steam LED udev permissions; `suspend_mode` requires the optional rule. Device guard (DMI) runs before any installer/service mutation, with `AYANEO_TOOLKIT_DMI_ROOT` documented as a test-only override; uninstall scripts are intentionally ungated.
- **Honest limits:** charge-behaviour token control only; true bypass and battery effect are unverified; lower-SoC validation is not performed; battery metrics are BMS-derived, not wall input. See [UNSUPPORTED.md](UNSUPPORTED.md) and [HARDWARE.md](HARDWARE.md).
