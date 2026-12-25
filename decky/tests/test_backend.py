import importlib.util
import json
import os
import stat
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

DECKY_DIR = Path(__file__).resolve().parents[1]
MAIN_PATH = DECKY_DIR / "main.py"
spec = importlib.util.spec_from_file_location("ayaneo_decky_main", MAIN_PATH)
backend = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = backend
spec.loader.exec_module(backend)

STATUS_OK = {
    "schemaVersion": 1,
    "command": "status",
    "device": {"supported": True, "productName": "AIR 1S", "sysVendor": "AYANEO", "boardName": "AIR 1S", "reason": None},
    "battery": {"capacity": 80, "status": "Charging", "acOnline": True, "chargeBehaviour": "auto"},
    "charge": {"available": True, "current": "auto", "advertised": ["auto", "inhibit-charge"], "supportsInhibitCharge": True},
    "led": {
        "available": True,
        "brightness": 0,
        "maxBrightness": 255,
        "multiIndex": ["red", "green", "blue"],
        "multiIntensity": [0, 0, 0],
        "suspendMode": {"current": "oem", "advertised": ["oem", "keep", "off"]},
    },
    "limit": {"managed": False, "enabled": False, "upperPercent": 80, "lowerPercent": 70, "error": None},
    "error": None,
}


class FakeCli:
    def __init__(self, root: Path):
        self.root = root
        self.root.mkdir(parents=True, exist_ok=True)
        self.log = root / "calls.jsonl"
        self.config = root / "responses.json"
        self.script = root / "ayaneo-toolkit"
        self.set_responses({})
        self.script.write_text(
            f"""#!/usr/bin/env python3
import json, os, sys, time
with open({str(self.log)!r}, "a", encoding="utf-8") as handle:
    handle.write(json.dumps({{"args": sys.argv[1:], "xdg": os.environ.get("XDG_CONFIG_HOME")}}) + "\\n")
with open({str(self.config)!r}, encoding="utf-8") as handle:
    cfg = json.load(handle)
args = sys.argv[1:]
key = " ".join(args)
responses = cfg.get("responses", {{}})
resp = responses.get(key) or responses.get(args[0] if args else "") or cfg.get("default")
if resp is None:
    resp = {{"returncode": 1, "json": {{"schemaVersion": 1, "error": "unexpected args: " + key}}}}
if resp.get("sleep"):
    time.sleep(resp["sleep"])
if "stdout_raw" in resp:
    sys.stdout.write(resp["stdout_raw"])
else:
    sys.stdout.write(json.dumps(resp.get("json", {{}})) + "\\n")
if resp.get("stderr"):
    sys.stderr.write(resp["stderr"])
sys.exit(resp.get("returncode", 0))
""",
            encoding="utf-8",
        )
        self.script.chmod(self.script.stat().st_mode | stat.S_IXUSR)

    def set_responses(self, responses, default=None):
        payload = {"responses": responses}
        if default is not None:
            payload["default"] = default
        self.config.write_text(json.dumps(payload), encoding="utf-8")

    def calls(self):
        if not self.log.exists():
            return []
        return [json.loads(line) for line in self.log.read_text(encoding="utf-8").splitlines() if line.strip()]


class BackendTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.xdg = self.root / "xdg-config"
        self.fake = FakeCli(self.root)
        self.fake.set_responses({"status": {"json": STATUS_OK}})
        self.client = backend.CliClient(self.fake.script, self.xdg, timeout=1.0)
        self.plugin = backend.Plugin(self.client)

    async def asyncTearDown(self):
        self._tmp.cleanup()

    async def test_status_parses_schema_v1_json_and_passes_xdg(self):
        self.fake.set_responses({"status": {"json": STATUS_OK}})

        result = await self.plugin.get_status()

        self.assertTrue(result["success"])
        self.assertEqual(result["data"], STATUS_OK)
        self.assertIsNone(result["error"])
        calls = self.fake.calls()
        self.assertEqual(calls, [{"args": ["status"], "xdg": str(self.xdg)}])

    async def test_led_suspend_mode_allowlist_and_command_building(self):
        self.fake.set_responses({
            "led set --off --color 1 2 3 --suspend-mode off": {"json": {"schemaVersion": 1, "command": "led set", "result": {"success": True}}},
            "led set --on --brightness 50 --color 1 2 3 --suspend-mode oem": {"json": {"schemaVersion": 1, "command": "led set", "result": {"success": True}}},
            "led set --on --color 1 2 3 --suspend-mode keep": {"json": {"schemaVersion": 1, "command": "led set", "result": {"success": True}}},
        })
        self.assertTrue((await self.plugin.apply_led(False, 0, "#010203", "off"))["success"])
        self.assertTrue((await self.plugin.apply_led(True, 50, "#010203", "oem"))["success"])
        self.assertTrue((await self.plugin.apply_led(True, 0, "#010203", "keep"))["success"])
        for bad in ("auto; touch /tmp/x", "on", "OFF", 1):
            rejected = await self.plugin.apply_led(True, 50, "#010203", bad)
            self.assertFalse(rejected["success"])
            self.assertEqual(rejected["error"]["code"], "invalid-argument")
        self.assertEqual([call["args"] for call in self.fake.calls()], [
            ["led", "set", "--off", "--color", "1 2 3", "--suspend-mode", "off"],
            ["led", "set", "--on", "--brightness", "50", "--color", "1 2 3", "--suspend-mode", "oem"],
            ["led", "set", "--on", "--color", "1 2 3", "--suspend-mode", "keep"],
        ])

    async def test_led_command_building_defaults_and_explicit_brightness(self):
        self.fake.set_responses({
            "led set --on --color 10 20 30": {"json": {"schemaVersion": 1, "command": "led set", "result": {"success": True}}},
            "led set --on --brightness 50 --color 1 2 3": {"json": {"schemaVersion": 1, "command": "led set", "result": {"success": True}}},
            "led set --off --color 1 2 3": {"json": {"schemaVersion": 1, "command": "led set", "result": {"success": True}}},
        })

        self.assertTrue((await self.plugin.apply_led(True, 0, "#0A141E"))["success"])
        self.assertTrue((await self.plugin.apply_led(True, 50, "#010203"))["success"])
        self.assertTrue((await self.plugin.apply_led(False, 50, "010203"))["success"])
        self.assertTrue((await self.plugin.apply_led(True, 0, "#FF0A141E"))["success"])
        self.assertTrue((await self.plugin.apply_led(True, 0, "  #0a141e  "))["success"])

        args = [call["args"] for call in self.fake.calls()]
        self.assertEqual(args, [
            ["led", "set", "--on", "--color", "10 20 30"],
            ["led", "set", "--on", "--brightness", "50", "--color", "1 2 3"],
            ["led", "set", "--off", "--color", "1 2 3"],
            ["led", "set", "--on", "--color", "10 20 30"],
            ["led", "set", "--on", "--color", "10 20 30"],
        ])
        self.assertTrue(all(call["xdg"] == str(self.xdg) for call in self.fake.calls()))

    async def test_invalid_inputs_rejected_without_cli_call_or_shell_injection(self):
        for call in (
            self.plugin.apply_led("yes", 10, "#010203"),
            self.plugin.apply_led(True, 256, "#010203"),
            self.plugin.apply_led(True, 10, "#010203; touch /tmp/pwned"),
            self.plugin.apply_led(True, 10, "#12345"),
            self.plugin.apply_led(True, 10, "#GGGGGG"),
            self.plugin.apply_led(True, 10, "red"),
            self.plugin.apply_led(True, 10, 123),
            self.plugin.apply_limit("yes", 80, 70),
            self.plugin.apply_limit(True, True, 70),
        ):
            result = await call
            self.assertFalse(result["success"])
            self.assertEqual(result["error"]["code"], "invalid-argument")
        self.assertEqual(self.fake.calls(), [])
        source = MAIN_PATH.read_text(encoding="utf-8")
        self.assertNotIn("shell=True", source)
        self.assertNotIn("/sys/", source)

        injected = await self.plugin.set_manual_charge("auto; touch /tmp/pwned")
        self.assertFalse(injected["success"])
        self.assertEqual(injected["error"]["code"], "invalid-argument")
        self.assertEqual(self.fake.calls(), [])

    async def test_manual_charge_allowed_when_limit_off_and_allowlisted(self):
        self.fake.set_responses({
            "charge set inhibit-charge": {"json": {"schemaVersion": 1, "command": "charge set", "result": {"success": True}}},
            "charge set auto": {"json": {"schemaVersion": 1, "command": "charge set", "result": {"success": True}}},
        })
        inhibit = await self.plugin.set_manual_charge("inhibit-charge")
        auto = await self.plugin.set_manual_charge("auto")
        self.assertTrue(inhibit["success"])
        self.assertTrue(auto["success"])
        self.assertEqual([call["args"] for call in self.fake.calls()], [
            ["charge", "set", "inhibit-charge"],
            ["charge", "set", "auto"],
        ])
        rejected = await self.plugin.set_manual_charge("force-discharge")
        self.assertFalse(rejected["success"])
        self.assertEqual(rejected["error"]["code"], "invalid-argument")
        self.assertEqual(len(self.fake.calls()), 2)

    async def test_limit_managed_lock_maps_error_and_status_exposes_managed(self):
        managed_status = json.loads(json.dumps(STATUS_OK))
        managed_status["limit"] = {"managed": True, "enabled": True, "upperPercent": 80, "lowerPercent": 70, "error": None}
        self.fake.set_responses({
            "status": {"json": managed_status},
            "charge set inhibit-charge": {
                "returncode": 2,
                "stderr": "managed by charging limit\n",
                "json": {
                    "schemaVersion": 1,
                    "command": "charge set",
                    "errorCode": "managed-by-charging-limit",
                    "error": "charge behaviour is managed by the active charging limit; disable the charging limit first",
                },
            },
        })
        status = await self.plugin.get_status()
        self.assertTrue(status["success"])
        self.assertTrue(status["data"]["limit"]["managed"])

        result = await self.plugin.set_manual_charge("inhibit-charge")
        self.assertFalse(result["success"])
        self.assertEqual(result["error"]["code"], "managed-by-charging-limit")
        self.assertEqual(result["error"]["exitCode"], 2)
        self.assertIn("disable the charging limit first", result["error"]["message"])

    async def test_limit_enable_and_disable_order_builds_expected_args(self):
        self.fake.set_responses({
            "limit enable --upper 80 --lower 70": {"json": {"schemaVersion": 1, "command": "limit enable", "result": {"success": True}}},
            "limit disable": {"json": {"schemaVersion": 1, "command": "limit disable", "result": {"success": True}}},
            "limit set --upper 75 --lower 70": {"json": {"schemaVersion": 1, "command": "limit set", "result": {"success": True}}},
        })

        self.assertTrue((await self.plugin.apply_limit(True, 80, 70))["success"])
        self.assertTrue((await self.plugin.apply_limit(False, 75, 70))["success"])

        args = [call["args"] for call in self.fake.calls()]
        self.assertEqual(args, [
            ["limit", "enable", "--upper", "80", "--lower", "70"],
            ["limit", "disable"],
            ["limit", "set", "--upper", "75", "--lower", "70"],
        ])

    async def test_limit_custom_thresholds_preserve_upper_lower_order_and_values(self):
        self.fake.set_responses({
            "limit enable --upper 85 --lower 60": {"json": {"schemaVersion": 1, "command": "limit enable", "result": {"success": True, "applied": {"enabled": True, "upperPercent": 85, "lowerPercent": 60}}}},
            "limit disable": {"json": {"schemaVersion": 1, "command": "limit disable", "result": {"success": True}}},
            "limit set --upper 75 --lower 65": {"json": {"schemaVersion": 1, "command": "limit set", "result": {"success": True, "applied": {"enabled": False, "upperPercent": 75, "lowerPercent": 65}}}},
        })

        enabled = await self.plugin.apply_limit(True, 85, 60)
        self.assertTrue(enabled["success"])
        self.assertEqual(enabled["data"]["result"]["applied"]["upperPercent"], 85)
        self.assertEqual(enabled["data"]["result"]["applied"]["lowerPercent"], 60)
        disabled = await self.plugin.apply_limit(False, 75, 65)
        self.assertTrue(disabled["success"])
        self.assertEqual(disabled["data"]["result"]["applied"]["upperPercent"], 75)
        self.assertEqual(disabled["data"]["result"]["applied"]["lowerPercent"], 65)

        args = [call["args"] for call in self.fake.calls()]
        self.assertEqual(args, [
            ["limit", "enable", "--upper", "85", "--lower", "60"],
            ["limit", "disable"],
            ["limit", "set", "--upper", "75", "--lower", "65"],
        ])

    async def test_limit_disable_failure_stops_before_set_and_maps_invalid_thresholds(self):
        self.fake.set_responses({
            "limit disable": {
                "returncode": 3,
                "json": {"schemaVersion": 1, "command": "limit disable", "errorCode": "persistence-failed", "error": "failed to save"},
            },
            "limit enable --upper 80 --lower 70": {
                "returncode": 2,
                "json": {"schemaVersion": 1, "command": "limit enable", "errorCode": "invalid-thresholds", "error": "lower must be at least 5 below upper"},
            },
        })
        failed = await self.plugin.apply_limit(False, 75, 70)
        self.assertFalse(failed["success"])
        self.assertEqual(failed["error"]["code"], "persistence-failed")
        self.assertEqual([call["args"] for call in self.fake.calls()], [["limit", "disable"]])

        self.fake.log.unlink()
        invalid = await self.plugin.apply_limit(True, 80, 70)
        self.assertFalse(invalid["success"])
        self.assertEqual(invalid["error"]["code"], "invalid-thresholds")
        self.assertEqual(invalid["error"]["exitCode"], 2)

    async def test_error_mapping_missing_cli_timeout_malformed_json_and_schema(self):
        self.fake.set_responses({
            "status": {"returncode": 1, "json": {"schemaVersion": 1, "command": "status", "error": "bad usage"}},
        })
        usage = await self.plugin.get_status()
        self.assertEqual(usage["error"]["code"], "usage-error")
        self.assertEqual(usage["error"]["exitCode"], 1)

        self.fake.set_responses({
            "status": {"returncode": 2, "json": {"schemaVersion": 1, "command": "status", "error": "refused"}},
        })
        refused = await self.plugin.get_status()
        self.assertEqual(refused["error"]["code"], "refused")

        self.fake.set_responses({"status": {"returncode": 0, "stdout_raw": "{not json\n"}})
        malformed = await self.plugin.get_status()
        self.assertEqual(malformed["error"]["code"], "invalid-response")

        self.fake.set_responses({"status": {"returncode": 0, "json": {"schemaVersion": 2}}})
        schema = await self.plugin.get_status()
        self.assertEqual(schema["error"]["code"], "unsupported-schema")

        self.fake.set_responses({"status": {"sleep": 2, "returncode": 0, "json": STATUS_OK}})
        slow_client = backend.CliClient(self.fake.script, self.xdg, timeout=0.2)
        timed_out = await backend.Plugin(slow_client).get_status()
        self.assertEqual(timed_out["error"]["code"], "timeout")

        missing_client = backend.CliClient(self.root / "does-not-exist", self.xdg)
        missing = await backend.Plugin(missing_client).get_status()
        self.assertEqual(missing["error"]["code"], "cli-not-found")
        self.assertIsNone(missing["error"]["exitCode"])

    async def test_default_paths_derive_from_owner_home_and_xdg_override(self):
        owner_home = self.root / "owner home"
        bin_dir = owner_home / ".local/bin"
        bin_dir.mkdir(parents=True)
        owner_fake = FakeCli(self.root / "owner-fake")
        owner_fake.set_responses({"status": {"json": STATUS_OK}})
        # Put the fake CLI at the owner-derived default path.
        owner_script = owner_fake.script.read_text(encoding="utf-8")
        owner_fake.script.chmod(0o644)
        owner_fake.script.unlink()
        owner_cli = bin_dir / "ayaneo-toolkit"
        owner_cli.write_text(owner_script
                             .replace(str(owner_fake.log), str(self.root / "owner-calls.jsonl"))
                             .replace(str(owner_fake.config), str(self.root / "owner-responses.json")), encoding="utf-8")
        owner_cli.chmod(0o755)
        (self.root / "owner-responses.json").write_text(json.dumps({"responses": {"status": {"json": STATUS_OK}}}), encoding="utf-8")

        env = {k: v for k, v in os.environ.items() if not k.startswith("AYANEO_TOOLKIT_") and k not in ("DECKY_USER", "SUDO_USER")}
        env.update({"AYANEO_TOOLKIT_HOME": str(owner_home)})
        with patch.dict(os.environ, env, clear=True):
            default_plugin = backend.Plugin()
            result = await default_plugin.get_status()
        self.assertTrue(result["success"])
        calls = [json.loads(line) for line in (self.root / "owner-calls.jsonl").read_text(encoding="utf-8").splitlines()]
        self.assertEqual(calls[0]["xdg"], str(owner_home / ".config"))

        override_xdg = self.root / "override-xdg"
        with patch.dict(os.environ, {
            "AYANEO_TOOLKIT_HOME": str(owner_home),
            "AYANEO_TOOLKIT_XDG_CONFIG_HOME": str(override_xdg),
        }, clear=False):
            self.assertEqual(backend.default_xdg_config_home(), override_xdg)
            self.assertEqual(backend.default_cli_path(), owner_cli)

    async def test_read_only_status_commands_and_plugin_has_no_sysfs_writes(self):
        self.fake.set_responses({
            "charge status": {"json": {"schemaVersion": 1, "command": "charge status"}},
            "led status": {"json": {"schemaVersion": 1, "command": "led status"}},
            "limit status": {"json": {"schemaVersion": 1, "command": "limit status"}},
        })
        self.assertTrue((await self.plugin.get_charge_status())["success"])
        self.assertTrue((await self.plugin.get_led_status())["success"])
        self.assertTrue((await self.plugin.get_limit_status())["success"])
        self.assertEqual([call["args"] for call in self.fake.calls()], [
            ["charge", "status"],
            ["led", "status"],
            ["limit", "status"],
        ])

    async def test_limit_threshold_validation_rejects_bounds_gap_and_types_before_cli(self):
        self.fake.set_responses({
            "limit enable --upper 80 --lower 75": {"json": {"schemaVersion": 1, "command": "limit enable", "result": {"success": True}}},
        })
        invalid_cases = [
            (True, 0, 70),
            (True, 101, 70),
            (True, 80, 0),
            (True, 80, 101),
            (True, 80, 80),
            (True, 70, 80),
            (True, 80, 76),
            (False, 80, 76),
        ]
        for enabled, upper, lower in invalid_cases:
            result = await self.plugin.apply_limit(enabled, upper, lower)
            self.assertFalse(result["success"])
            self.assertEqual(result["error"]["code"], "invalid-thresholds")
        self.assertFalse((await self.plugin.apply_limit(True, True, 70))["success"])
        self.assertEqual(self.fake.calls(), [])

        valid = await self.plugin.apply_limit(True, 80, 75)
        self.assertTrue(valid["success"])
        self.assertEqual([call["args"] for call in self.fake.calls()], [["limit", "enable", "--upper", "80", "--lower", "75"]])

    async def test_owner_home_prefers_decky_user_home_and_rejects_relative_paths(self):
        decky_home = self.root / "decky-owner"
        env = {k: v for k, v in os.environ.items() if not k.startswith("AYANEO_TOOLKIT_") and k not in ("DECKY_USER", "SUDO_USER")}
        with patch.dict(os.environ, env, clear=True):
            with patch.object(backend.decky, "DECKY_USER_HOME", str(decky_home), create=True):
                self.assertEqual(backend._owner_home(), decky_home)
                self.assertEqual(backend.default_cli_path(), decky_home / ".local/bin/ayaneo-toolkit")
                self.assertEqual(backend.default_xdg_config_home(), decky_home / ".config")
                with patch.dict(os.environ, {"AYANEO_TOOLKIT_HOME": str(self.root / "explicit")}, clear=False):
                    self.assertEqual(backend._owner_home(), self.root / "explicit")
                with patch.object(backend.decky, "DECKY_USER_HOME", "relative/home", create=True):
                    self.assertEqual(backend._owner_home(), Path.home())

    def test_owner_identity_resolves_pwd_groups_for_root_drop(self):
        fake_account = type("Account", (), {
            "pw_name": "testuser",
            "pw_uid": 1000,
            "pw_gid": 1000,
            "pw_dir": str(self.root / "owner"),
        })()
        with patch.object(backend.pwd, "getpwnam", return_value=fake_account), \
             patch.object(backend.pwd, "getpwall", return_value=[fake_account]), \
             patch.object(backend.os, "getgrouplist", return_value=[1000, 10, 27]):
            identity = backend._resolve_owner_identity(Path(fake_account.pw_dir))
        self.assertIsNotNone(identity)
        self.assertEqual(identity.user, "testuser")
        self.assertEqual(identity.uid, 1000)
        self.assertEqual(identity.gid, 1000)
        self.assertEqual(identity.supplementary_groups, (10, 27))

    async def test_root_backend_drops_privileges_to_owner_identity(self):
        identity = backend.OwnerIdentity("testuser", 1000, 1000, (10,), self.root / "owner")
        with patch.object(self.client, "_owner_identity", identity), \
             patch.object(backend.os, "geteuid", return_value=0), \
             patch.object(backend.subprocess, "run") as run_mock:
            run_mock.return_value = subprocess.CompletedProcess(
                [str(self.fake.script), "status"], 0, json.dumps(STATUS_OK), ""
            )
            result = await self.plugin.get_status()
        self.assertTrue(result["success"])
        kwargs = run_mock.call_args.kwargs
        self.assertEqual(kwargs["user"], 1000)
        self.assertEqual(kwargs["group"], 1000)
        self.assertEqual(kwargs["extra_groups"], [10])
        self.assertEqual(kwargs["env"]["HOME"], str(self.client.owner_home))
        self.assertEqual(kwargs["env"]["XDG_CONFIG_HOME"], str(self.xdg))

        with patch.object(self.client, "_owner_identity", None), \
             patch.object(backend.os, "geteuid", return_value=0):
            unresolved = await self.plugin.get_status()
        self.assertFalse(unresolved["success"])
        self.assertEqual(unresolved["error"]["code"], "owner-identity-unresolved")

        with patch.object(backend.os, "geteuid", return_value=1000):
            non_root = await self.plugin.get_status()
        self.assertTrue(non_root["success"])


if __name__ == "__main__":
    unittest.main()
