#!/usr/bin/env bash
set -euo pipefail

CLI="${AYANEO_TOOLKIT_CLI:-$HOME/.local/bin/ayaneo-toolkit}"
UNIT_DIR="$HOME/.config/systemd/user"
UNIT_DST="$UNIT_DIR/ayaneo-toolkitd.service"
status=0

if command -v systemctl >/dev/null 2>&1; then
  systemctl --user disable --now ayaneo-toolkitd.service >/dev/null 2>&1 || true
fi
rm -f "$UNIT_DST"
if command -v systemctl >/dev/null 2>&1; then
  systemctl --user daemon-reload >/dev/null 2>&1 || true
fi

run_cli() {
  if ! "$CLI" "$@" >/dev/null 2>&1; then
    echo "warning: CLI command failed: $*" >&2
    status=1
  fi
}

# Clear/unlock persisted state before restoring hardware: this removes malformed
# limit/LED state that would otherwise block the restore commands.
if [[ -x "$CLI" ]]; then
  run_cli limit disable
  run_cli limit clear
  run_cli led clear
  run_cli charge clear
  run_cli charge set auto
  run_cli led set --off
  run_cli led set --color "0 0 0"
  # Restore commands persist their applied mode; clear those final state files too.
  run_cli charge clear
  run_cli led clear
else
  echo "warning: CLI not found or not executable: $CLI; hardware/state restore skipped" >&2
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
  echo "Removed user service ayaneo-toolkitd.service and restored/cleared state via CLI"
else
  echo "warning: one or more cleanup/restore steps did not complete; check hardware/state manually" >&2
fi
exit "$status"
