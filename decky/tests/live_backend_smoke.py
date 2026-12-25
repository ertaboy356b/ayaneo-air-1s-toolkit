#!/usr/bin/env python3
"""Desktop-mode live smoke test for the Decky backend against the installed CLI.

Read-only by default. Use --write for the explicit safe hardware smoke
(LED color/brightness + manual charge when Charge Limit is OFF, restored to baseline).
No Game Mode, sudo, shell, raw EC, or kernel modules are used; all writes go
through the shared C# CLI via the real Decky Plugin methods.
"""
from __future__ import annotations

import argparse
import asyncio
import importlib.util
import json
import os
import pwd
import sys
import tempfile
import types
from pathlib import Path
from unittest.mock import patch

DECKY_DIR = Path(__file__).resolve().parents[1]
MAIN_PATH = DECKY_DIR / "main.py"
LED_DIR = Path("/sys/class/leds/ayaneo:rgb:joystick_rings")
CHARGE_BEHAVIOUR = Path("/sys/class/power_supply/BAT0/charge_behaviour")


class SmokeFailure(Exception):
    pass


def check(condition: bool, message: str) -> None:
    if condition:
        print(f"[PASS] {message}")
    else:
        print(f"[FAIL] {message}")
        raise SmokeFailure(message)


def load_backend(owner_home: Path):
    stub = types.ModuleType("decky")
    stub.DECKY_USER_HOME = str(owner_home)
    stub.DECKY_USER = pwd.getpwuid(os.getuid()).pw_name
    stub.DECKY_PLUGIN_DIR = str(DECKY_DIR)
    stub.logger = types.SimpleNamespace(
        info=lambda *a, **k: None,
        warning=lambda *a, **k: None,
        error=lambda *a, **k: None,
        debug=lambda *a, **k: None,
    )
    sys.modules["decky"] = stub
    spec = importlib.util.spec_from_file_location("ayaneo_decky_live_main", MAIN_PATH)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def read_text(path: Path) -> str:
    return path.read_text(encoding="utf-8").strip()


async def read_only_checks(backend, cli_path: Path, xdg: Path, owner_home: Path) -> None:
    plugin = backend.Plugin(backend.CliClient(cli_path, xdg, timeout=5.0, owner_home=owner_home))
    for method_name in ("get_status", "get_charge_status", "get_led_status", "get_limit_status"):
        result = await getattr(plugin, method_name)()
        check(result["success"] is True, f"{method_name} succeeds without cli-not-found")
        check(isinstance(result["data"], dict) and result["data"].get("schemaVersion") == 1,
              f"{method_name} returns parsed schemaVersion 1 JSON")
        check(result["error"] is None, f"{method_name} has no error")
        check(result["data"].get("command", "").split(" ")[0] in ("status", "charge", "led", "limit"),
              f"{method_name} command payload parsed")

    # Structured validation errors happen before CLI/sysfs writes.
    invalid_color = await plugin.apply_led(True, 10, "#12")
    check(invalid_color["success"] is False and invalid_color["error"]["code"] == "invalid-argument",
          "apply_led invalid hex returns structured invalid-argument error")
    invalid_limit = await plugin.apply_limit(True, 80, 80)
    check(invalid_limit["success"] is False and invalid_limit["error"]["code"] == "invalid-thresholds",
          "apply_limit invalid thresholds returns structured invalid-thresholds error")
    invalid_mode = await plugin.set_manual_charge("force-discharge")
    check(invalid_mode["success"] is False and invalid_mode["error"]["code"] == "invalid-argument",
          "set_manual_charge invalid mode returns structured invalid-argument error")

    missing = backend.Plugin(backend.CliClient(Path("/nonexistent/ayaneo-toolkit"), xdg, timeout=1.0, owner_home=owner_home))
    missing_result = await missing.get_status()
    check(missing_result["success"] is False and missing_result["error"]["code"] == "cli-not-found",
          "missing CLI maps to structured cli-not-found error")

    # Owner-home/XDG derivation using the stub decky.DECKY_USER_HOME.
    check(backend._owner_home() == owner_home, "owner home derives from decky.DECKY_USER_HOME")
    check(backend.default_cli_path() == owner_home / ".local/bin/ayaneo-toolkit",
          "default CLI path derives from owner home")
    check(backend.default_xdg_config_home() == owner_home / ".config",
          "default XDG config home derives from owner home")

    # Simulated root backend drop-privileges policy (no sudo; mocked subprocess.run).
    account = pwd.getpwuid(os.getuid())
    current_identity = backend._resolve_owner_identity(owner_home)
    check(current_identity is not None and current_identity.uid == account.pw_uid,
          "owner identity resolves non-root uid/gid/supplementary groups")
    root_plugin = backend.Plugin(backend.CliClient(cli_path, xdg, timeout=5.0, owner_home=owner_home))
    completed = types.SimpleNamespace(returncode=0, stdout='{"schemaVersion":1,"command":"status"}', stderr="")
    with patch.object(backend.os, "geteuid", return_value=0), \
         patch.object(backend.subprocess, "run", return_value=completed) as run_mock:
        result = await root_plugin.get_status()
    kwargs = run_mock.call_args.kwargs
    check(result["success"] is True and kwargs.get("user") == account.pw_uid and kwargs.get("group") == account.pw_gid,
          "root backend policy drops privileges to non-root owner uid/gid (mocked)")
    check(kwargs.get("extra_groups") == list(current_identity.supplementary_groups),
          "root backend policy passes owner supplementary groups (mocked)")


async def write_checks(backend, cli_path: Path, xdg: Path, owner_home: Path) -> None:
    # Refuse to touch hardware unless the current host is at the expected baseline.
    check(read_text(CHARGE_BEHAVIOUR) == "[auto] inhibit-charge", "write smoke baseline charge is [auto]")
    check(read_text(LED_DIR / "brightness") == "0", "write smoke baseline LED brightness is 0")
    check(read_text(LED_DIR / "multi_intensity") == "0 0 0", "write smoke baseline LED color is 0 0 0")
    check(read_text(LED_DIR / "suspend_mode") == "[oem] keep off", "write smoke baseline suspend_mode is oem")
    owner_config_limit = owner_home / ".config/ayaneo-toolkit/limit-state.json"
    if owner_config_limit.exists():
        check(not json.loads(owner_config_limit.read_text(encoding="utf-8")).get("enabled", False),
              "owner Charge Limit state is disabled")

    client = backend.CliClient(cli_path, xdg, timeout=5.0, owner_home=owner_home)
    plugin = backend.Plugin(client)
    try:
        led = await plugin.apply_led(True, 128, "#112233", None)
        check(led["success"] is True, "apply_led #112233 on/brightness 128 succeeds")
        check(read_text(LED_DIR / "brightness") == "128", "sysfs LED brightness readback is 128")
        check(read_text(LED_DIR / "multi_intensity") == "17 34 51", "sysfs LED color readback is 17 34 51")
        check(read_text(LED_DIR / "suspend_mode") == "[oem] keep off", "suspend_mode remains oem")
        led_state_path = xdg / "ayaneo-toolkit/led-state.json"
        led_state = json.loads(led_state_path.read_text(encoding="utf-8"))
        check(led_state["brightness"] == 128 and
              led_state["color"] == {"red": 17, "green": 34, "blue": 51},
              "temp XDG led-state.json persisted brightness/color")
        readback = await plugin.get_led_status()
        check(readback["success"] is True, "get_led_status succeeds after write")

        before_sysfs = (read_text(LED_DIR / "brightness"), read_text(LED_DIR / "multi_intensity"))
        before_state = led_state_path.read_bytes()
        invalid = await plugin.apply_led(True, 128, "#12", None)
        check(invalid["success"] is False and invalid["error"]["code"] == "invalid-argument",
              "invalid hex through apply_led returns invalid-argument")
        check((read_text(LED_DIR / "brightness"), read_text(LED_DIR / "multi_intensity")) == before_sysfs,
              "invalid hex leaves sysfs LED unchanged")
        check(led_state_path.read_bytes() == before_state, "invalid hex leaves led-state unchanged")

        off = await plugin.apply_led(False, 0, "#000000", None)
        check(off["success"] is True, "apply_led off/color 0 0 0 succeeds")
        check(read_text(LED_DIR / "brightness") == "0" and read_text(LED_DIR / "multi_intensity") == "0 0 0",
              "sysfs LED restored to brightness 0 / 0 0 0")
        clear_led = client.run(["led", "clear"])
        check(clear_led.get("schemaVersion") == 1 and not led_state_path.exists(),
              "led clear removes temp state without hardware write")

        # Manual charge writes only when Charge Limit is OFF (baseline check above).
        inhibit = await plugin.set_manual_charge("inhibit-charge")
        check(inhibit["success"] is True, "set_manual_charge inhibit-charge succeeds when limit OFF")
        check(read_text(CHARGE_BEHAVIOUR) == "auto [inhibit-charge]", "sysfs charge readback inhibit-charge")
        state_path = xdg / "ayaneo-toolkit/state.json"
        check(json.loads(state_path.read_text(encoding="utf-8"))["desiredChargeMode"] == "inhibit-charge",
              "temp XDG state.json persisted inhibit-charge")

        auto = await plugin.set_manual_charge("auto")
        check(auto["success"] is True, "set_manual_charge auto succeeds")
        check(read_text(CHARGE_BEHAVIOUR) == "[auto] inhibit-charge", "sysfs charge readback auto")
        check(json.loads(state_path.read_text(encoding="utf-8"))["desiredChargeMode"] == "auto",
              "temp XDG state.json persisted auto")
        clear_charge = client.run(["charge", "clear"])
        check(clear_charge.get("schemaVersion") == 1 and not state_path.exists(),
              "charge clear removes temp state without hardware write")
    finally:
        # Always restore hardware baseline and clear temp state.
        cleanup_commands = [
            ["limit", "disable"], ["limit", "clear"], ["led", "clear"], ["charge", "clear"],
            ["charge", "set", "auto"], ["led", "set", "--off"], ["led", "set", "--color", "0 0 0"],
            ["charge", "clear"], ["led", "clear"],
        ]
        for args in cleanup_commands:
            try:
                client.run(args)
            except Exception as exc:  # pragma: no cover - cleanup diagnostics
                print(f"[WARN] cleanup command failed: {' '.join(args)}: {exc}")
        check(read_text(CHARGE_BEHAVIOUR) == "[auto] inhibit-charge", "cleanup restored charge [auto]")
        check(read_text(LED_DIR / "brightness") == "0" and
              read_text(LED_DIR / "multi_intensity") == "0 0 0" and
              read_text(LED_DIR / "suspend_mode") == "[oem] keep off",
              "cleanup restored LED 0 / 0 0 0 / [oem] keep off")
        state_dir = xdg / "ayaneo-toolkit"
        check(not state_dir.exists() or not any(state_dir.iterdir()),
              "temp XDG state directory cleared")


async def run(args) -> int:
    owner = pwd.getpwuid(os.getuid())
    owner_home = Path(os.environ.get("AYANEO_TOOLKIT_HOME") or owner.pw_dir)
    backend = load_backend(owner_home)
    cli_path = Path(args.cli) if args.cli else backend.default_cli_path()
    check(cli_path.is_absolute() and cli_path.is_file() and os.access(cli_path, os.X_OK),
          f"CLI is executable: {cli_path}")
    with tempfile.TemporaryDirectory(prefix="ayaneo-decky-smoke-") as tmp:
        xdg = Path(tmp) / "xdg-config"
        print(f"mode={'write' if args.write else 'read-only'} owner_home={owner_home} cli={cli_path} temp_xdg={xdg}")
        await read_only_checks(backend, cli_path, xdg, owner_home)
        if args.write:
            await write_checks(backend, cli_path, xdg, owner_home)
        else:
            check(not (xdg / "ayaneo-toolkit").exists(), "read-only mode created no state")
    print("SMOKE PASS")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true",
                        help="run approved writable LED/manual-charge smoke and restore baseline")
    parser.add_argument("--cli", help="absolute CLI executable path override (e.g. freshly published CLI)")
    args = parser.parse_args()
    try:
        return asyncio.run(run(args))
    except SmokeFailure:
        print("SMOKE FAIL")
        return 1
    except Exception as exc:
        print(f"[FAIL] unexpected error: {type(exc).__name__}: {exc}")
        print("SMOKE FAIL")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
