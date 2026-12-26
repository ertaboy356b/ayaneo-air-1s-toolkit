# Installation

## Requirements

- **Device:** AYANEO Air 1S or AYANEO Air 1S Limited. The installer and service script read DMI identity and refuse any other machine before making changes.
- **System:** Linux x64 desktop session with user systemd (`systemctl --user`) for the background service and a Decky Loader installation if you want the QAM plugin. The release binaries are self-contained `linux-x64` publishes.
- **Privileges:** user files (CLI, app, desktop entry, autostart, user service) are installed as your normal user without `sudo`. System udev rules and tmpfiles configuration under `/etc` are separate manual `sudo` steps; the installer prints the exact commands for missing prerequisites and never runs `sudo` itself. No `rpm-ostree` layering, kernel modules, raw EC, or world-writable sysfs is used.

## Quick install from a release zip

The release archive contains `publish/cli`, `publish/app`, `contrib/`, `decky/`, documentation, and a top-level quickstart. From the extracted top-level folder:

```bash
bash contrib/install-app.sh publish/cli publish/app
```

What the installer does:

1. Verifies DMI (`sys_vendor` = `AYANEO`, `product_name` = `AIR 1S` or `AIR 1S Limited`) and preflight checks, exiting nonzero without modifications if the check fails.
2. Stages and copies the self-contained CLI and app directories to `~/.local/lib/ayaneo-toolkit` and `~/.local/lib/ayaneo-air1s-toolkit` (a failed copy preserves an existing install).
3. Creates executable launcher symlinks `~/.local/bin/ayaneo-toolkit` and `~/.local/bin/ayaneo-air1s-toolkit`, installs `~/.local/share/applications/ayaneo-toolkit.desktop`, and writes `~/.config/autostart/ayaneo-toolkit.desktop` (`Exec="<app binary>" --minimized`, starts in the tray at graphical login). Re-running the installer preserves existing state, config, autostart, and unit files.
4. When `systemctl --user` works, installs/renders `~/.config/systemd/user/ayaneo-toolkitd.service` and enables/starts it. If user systemd is unavailable (for example, a container without a user bus), the install still succeeds and prints the fallback command to run on the desktop session:
   ```bash
   bash contrib/install-user-service.sh
   ```
5. Prints the installation summary and only the separate manual `sudo` instructions for missing prerequisites listed below.

Start the app from the application menu or `~/.local/bin/ayaneo-air1s-toolkit`. The CLI is `~/.local/bin/ayaneo-toolkit`. The autostart entry applies at the next graphical login.

### Separate manual `sudo` steps

Run only the commands the installer reports as missing (or install prerequisites in advance):

Runtime lock directory and lock files (required for writes):

```bash
sudo install -m 644 contrib/70-ayaneo-toolkit-tmpfiles.conf /etc/tmpfiles.d/70-ayaneo-toolkit.conf
sudo systemd-tmpfiles --create /etc/tmpfiles.d/70-ayaneo-toolkit.conf
```

Creates `/run/ayaneo-toolkit` (`0770 root:wheel`) and `charge.lock`, `led.lock`, `daemon.lock` (`0660 root:wheel`); recreated at boot. Without it, writes fail immediately with a missing lock-directory error (there is no `/tmp` fallback).

Charge behaviour access (required for non-root charge changes):

```bash
sudo install -m 644 contrib/70-ayaneo-toolkit.rules /etc/udev/rules.d/70-ayaneo-toolkit.rules
sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=power_supply
```

This makes `/sys/class/power_supply/BAT0/charge_behaviour` `0660 root:wheel` via the rule's `RUN+=` helper. The user who runs the CLI/app must be in the `wheel` group (or otherwise permitted).

Optional LED sleep-mode rule (`suspend_mode` writes):

```bash
sudo install -m 644 contrib/70-ayaneo-toolkit-led.rules /etc/udev/rules.d/70-ayaneo-toolkit-led.rules
sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=leds
```

This makes `suspend_mode` `0660 root:wheel`. LED `brightness`/`multi_intensity` are normally already writable through the Steam LED rule, so color and brightness controls can work without this optional rule. Without it, sleep-mode toggles may return `permission-denied` without corrupting color/brightness.

These udev files are separate from the distribution's Steam LED rule and should not edit files under `/usr/lib/udev/rules.d/`.

### Background daemon and Charge Limit

Charge Limit thresholds are persisted in `limit-state.json`; enforcement is performed by `ayaneo-toolkitd.service` on a 15-second tick. The installer enables/starts the user service when possible. Check it with:

```bash
systemctl --user status ayaneo-toolkitd.service
journalctl --user -u ayaneo-toolkitd.service -f
```

The user service starts with the logged-in user session by default. To run it before login, enable linger for your user separately (`loginctl enable-linger "$USER"`). If Charge Limit is ON and the daemon is not running, the desktop app and Decky QAM show `Limit inactive: background service not running`.

## Build from source and install

Prerequisites: .NET SDK 10.0.401 (pinned by `global.json`) and network access for the first restore. On hosts without ICU (for example minimal containers), export `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`.

```bash
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet publish src/AyaneoAir1SToolkit.Cli/AyaneoAir1SToolkit.Cli.csproj -c Release -r linux-x64 --self-contained true -o publish/cli
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet publish src/AyaneoAir1SToolkit.App/AyaneoAir1SToolkit.App.csproj -c Release -r linux-x64 --self-contained true -o publish/app
bash contrib/install-app.sh publish/cli publish/app
```

Run `bash contrib/test-all.sh` for automated verification before installing (see [TESTING.md](TESTING.md)). Do not copy only the apphost executable; the publish directories contain the required runtime and sibling libraries.

## Decky Loader plugin

The plugin is optional and requires an installed standalone CLI. The backend runs the CLI using the owner account (when Decky runs it as root it drops the subprocess to the resolved non-root owner).

1. Keep the plugin folder layout intact:
   ```text
   ayaneo-decky-plugin/
     plugin.json
     main.py
     package.json
     dist/index.js
   ```
   Do not flatten `dist/index.js` into the plugin root; the loader expects `dist/index.js`.
2. Copy `decky/ayaneo-decky-plugin/` into the Decky plugins directory (commonly `~/homebrew/plugins/`; ownership/permissions depend on how Decky Loader is installed), or install the included `decky/ayaneo-decky-plugin.zip` through Decky if your setup supports zip installation. Do not copy `node_modules`, source, or test files.
3. Reload/restart the Decky Plugin Loader, then open the Quick Access Menu.

Troubleshooting:

- The plugin calls `~/.local/bin/ayaneo-toolkit` by default. If the QAM shows `cli-not-found`, install the standalone CLI or set `AYANEO_TOOLKIT_CLI` to an absolute executable CLI path, then press Refresh.
- Environment overrides for owner state: `AYANEO_TOOLKIT_HOME` (absolute), `DECKY_USER_HOME`, `AYANEO_TOOLKIT_USER`/`DECKY_USER`/`SUDO_USER`, `AYANEO_TOOLKIT_XDG_CONFIG_HOME` (absolute), and `AYANEO_TOOLKIT_CLI` (absolute). Relative overrides are ignored. If no non-root owner can be resolved, the root backend returns `owner-identity-unresolved`.
- The plugin UI uses native Steam GamepadUI controls and scoped CSS overrides for slider containment; de-risking visuals/controller behavior on your exact Decky/Steam version may be useful. See [RELEASE_NOTES.md](RELEASE_NOTES.md) for known verification boundaries.

## State and configuration paths

Persisted state follows XDG (`$XDG_CONFIG_HOME`, default `~/.config`):

- `~/.config/ayaneo-toolkit/state.json` — manual charge mode.
- `~/.config/ayaneo-toolkit/led-state.json` — LED brightness/color/suspend mode.
- `~/.config/ayaneo-toolkit/limit-state.json` — charging-limit thresholds/enabled flag.

The daemon and CLI/app use the same files when run as the same user. Locks live in `/run/ayaneo-toolkit/` (`charge.lock`, `led.lock`, `daemon.lock`).

## Uninstall

```bash
bash contrib/uninstall-app.sh
```

This removes the launchers, desktop/autostart entries, and installed app/CLI directories; invokes `contrib/uninstall-user-service.sh` (stops/disables/removes the user unit and restores charge `auto`, LED off, LED color `0 0 0`, and clears persisted state); and removes an empty config directory. Use `bash contrib/uninstall-user-service.sh` directly if you want to remove only the background service. Remove the Decky plugin folder separately through Decky.

Notes:

- System-managed `/etc/udev/rules.d/70-ayaneo-toolkit*.rules`, `/etc/tmpfiles.d/70-ayaneo-toolkit.conf`, and `/run/ayaneo-toolkit` locks are left in place by the uninstaller; remove them manually with `sudo` if desired.
- Uninstall does not reset LED `suspend_mode`; set it back to `oem` before uninstalling if needed, or restore it with `ayaneo-toolkit led set --suspend-mode oem` while the optional LED rule is still present.

## Safety notes

Charge Limit and Bypass Charging control the `charge_behaviour` kernel token only. True bypass/battery effect has not been verified, lower-SoC validation has not been performed, and no wall-input or zero-drain claim is made. Charge Limit only enforces while the daemon is running. Do not use raw EC/WMI/debugfs or load custom kernel modules. See [HARDWARE.md](HARDWARE.md), [ARCHITECTURE.md](ARCHITECTURE.md), and [UNSUPPORTED.md](UNSUPPORTED.md).
