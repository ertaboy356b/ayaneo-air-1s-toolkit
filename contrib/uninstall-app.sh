#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
CLI_DEST="${AYANEO_TOOLKIT_CLI:-$HOME/.local/bin/ayaneo-toolkit}"
APP_DEST="$HOME/.local/bin/ayaneo-air1s-toolkit"
LIB_DIR="$HOME/.local/lib"
CLI_LIB_DIR="$LIB_DIR/ayaneo-toolkit"
APP_LIB_DIR="$LIB_DIR/ayaneo-air1s-toolkit"
DESKTOP_DEST="$HOME/.local/share/applications/ayaneo-toolkit.desktop"
AUTOSTART_DIR="${AYANEO_TOOLKIT_AUTOSTART_DIR:-$HOME/.config/autostart}"
AUTOSTART_DEST="$AUTOSTART_DIR/ayaneo-toolkit.desktop"
status=0

run_cli() {
  if ! "$CLI_DEST" "$@" >/dev/null 2>&1; then
    echo "warning: CLI command failed: $*" >&2
    status=1
  fi
}

if [[ -x "$SCRIPT_DIR/uninstall-user-service.sh" ]]; then
  if ! AYANEO_TOOLKIT_CLI="$CLI_DEST" "$SCRIPT_DIR/uninstall-user-service.sh"; then
    echo "warning: user service uninstall/restore reported failures" >&2
    status=1
  fi
elif [[ -x "$CLI_DEST" ]]; then
  # Fallback if the service helper is unavailable: same safe clear/restore/final-clear order.
  run_cli limit disable
  run_cli limit clear
  run_cli led clear
  run_cli charge clear
  run_cli charge set auto
  run_cli led set --off
  run_cli led set --color "0 0 0"
  run_cli charge clear
  run_cli led clear
else
  echo "warning: CLI not found and service uninstaller unavailable; hardware/state restore skipped" >&2
  status=1
fi

if ! rm -f "$APP_DEST" "$DESKTOP_DEST" "$CLI_DEST" "$AUTOSTART_DEST"; then
  echo "warning: failed to remove one or more installed launchers/desktop/autostart files" >&2
  status=1
fi
if ! rm -rf "$CLI_LIB_DIR" "$APP_LIB_DIR"; then
  echo "warning: failed to remove installed app/CLI directories" >&2
  status=1
fi
if [[ -e "$APP_DEST" || -L "$APP_DEST" || -e "$DESKTOP_DEST" || -L "$DESKTOP_DEST" ||
      -e "$CLI_DEST" || -L "$CLI_DEST" || -e "$AUTOSTART_DEST" || -L "$AUTOSTART_DEST" ||
      -e "$CLI_LIB_DIR" || -e "$APP_LIB_DIR" ]]; then
  echo "warning: installed files/directories still present after removal attempt" >&2
  status=1
fi

# Remove the now-empty per-user config directory only if empty (non-recursive rmdir);
# honor the Decky backend AYANEO_TOOLKIT_XDG_CONFIG_HOME override (consumed by Decky before invoking CLI;
# the shared C# CLI itself reads only XDG_CONFIG_HOME), then XDG_CONFIG_HOME, then ~/.config.
CONFIG_BASE="${AYANEO_TOOLKIT_XDG_CONFIG_HOME:-${XDG_CONFIG_HOME:-$HOME/.config}}"
CONFIG_DIR="$CONFIG_BASE/ayaneo-toolkit"
if [[ -d "$CONFIG_DIR" ]]; then
  rmdir "$CONFIG_DIR" 2>/dev/null || true
fi

if [[ "$status" -eq 0 ]]; then
  echo "Removed Ayaneo Air 1S Toolkit app, CLI, desktop entry, autostart entry, install directories and user service; restored/cleared state via CLI"
  echo "Note: /etc/udev/rules.d/70-ayaneo-toolkit.rules, optional /etc/udev/rules.d/70-ayaneo-toolkit-led.rules, /etc/tmpfiles.d/70-ayaneo-toolkit.conf and runtime /run/ayaneo-toolkit lock files (if installed) are system-managed and left in place; remove them manually with sudo if desired."
else
  echo "warning: one or more uninstall/restore steps did not complete; check hardware/state manually" >&2
fi
exit "$status"
