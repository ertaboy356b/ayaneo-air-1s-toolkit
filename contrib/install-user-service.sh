#!/usr/bin/env bash
set -euo pipefail

# Device guard: fail closed before any unit/service modification. AYANEO_TOOLKIT_DMI_ROOT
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

CLI="${AYANEO_TOOLKIT_CLI:-$HOME/.local/bin/ayaneo-toolkit}"
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
UNIT_SRC="$SCRIPT_DIR/ayaneo-toolkitd.service"
UNIT_DIR="$HOME/.config/systemd/user"
UNIT_DST="$UNIT_DIR/ayaneo-toolkitd.service"

if [[ ! -x "$CLI" ]]; then
  echo "error: CLI not found or not executable: $CLI (publish/install the CLI first)" >&2
  exit 1
fi
if ! command -v systemctl >/dev/null 2>&1; then
  echo "error: systemctl not found" >&2
  exit 1
fi
if ! systemctl --user show-environment >/dev/null 2>&1; then
  echo "error: systemctl --user unavailable (no user systemd bus in this session); run on the host desktop session" >&2
  exit 1
fi

install -d -m 755 "$UNIT_DIR"

# Render ExecStart with systemd quoting/escaping (spaces, quotes, backslashes, % specifiers).
unit_cli="${CLI//\\/\\\\}"
unit_cli="${unit_cli//\"/\\\"}"
unit_cli="${unit_cli//%/%%}"
while IFS= read -r line || [[ -n "$line" ]]; do
  if [[ "$line" == "ExecStart=%h/.local/bin/ayaneo-toolkit daemon --interval 15" ]]; then
    printf 'ExecStart="%s" daemon --interval 15\n' "$unit_cli"
  else
    printf '%s\n' "$line"
  fi
done < "$UNIT_SRC" > "$UNIT_DST"
chmod 644 "$UNIT_DST"

systemctl --user daemon-reload
systemctl --user enable --now ayaneo-toolkitd.service
echo "Installed and started user service ayaneo-toolkitd.service ($UNIT_DST)"
echo "Check logs: journalctl --user -u ayaneo-toolkitd.service -f"
