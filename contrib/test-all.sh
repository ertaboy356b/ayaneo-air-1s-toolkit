#!/usr/bin/env bash
# Automated verification suite for Ayaneo Air 1S Toolkit.
# Read-only by default; pass --write to include explicit safe hardware smoke
# (LED color/brightness + manual charge with temp XDG and baseline restore).
# Run as the host owner in Desktop Mode; no sudo/Game Mode/raw EC is used.
set -euo pipefail

ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
WRITE=0
SKIP_SMOKE=0
for arg in "$@"; do
  case "$arg" in
    --write) WRITE=1 ;;
    --skip-smoke) SKIP_SMOKE=1 ;;
    -h|--help)
      echo "Usage: contrib/test-all.sh [--write] [--skip-smoke]"
      echo "  --write       include explicit safe LED/manual-charge smoke (temp XDG + baseline restore)"
      echo "  --skip-smoke  run all automated tests except the Desktop-mode Decky live smoke"
      exit 0
      ;;
    *) echo "Unknown option: $arg" >&2; exit 2 ;;
  esac
done

cd "$ROOT"
if [[ -z "${DOTNET:-}" ]]; then
  if command -v dotnet >/dev/null 2>&1; then
    DOTNET="$(command -v dotnet)"
  elif [[ -n "${HOME:-}" && -x "$HOME/.dotnet/dotnet" ]]; then
    DOTNET="$HOME/.dotnet/dotnet"
  else
    echo "dotnet SDK not found; set DOTNET=/path/to/dotnet" >&2
    exit 1
  fi
fi
NPM="${NPM:-npm}"
if ! command -v "$NPM" >/dev/null 2>&1 && ! [[ -x "$NPM" ]]; then
  echo "npm not found; ensure Node.js/npm is on PATH or set NPM=/path/to/npm" >&2
  exit 1
fi
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT="${DOTNET_SYSTEM_GLOBALIZATION_INVARIANT:-1}"

TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/ayaneo-test-all.XXXXXX")"
trap 'rm -rf "$TMP_DIR"' EXIT

echo "== dotnet restore/build/test =="
"$DOTNET" restore --nologo -v minimal
"$DOTNET" build --no-restore --nologo -v minimal
"$DOTNET" test --no-build --nologo -v minimal

echo "== CLI/App self-contained publish check =="
"$DOTNET" publish src/AyaneoAir1SToolkit.Cli/AyaneoAir1SToolkit.Cli.csproj -c Release -r linux-x64 --self-contained true -o "$TMP_DIR/publish/cli" --nologo -v minimal >/dev/null
"$DOTNET" publish src/AyaneoAir1SToolkit.App/AyaneoAir1SToolkit.App.csproj -c Release -r linux-x64 --self-contained true -o "$TMP_DIR/publish/app" --nologo -v minimal >/dev/null
[[ -x "$TMP_DIR/publish/cli/ayaneo-toolkit" ]] || { echo "published CLI apphost missing" >&2; exit 1; }
[[ -x "$TMP_DIR/publish/app/AyaneoAir1SToolkit.App" ]] || { echo "published App apphost missing" >&2; exit 1; }
echo "publish_ok: cli_files=$(find "$TMP_DIR/publish/cli" -type f | wc -l) app_files=$(find "$TMP_DIR/publish/app" -type f | wc -l)"

echo "== contrib shell syntax =="
for script in contrib/*.sh; do
  bash -n "$script"
done
echo "bash_n_ok"

echo "== udev rule syntax =="
if command -v udevadm >/dev/null 2>&1; then
  for rule in contrib/70-ayaneo-toolkit.rules contrib/70-ayaneo-toolkit-led.rules; do
    udevadm verify "$rule"
  done
else
  echo "udevadm not available; skipped udev verify (run on host to include)"
fi

echo "== Decky frontend/backend tests + build =="
(
  cd decky
  "$NPM" ci --no-audit --no-fund
  "$NPM" run typecheck
  "$NPM" run test:frontend
  "$NPM" run test:backend
  "$NPM" run build
)
if command -v git >/dev/null 2>&1 && git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  if ! git diff --quiet -- decky/dist/index.js; then
    echo "decky/dist/index.js changed after build; commit rebuilt dist" >&2
    exit 1
  fi
fi

echo "== Desktop-mode Decky backend live smoke (freshly published temp CLI) =="
SMOKE_CLI="$TMP_DIR/publish/cli/ayaneo-toolkit"
if [[ "$SKIP_SMOKE" -eq 1 ]]; then
  echo "live smoke skipped (--skip-smoke)"
elif [[ "$WRITE" -eq 1 ]]; then
  PYTHONDONTWRITEBYTECODE=1 python3 decky/tests/live_backend_smoke.py --cli "$SMOKE_CLI" --write
else
  PYTHONDONTWRITEBYTECODE=1 python3 decky/tests/live_backend_smoke.py --cli "$SMOKE_CLI"
fi

echo "ALL TESTS PASS"
