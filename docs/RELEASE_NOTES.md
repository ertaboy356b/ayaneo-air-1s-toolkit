# Release Notes

## Version 0.1.0

Initial public release of **Ayaneo Air 1S Toolkit** for Linux x64: a standalone Avalonia desktop app, JSON CLI, charging-limit daemon, installer assets, and optional Decky Loader plugin for the AYANEO Air 1S.

### Highlights

- **Shared Core + CLI**
  - C# Core implements hardware probing, sysfs validation, persistence, locks, charging-limit policy, daemon probing, and read-only battery metrics.
  - `ayaneo-toolkit` JSON CLI (`schemaVersion: 1`): `status`, `capabilities`, `charge`, `led`, `limit`, and `daemon` commands; consistent exit codes and error codes.
- **Charge behaviour / Bypass Charging**
  - Reads and writes `BAT0/charge_behaviour` (`auto`/`inhibit-charge`) only if advertised and verified by readback.
  - Manual Bypass Charging is active when Charge Limit is OFF; Charge Limit wins and locks manual controls (`managed-by-charging-limit`) when ON. Disabling Charge Limit unlocks manual controls and the daemon restores the persisted manual mode.
- **Joystick-ring RGB LED**
  - On/off, brightness, RGB color, and optional `suspend_mode` (`oem`/`keep`/`off`) when advertised.
  - Color wheel with synced HEX (`#RRGGBB`/`#AARRGGBB`, alpha ignored; invalid input rejected without hardware write) in both desktop and Decky UIs.
  - Writes color before brightness; never writes `trigger`.
- **Charging limit and hysteresis daemon**
  - Configurable thresholds (defaults 80% / 70%; bounds 1–100%, lower < upper, gap ≥ 5 points), persisted separately in `limit-state.json`.
  - `ayaneo-toolkitd.service` user daemon enforces every 15 seconds: at/above upper → `inhibit-charge`; at/below lower → `auto`; between → hold; AC offline/errors/malformed state → fail-safe `auto` where possible.
  - Read-only daemon lock probe and concise `Limit inactive: background service not running` warning in both UIs when Charge Limit is ON and the daemon is not running/unknown.
- **Read-only battery metrics header**
  - Battery percentage, BMS power (`power_now` W), and derived signed charge rate (`%/h`) in the desktop app and Decky QAM.
  - 7-second polling updates only metrics/live daemon state and preserves unsaved form fields.
- **Desktop app (Avalonia)**
  - Compact 300×500 UI, tray icon with Show/Quit, close-to-tray, normal launch window and `--minimized`/`--tray` tray startup, plus an autostart entry created by the installer.
  - Prompt shutdown/logout behavior: user window close hides to tray, while OS/application shutdown close reasons and `SIGTERM`/`SIGINT`/`SIGHUP`/`SIGQUIT` exit cleanly without blocking session logout or shutdown (tray/polling cleanup is idempotent, with a fallback exit if the UI dispatcher cannot complete shutdown).
  - Preserves user-entered Min/Max thresholds across validation/backend errors, LED Apply, sleep toggle, manual Bypass, and polling; syncs persisted thresholds on initial load/Refresh and successful Limit Apply.
  - Apply confirmation includes saved thresholds (e.g. `Charge Limit on: upper 85% / lower 75%`).
- **Decky Loader plugin**
  - QAM UI using native `@decky/ui` controls for GamepadUI focus/OSK/slider behavior; full-width stacked layout with HEX-first RGB, preview swatch, and visual-only non-focusable color wheel.
  - Scoped slider containment CSS, sleep-mode LED toggle that uses current form values and does not reset unsaved fields, battery metrics card, and daemon-inactive warning.
  - CLI-only Python backend (no shell/sysfs writes) with input allowlists, timeouts, owner-home/config resolution, and privilege drop to the non-root owner when running as root.
- **Installer and packaging**
  - Hardened `contrib/install-app.sh`: AYANEO Air 1S DMI guard before modifications, preflight checks, staged copies preserving an existing install on failure, launcher/desktop/autostart installation, automatic user service install/enable when `systemctl --user` works, or clear fallback instruction.
  - Reinstall preserves state/config/autostart/unit. Uninstall restores charge `auto`, LED off, LED color `0 0 0`, clears persisted state, and removes only an empty config directory.
  - Separate templates for charge udev rule, optional LED sleep-mode rule, and runtime lock tmpfiles configuration.

### Tests and verification

- Automated suite: **172 C# tests**, **26 Decky frontend tests**, **16 Decky backend tests**, plus self-contained publish checks, shell syntax checks, udev rule verification when available, and Decky live backend smoke.
- Tests use simulated sysfs/state or fake CLI/temp directories by default; the Decky live smoke is read-only unless explicitly run with `--write` (safe hardware smoke with temporary XDG and baseline restore).
- On-device behavior depends on the kernel/driver and system permissions; see [HARDWARE.md](HARDWARE.md) and [TESTING.md](TESTING.md).

### Known limitations and caveats

- **Charge-behaviour token control only:** true hardware bypass and battery effect are unverified; lower-SoC (60–70%) validation has not been performed. No wall-input, zero-drain, or bypass-proven claim is made.
- **Daemon dependency:** Charge Limit is enforced only while `ayaneo-toolkitd.service` is running. The service starts in the logged-in user session by default; enable linger if it must start before login.
- **AC / hysteresis edge cases:** AC unplug/replug and ≤70% hysteresis crossing are not verified on device; the daemon is designed to fail safe to `auto` on AC offline and malformed state where possible.
- **LED `suspend_mode`:** requires the optional privileged udev rule for non-root writes; AC/suspend reset behavior is device-dependent. Uninstall does not reset `suspend_mode`.
- **Battery metrics:** BMS battery power (`power_now`), not wall input; derived charge rate uses kernel status and can be misleading if the adapter is underpowered.
- **Decky UI:** native controls and scoped CSS rely on Steam/Decky behavior; actual Game Mode focus/OSK/slider rendering, root/XDG ownership, and visual layout should be verified on the target device. Steam class-name changes may require CSS updates. The ColorWheel is pointer/touch only.
- **Tray/desktop:** tray host support depends on the desktop environment; tray creation failure falls back to normal window close behavior. Next-login autostart execution and KDE tray appearance may vary by desktop configuration.
- **Supported hardware:** only AYANEO Air 1S / AIR 1S Limited with the expected kernel sysfs interfaces. No raw EC/WMI/modules/setuid/rpm-ostree support.

### License

CC0-1.0 Universal (see [LICENSE](../LICENSE)). Not affiliated with or endorsed by AYANEO, Valve, Decky Loader, or Bazzite.
