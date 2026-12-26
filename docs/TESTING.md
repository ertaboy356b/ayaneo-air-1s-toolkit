> **Binary release note:** This document describes testing the source repository. The binary release bundle does not include source tests or `contrib/test-all.sh`; use the source repository for those commands.

# Testing

## Requirements

- .NET SDK **10.0.401** (pinned in `global.json`).
- Node.js and npm for Decky frontend/backend tests and build.
- Python 3 for the Decky test suite and live smoke.
- Linux x64; `udevadm` is optional and used for rule syntax verification when available.

Containers or minimal environments without ICU support may need `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`. The project script defaults this variable unless already set. `contrib/test-all.sh` uses `DOTNET` and `NPM` environment overrides if provided, otherwise `dotnet`/`npm` from `PATH`, falling back to `$HOME/.dotnet/dotnet` for the SDK if present.

## Automated suite

Run from a clean checkout:

```bash
bash contrib/test-all.sh
```

Options:

- `--skip-smoke` — run all automated tests except the Desktop-mode Decky backend live smoke.
- `--write` — additionally run the explicit **safe hardware smoke** in `decky/tests/live_backend_smoke.py` (LED color/brightness and manual charge writes with temporary XDG state and baseline restore). Use only on supported hardware when real device writes are explicitly approved. Do not use this flag casually.

The suite performs:

1. `dotnet restore`, `dotnet build --no-restore`, and `dotnet test --no-build` — **172 C# tests** covering Core, CLI, App view-model/policies, tray/startup/shutdown policy and signal cleanup state, installer/service scripts, lock hardening, daemon/limit behavior, battery metrics, and daemon probing.
2. Self-contained `linux-x64` publish checks for CLI and App (expected 192 and 218 files) to a temporary directory; verifies apphost executability.
3. `bash -n` syntax checks for `contrib/*.sh`.
4. `udevadm verify` on the udev rule templates when available.
5. Decky plugin checks in `decky/`:
   - `npm ci` (network required on first run),
   - `npm run typecheck`,
   - `npm run test:frontend` — **26 node:test tests** (`color_logic`, `controller_logic`, `layout_css`, `led_form_logic`, `battery_logic`, `limit_warning_logic`),
   - `npm run test:backend` — **16 Python unittest tests** using a fake CLI and temp directories,
   - `npm run build`, then verifies committed `decky/dist/index.js` is unchanged.
6. Desktop-mode Decky backend live smoke using a freshly published CLI from the temporary directory (not a host-installed CLI), with temporary XDG state by default and no hardware writes unless `--write` is passed.

The run ends with `ALL TESTS PASS` on success; the temporary directory is removed by a trap.

## Individual test commands

```bash
# C# tests
dotnet test

# Decky frontend
cd decky
npm ci
npm run typecheck
npm run test:frontend
npm run build

# Decky backend (fake CLI; no hardware writes)
cd decky
npm run test:backend

# Decky live backend smoke against a published or installed CLI
PYTHONDONTWRITEBYTECODE=1 python3 decky/tests/live_backend_smoke.py --cli /abs/path/to/ayaneo-toolkit
# Read-only by default. Add --write only with explicit permission for safe hardware smoke.
```

The live smoke verifies backend methods, owner-home/CLI resolution, error handling, read-only status behavior, and cleanup. Read-only mode uses temporary XDG config and must not create state; write mode temporarily changes LED/manual charge behavior, backs up/restores baseline, and must only be used with explicit approval on supported hardware. It does not perform Game Mode/Decky-loader or visual verification.

## Publish verification

Self-contained publish commands:

```bash
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet publish src/AyaneoAir1SToolkit.Cli/AyaneoAir1SToolkit.Cli.csproj -c Release -r linux-x64 --self-contained true -o publish/cli
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet publish src/AyaneoAir1SToolkit.App/AyaneoAir1SToolkit.App.csproj -c Release -r linux-x64 --self-contained true -o publish/app
```

Expected fresh publish outputs: CLI 192 files, App 218 files, with executable apphosts `publish/cli/ayaneo-toolkit` and `publish/app/AyaneoAir1SToolkit.App`. `contrib/test-all.sh` performs this publish check automatically.

## Installer/service script tests

`AppScriptTests` and `ServiceScriptTests` run the shell scripts against temporary `HOME`, fake publish directories, fake CLI scripts, and shim `systemctl` binaries. They cover:

- DMI device guard failing closed with no writes on mismatch/missing/unreadable DMI, accepting `AIR 1S` and `AIR 1S Limited`, and test-only `AYANEO_TOOLKIT_DMI_ROOT`;
- staged install preserving an existing install on copy failure, launcher symlinks, quoted desktop/autostart entries, autostart opt-out/override, and preserving state/config/autostart/unit on reinstall;
- automatic service install/enable when `systemctl --user` works and nonfatal warning with host instruction when unavailable;
- direct `install-user-service.sh` guard and unit rendering/quoted ExecStart;
- uninstall removing only empty config directories, honoring XDG overrides, and resetting LED color to `0 0 0` after `led set --off`.

These tests never modify the real user systemd service or hardware.

## Clean-clone verification

To verify a fresh checkout and avoid relying on ignored build artifacts:

```bash
git clone . /tmp/toolkit-verify
cd /tmp/toolkit-verify
bash contrib/test-all.sh
git status --porcelain
cd -
rm -rf /tmp/toolkit-verify
```

`git status --porcelain` should be empty after the suite (generated publish files live under the suite's temp directory; `decky/dist/index.js` must remain unchanged after `npm run build`).

## Scope of automated tests

- Core/CLI tests use simulated sysfs trees and temporary state/lock paths; they verify parsing, validation, persistence, locking/timeouts, limit policy transitions, errors, and JSON contracts.
- App tests cover view-model behavior, sync policy, tray/startup behavior, and shutdown policy (`TrayWindowControllerTests`, `AppShutdownStateTests`): user close hides to tray, OS/application shutdown close reasons never hide/cancel and trigger shutdown, tray Quit is idempotent, hidden-window shutdown exits, signal/shutdown flags are one-shot, and tray/polling cleanup runs once. They do not require a display server. A published Linux x64 app can also be smoke-tested under Xvfb by sending `SIGTERM`/`SIGINT`/`SIGHUP` and verifying prompt exit with no leftover process.
- Decky frontend tests cover pure logic, CSS constraints, and source wiring; they are not a Steam GamepadUI visual/integration test. Actual controller focus, on-screen keyboard, slider rendering, and visual layout depend on Steam/Decky runtime behavior and should be checked on the target device when needed.
- Hardware validation of charge-behaviour effects, lower-SoC hysteresis, AC unplug/replug, privileged `suspend_mode`, and Decky Game Mode/root/XDG ownership is outside the hermetic suite; see [RELEASE_NOTES.md](RELEASE_NOTES.md) and [UNSUPPORTED.md](UNSUPPORTED.md).
