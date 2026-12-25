#!/usr/bin/env bash
set -euo pipefail

# Device guard: fail closed before any file/state/service modification. AYANEO_TOOLKIT_DMI_ROOT
# is a test-only override for temp fake DMI directories; production default is /sys/class/dmi/id.
DMI_ROOT="${AYANEO_TOOLKIT_DMI_ROOT:-/sys/class/dmi/id}"
require_ayaneo_air1s() {
  local vendor_file="$DMI_ROOT/sys_vendor"
  local product_file="$DMI_ROOT/product_name"
  local vendor="" product=""
  if [[ ! -f "$vendor_file" || ! -r "$vendor_file" || ! -f "$product_file" || ! -r "$product_file" ]]; then
    echo "error: cannot verify AYANEO Air 1S: unable to read DMI files under $DMI_ROOT (sys_vendor/product_name required); refusing installation" >&2
    exit 1
  fi
  vendor="$(tr -d '\r\n' < "$vendor_file" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
  product="$(tr -d '\r\n' < "$product_file" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
  if [[ "$vendor" != "AYANEO" || ( "$product" != "AIR 1S" && "$product" != "AIR 1S Limited" ) ]]; then
    echo "error: unsupported device: vendor='$vendor' product='$product' (AYANEO Air 1S / AIR 1S Limited required); refusing installation" >&2
    exit 1
  fi
}
require_ayaneo_air1s

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
CLI_SRC_DIR="${1:-${AYANEO_TOOLKIT_CLI_SRC:-$SCRIPT_DIR/../publish/cli}}"
APP_SRC_DIR="${2:-${AYANEO_TOOLKIT_APP_SRC:-$SCRIPT_DIR/../publish/app}}"
BIN_DIR="$HOME/.local/bin"
LIB_DIR="$HOME/.local/lib"
CLI_LIB_DIR="$LIB_DIR/ayaneo-toolkit"
APP_LIB_DIR="$LIB_DIR/ayaneo-air1s-toolkit"
CLI_BIN_NAME="ayaneo-toolkit"
APP_BIN_NAME="AyaneoAir1SToolkit.App"
CLI_DEST="$BIN_DIR/ayaneo-toolkit"
APP_DEST="$BIN_DIR/ayaneo-air1s-toolkit"
APP_EXEC="$APP_LIB_DIR/$APP_BIN_NAME"
DESKTOP_DIR="$HOME/.local/share/applications"
DESKTOP_DEST="$DESKTOP_DIR/ayaneo-toolkit.desktop"
AUTOSTART_DIR="${AYANEO_TOOLKIT_AUTOSTART_DIR:-$HOME/.config/autostart}"
AUTOSTART_DEST="$AUTOSTART_DIR/ayaneo-toolkit.desktop"
UNIT_DIR="$HOME/.config/systemd/user"
UNIT_DST="$UNIT_DIR/ayaneo-toolkitd.service"
INSTALL_AUTOSTART=1
if [[ "${AYANEO_TOOLKIT_NO_AUTOSTART:-0}" == "1" ]]; then
  INSTALL_AUTOSTART=0
fi

# Preflight checks (no modifications before these pass).
if [[ -z "${HOME:-}" || ! -d "$HOME" || ! -w "$HOME" ]]; then
  echo "error: HOME is not a writable directory: ${HOME:-<unset>}; refusing installation" >&2
  exit 1
fi
if [[ ! -d "$CLI_SRC_DIR" || ! -x "$CLI_SRC_DIR/$CLI_BIN_NAME" ]]; then
  echo "error: CLI publish directory missing or not executable: $CLI_SRC_DIR/$CLI_BIN_NAME (publish CLI first)" >&2
  exit 1
fi
if [[ ! -d "$APP_SRC_DIR" || ! -x "$APP_SRC_DIR/$APP_BIN_NAME" ]]; then
  echo "error: app publish directory missing or not executable: $APP_SRC_DIR/$APP_BIN_NAME (publish App first)" >&2
  exit 1
fi
SYSTEMCTL_USER_OK=0
if command -v systemctl >/dev/null 2>&1 && systemctl --user show-environment >/dev/null 2>&1; then
  SYSTEMCTL_USER_OK=1
fi

if [[ "$INSTALL_AUTOSTART" -eq 1 ]]; then
  if ! install -d -m 755 "$AUTOSTART_DIR"; then
    echo "error: failed to create autostart directory: $AUTOSTART_DIR" >&2
    exit 1
  fi
else
  if ! rm -f "$AUTOSTART_DEST"; then
    echo "error: failed to remove existing autostart entry: $AUTOSTART_DEST" >&2
    exit 1
  fi
fi
if ! install -d -m 755 "$BIN_DIR" "$DESKTOP_DIR" "$LIB_DIR"; then
  echo "error: failed to create install directories under $HOME/.local" >&2
  exit 1
fi

# Stage copies first so a failed copy does not wipe an existing working install.
staging_cli="$LIB_DIR/.ayaneo-toolkit.new.$$"
staging_app="$LIB_DIR/.ayaneo-air1s-toolkit.new.$$"
cleanup_staging() { rm -rf "$staging_cli" "$staging_app"; }
trap cleanup_staging EXIT
rm -rf "$staging_cli" "$staging_app"
if ! install -d -m 755 "$staging_cli" "$staging_app" ||
   ! cp -a "$CLI_SRC_DIR/." "$staging_cli/" ||
   ! cp -a "$APP_SRC_DIR/." "$staging_app/"; then
  echo "error: failed to stage CLI/app files under $LIB_DIR; existing installation preserved" >&2
  exit 1
fi
if [[ ! -x "$staging_cli/$CLI_BIN_NAME" || ! -x "$staging_app/$APP_BIN_NAME" ]]; then
  echo "error: staged CLI/app executables missing or not executable; existing installation preserved" >&2
  exit 1
fi
rm -rf "$CLI_LIB_DIR" "$APP_LIB_DIR"
if ! mv "$staging_cli" "$CLI_LIB_DIR" || ! mv "$staging_app" "$APP_LIB_DIR"; then
  echo "error: failed to move staged CLI/app into place under $LIB_DIR" >&2
  exit 1
fi
trap - EXIT

rm -f "$CLI_DEST" "$APP_DEST"
ln -s "../lib/ayaneo-toolkit/$CLI_BIN_NAME" "$CLI_DEST"
ln -s "../lib/ayaneo-air1s-toolkit/$APP_BIN_NAME" "$APP_DEST"
if [[ ! -L "$CLI_DEST" || ! -x "$CLI_DEST" || ! -L "$APP_DEST" || ! -x "$APP_DEST" ]]; then
  echo "error: installed launcher verification failed for $CLI_DEST / $APP_DEST" >&2
  exit 1
fi

# Render Exec= with Desktop Entry quoting/escaping (spaces/quotes/backslash/$/backtick/percent).
escaped_exec="$(printf '%s' "$APP_EXEC" | sed -e 's/[\\"`$]/\\&/g' -e 's/%/%%/g')"
while IFS= read -r line || [[ -n "$line" ]]; do
  if [[ "$line" == "Exec=@APP_BIN@" ]]; then
    printf 'Exec="%s"\n' "$escaped_exec"
  else
    printf '%s\n' "$line"
  fi
done < "$SCRIPT_DIR/ayaneo-toolkit.desktop" > "$DESKTOP_DEST"
chmod 644 "$DESKTOP_DEST"

if [[ "$INSTALL_AUTOSTART" -eq 1 ]]; then
  autostart_tmp="$AUTOSTART_DEST.tmp.$$"
  if ! while IFS= read -r line || [[ -n "$line" ]]; do
    if [[ "$line" == "Exec=@APP_BIN@ --minimized" ]]; then
      printf 'Exec="%s" --minimized\n' "$escaped_exec"
    else
      printf '%s\n' "$line"
    fi
  done < "$SCRIPT_DIR/ayaneo-toolkit-autostart.desktop" > "$autostart_tmp"; then
    rm -f "$autostart_tmp"
    echo "error: failed to write autostart entry: $AUTOSTART_DEST" >&2
    exit 1
  fi
  if ! mv -f "$autostart_tmp" "$AUTOSTART_DEST" || ! chmod 644 "$AUTOSTART_DEST"; then
    rm -f "$autostart_tmp"
    echo "error: failed to install autostart entry: $AUTOSTART_DEST" >&2
    exit 1
  fi
  echo "Installed autostart entry: $AUTOSTART_DEST (starts minimized in tray with --minimized)"
else
  echo "Autostart disabled via AYANEO_TOOLKIT_NO_AUTOSTART=1; removed: $AUTOSTART_DEST"
fi

echo "Installed CLI launcher: $CLI_DEST -> $CLI_LIB_DIR/$CLI_BIN_NAME"
echo "Installed app launcher: $APP_DEST -> $APP_EXEC"
echo "Installed desktop entry: $DESKTOP_DEST"

# Install/enable the user background daemon automatically when the user systemd bus works.
# Existing state/config/autostart/unit are preserved; a pre-existing unit is only re-rendered
# with the same template when systemd is available, and left untouched otherwise.
SERVICE_SUMMARY="not installed (systemctl --user unavailable); run $SCRIPT_DIR/install-user-service.sh on the host desktop session"
if [[ "$SYSTEMCTL_USER_OK" -eq 1 ]]; then
  if AYANEO_TOOLKIT_CLI="$CLI_DEST" "$SCRIPT_DIR/install-user-service.sh"; then
    if [[ -f "$UNIT_DST" ]] && grep -q '^ExecStart=' "$UNIT_DST" &&
       systemctl --user is-enabled ayaneo-toolkitd.service >/dev/null 2>&1 &&
       systemctl --user is-active ayaneo-toolkitd.service >/dev/null 2>&1; then
      SERVICE_SUMMARY="enabled/active (ayaneo-toolkitd.service)"
    else
      echo "warning: user service installed but not verified enabled/active; check: systemctl --user status ayaneo-toolkitd.service" >&2
      SERVICE_SUMMARY="installed; status unverified (run systemctl --user status ayaneo-toolkitd.service)"
    fi
  else
    echo "warning: failed to install/enable user background service; run '$SCRIPT_DIR/install-user-service.sh' on the host to enforce Charge Limit" >&2
    SERVICE_SUMMARY="not installed (run $SCRIPT_DIR/install-user-service.sh on host)"
  fi
else
  echo "warning: systemctl --user unavailable; background service not installed. Run '$SCRIPT_DIR/install-user-service.sh' on the host desktop session to enforce Charge Limit." >&2
fi

echo
echo "Installation summary:"
echo "  CLI: $CLI_DEST -> $CLI_LIB_DIR/$CLI_BIN_NAME"
echo "  App: $APP_DEST -> $APP_EXEC"
echo "  Desktop entry: $DESKTOP_DEST"
if [[ "$INSTALL_AUTOSTART" -eq 1 ]]; then
  echo "  Autostart: $AUTOSTART_DEST (starts minimized in tray with --minimized)"
else
  echo "  Autostart: disabled/removed"
fi
echo "  Background service: $SERVICE_SUMMARY"
echo

if [[ ! -e /etc/tmpfiles.d/70-ayaneo-toolkit.conf ]]; then
  echo "Separate sudo step for shared lock directory/files (NOT run automatically; required for writes):"
  echo "  sudo install -m 644 '$SCRIPT_DIR/70-ayaneo-toolkit-tmpfiles.conf' /etc/tmpfiles.d/70-ayaneo-toolkit.conf"
  echo "  sudo systemd-tmpfiles --create /etc/tmpfiles.d/70-ayaneo-toolkit.conf"
  echo "  Creates /run/ayaneo-toolkit (0770 root:wheel) and charge.lock/led.lock/daemon.lock (0660 root:wheel); recreated at boot; without it CLI/app/daemon lock operations fail with a clear missing lock-directory error."
  echo
else
  echo "tmpfiles config already present: /etc/tmpfiles.d/70-ayaneo-toolkit.conf"
fi

if [[ ! -e /etc/udev/rules.d/70-ayaneo-toolkit.rules ]]; then
  echo "Separate sudo step for charge_behaviour access (NOT run automatically):"
  echo "  sudo install -m 644 '$SCRIPT_DIR/70-ayaneo-toolkit.rules' /etc/udev/rules.d/70-ayaneo-toolkit.rules"
  echo "  sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=power_supply"
  echo
else
  echo "charge udev rule already present: /etc/udev/rules.d/70-ayaneo-toolkit.rules"
fi

if [[ ! -e /etc/udev/rules.d/70-ayaneo-toolkit-led.rules ]]; then
  echo "Optional separate sudo step for LED suspend_mode access (NOT run automatically):"
  echo "  sudo install -m 644 '$SCRIPT_DIR/70-ayaneo-toolkit-led.rules' /etc/udev/rules.d/70-ayaneo-toolkit-led.rules"
  echo "  sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=leds"
  echo "Note: charge rule covers charge_behaviour (0660 root:wheel) only; LED rule covers suspend_mode (0660 root:wheel) only. LED brightness/multi_intensity are 0666 via Steam's LED udev rule. Without the LED rule, non-root suspend_mode writes return permission-denied (color/brightness unaffected)."
else
  echo "optional LED udev rule already present: /etc/udev/rules.d/70-ayaneo-toolkit-led.rules"
fi
echo
echo "Bypass Charging UI: active/user-controlled when Charge Limit OFF, locked when Charge Limit ON (charging limit wins / daemon auto-policy); charge-behaviour token control only — true bypass/battery effect unverified (lower-SoC validation deferred); no bypass-proven claim."
