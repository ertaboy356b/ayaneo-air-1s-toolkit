import asyncio
import json
import logging
import os
import pwd
import string
import subprocess
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Optional

try:
    import decky
except ImportError:
    class _DeckyFallback:
        DECKY_PLUGIN_DIR = os.path.dirname(os.path.abspath(__file__))
        logger = logging.getLogger("ayaneo-toolkit-decky")
    decky = _DeckyFallback()

SCHEMA_VERSION = 1
MANUAL_MODES = ("auto", "inhibit-charge")
CLI_TIMEOUT_SECONDS = 10.0


class CliError(Exception):
    def __init__(self, code: str, message: str, exit_code: Optional[int] = None):
        super().__init__(message)
        self.code = code
        self.message = message
        self.exit_code = exit_code


def _parse_color_hex(value: Any) -> Optional[tuple[int, int, int]]:
    if not isinstance(value, str):
        return None
    text = value.strip()
    if text.startswith("#"):
        text = text[1:]
    if len(text) == 8:
        text = text[2:]  # #AARRGGBB: ignore alpha
    if len(text) != 6 or any(ch not in string.hexdigits for ch in text):
        return None
    return int(text[0:2], 16), int(text[2:4], 16), int(text[4:6], 16)


def _absolute_path(value: Any) -> Optional[Path]:
    if isinstance(value, Path):
        return value if value.is_absolute() else None
    if isinstance(value, str) and os.path.isabs(value):
        return Path(value)
    return None


def _owner_home() -> Path:
    configured_home = _absolute_path(os.environ.get("AYANEO_TOOLKIT_HOME"))
    if configured_home is not None:
        return configured_home
    decky_home = _absolute_path(getattr(decky, "DECKY_USER_HOME", None))
    if decky_home is not None:
        return decky_home
    user = (
        os.environ.get("AYANEO_TOOLKIT_USER")
        or getattr(decky, "DECKY_USER", None)
        or os.environ.get("DECKY_USER")
        or os.environ.get("SUDO_USER")
    )
    if isinstance(user, str) and user:
        try:
            account = pwd.getpwnam(user)
            if account.pw_uid > 0:
                return Path(account.pw_dir)
        except KeyError:
            pass
    return Path.home()


def default_cli_path() -> Path:
    override = os.environ.get("AYANEO_TOOLKIT_CLI")
    if override:
        return Path(override)
    return _owner_home() / ".local/bin/ayaneo-toolkit"


def default_xdg_config_home() -> Path:
    override = os.environ.get("AYANEO_TOOLKIT_XDG_CONFIG_HOME")
    if override:
        return Path(override)
    return _owner_home() / ".config"


@dataclass(frozen=True)
class OwnerIdentity:
    user: str
    uid: int
    gid: int
    supplementary_groups: tuple[int, ...]
    home: Path


def _non_root_account(name: Any) -> Optional[Any]:
    if not isinstance(name, str) or not name:
        return None
    try:
        account = pwd.getpwnam(name)
    except KeyError:
        return None
    return account if account.pw_uid > 0 else None


def _account_for_home(home: Path) -> Optional[Any]:
    target = os.path.realpath(str(home))
    for account in pwd.getpwall():
        if account.pw_uid > 0 and os.path.realpath(account.pw_dir) == target:
            return account
    return None


def _resolve_owner_identity(owner_home: Path) -> Optional[OwnerIdentity]:
    requested = (
        os.environ.get("AYANEO_TOOLKIT_USER")
        or getattr(decky, "DECKY_USER", None)
        or os.environ.get("DECKY_USER")
        or os.environ.get("SUDO_USER")
    )
    account = _non_root_account(requested)
    if account is None:
        account = _account_for_home(owner_home)
    if account is None:
        return None
    try:
        groups = os.getgrouplist(account.pw_name, account.pw_gid)
    except OSError:
        groups = [account.pw_gid]
    supplementary = tuple(dict.fromkeys(group for group in groups if group != account.pw_gid))
    return OwnerIdentity(
        account.pw_name,
        account.pw_uid,
        account.pw_gid,
        supplementary,
        Path(account.pw_dir),
    )


class CliClient:
    def __init__(
        self,
        cli_path: Optional[Path] = None,
        xdg_config_home: Optional[Path] = None,
        timeout: float = CLI_TIMEOUT_SECONDS,
        owner_home: Optional[Path] = None,
    ):
        self.owner_home = Path(owner_home) if owner_home is not None else _owner_home()
        if cli_path is not None:
            self.cli_path = Path(cli_path)
        else:
            override_cli = os.environ.get("AYANEO_TOOLKIT_CLI")
            self.cli_path = Path(override_cli) if override_cli else self.owner_home / ".local/bin/ayaneo-toolkit"
        if xdg_config_home is not None:
            self.xdg_config_home = Path(xdg_config_home)
        else:
            override_xdg = os.environ.get("AYANEO_TOOLKIT_XDG_CONFIG_HOME")
            self.xdg_config_home = Path(override_xdg) if override_xdg else self.owner_home / ".config"
        self.timeout = timeout
        self._owner_identity = _resolve_owner_identity(self.owner_home)

    def _environment(self) -> dict[str, str]:
        env = os.environ.copy()
        env["XDG_CONFIG_HOME"] = str(self.xdg_config_home)
        env["HOME"] = str(self.owner_home)
        return env

    def _execution_kwargs(self) -> dict[str, Any]:
        if os.geteuid() != 0:
            return {}
        identity = self._owner_identity
        if identity is None or identity.uid <= 0:
            raise CliError(
                "owner-identity-unresolved",
                "root Decky backend cannot resolve a non-root owner account; set AYANEO_TOOLKIT_HOME/DECKY_USER_HOME or AYANEO_TOOLKIT_USER/DECKY_USER",
            )
        return {
            "user": identity.uid,
            "group": identity.gid,
            "extra_groups": list(identity.supplementary_groups),
        }

    def run(self, args: list[str]) -> dict[str, Any]:
        if not isinstance(args, list) or not all(isinstance(arg, str) and "\x00" not in arg for arg in args):
            raise CliError("invalid-argument", "CLI arguments must be a list of strings")
        if not self.cli_path.is_absolute():
            raise CliError("cli-not-found", f"CLI path must be absolute: {self.cli_path}")
        if not self.cli_path.is_file():
            raise CliError("cli-not-found", f"CLI not found: {self.cli_path}")
        if not os.access(self.cli_path, os.X_OK):
            raise CliError("cli-not-executable", f"CLI is not executable: {self.cli_path}")
        if not self.xdg_config_home.is_absolute():
            raise CliError("cli-error", f"XDG_CONFIG_HOME must be absolute: {self.xdg_config_home}")
        if not self.owner_home.is_absolute():
            raise CliError("cli-error", f"owner home must be absolute: {self.owner_home}")
        execution_kwargs = self._execution_kwargs()
        try:
            completed = subprocess.run(
                [str(self.cli_path), *args],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                timeout=self.timeout,
                env=self._environment(),
                check=False,
                **execution_kwargs,
            )
        except subprocess.TimeoutExpired:
            raise CliError("timeout", f"CLI timed out after {self.timeout:g}s: {' '.join(args)}")
        except FileNotFoundError:
            raise CliError("cli-not-found", f"CLI not found: {self.cli_path}")
        except PermissionError:
            raise CliError("cli-not-executable", f"CLI is not executable: {self.cli_path}")
        except OSError as exc:
            raise CliError("cli-error", str(exc))

        payload: Any = None
        parse_error: Optional[str] = None
        stdout = completed.stdout.strip()
        if stdout:
            try:
                payload = json.loads(stdout)
            except json.JSONDecodeError as exc:
                parse_error = str(exc)

        if completed.returncode == 0:
            if not isinstance(payload, dict):
                detail = parse_error or "empty output"
                raise CliError("invalid-response", f"CLI returned invalid JSON (exit 0): {detail}", 0)
            if payload.get("schemaVersion") != SCHEMA_VERSION:
                raise CliError(
                    "unsupported-schema",
                    f"unsupported CLI schemaVersion: {payload.get('schemaVersion')!r}",
                    0,
                )
            return payload

        code: Optional[str] = None
        message: Optional[str] = None
        if isinstance(payload, dict):
            raw_code = payload.get("errorCode") or payload.get("code")
            if isinstance(raw_code, str) and raw_code:
                code = raw_code
            raw_message = payload.get("error") or payload.get("message")
            if isinstance(raw_message, str) and raw_message:
                message = raw_message
            if not message:
                for key in ("persisted", "limit"):
                    nested = payload.get(key)
                    if isinstance(nested, dict):
                        nested_error = nested.get("error")
                        if isinstance(nested_error, str) and nested_error:
                            message = nested_error
                            break
            if not message:
                limit_error = payload.get("limitError")
                if isinstance(limit_error, str) and limit_error:
                    message = limit_error
        if not code:
            code = {1: "usage-error", 2: "refused", 3: "cli-error"}.get(completed.returncode, "cli-error")
        if not message:
            message = completed.stderr.strip() or f"CLI exited {completed.returncode}"
        raise CliError(code, message, completed.returncode)


def _success(data: Any) -> dict[str, Any]:
    return {"success": True, "data": data, "error": None}


def _failure(code: str, message: str, exit_code: Optional[int] = None) -> dict[str, Any]:
    return {
        "success": False,
        "data": None,
        "error": {"code": code, "message": message, "exitCode": exit_code},
    }


class Plugin:
    def __init__(self, client: Optional[CliClient] = None):
        self._client = client or CliClient()

    async def _main(self):
        decky.logger.info("Ayaneo Air 1S Toolkit Decky backend loaded")

    async def _unload(self):
        pass

    async def _run_cli(self, args: list[str]) -> dict[str, Any]:
        try:
            data = await asyncio.to_thread(self._client.run, args)
            return _success(data)
        except CliError as exc:
            return _failure(exc.code, exc.message, exc.exit_code)
        except Exception as exc:
            decky.logger.error("Ayaneo Air 1S Toolkit backend error: %s", exc)
            return _failure("internal-error", str(exc))

    async def get_status(self) -> dict[str, Any]:
        return await self._run_cli(["status"])

    async def get_charge_status(self) -> dict[str, Any]:
        return await self._run_cli(["charge", "status"])

    async def get_led_status(self) -> dict[str, Any]:
        return await self._run_cli(["led", "status"])

    async def get_limit_status(self) -> dict[str, Any]:
        return await self._run_cli(["limit", "status"])

    async def apply_led(
        self,
        on: bool,
        brightness: Optional[int],
        color: str,
        suspend_mode: Optional[str] = None,
    ) -> dict[str, Any]:
        if not isinstance(on, bool):
            return _failure("invalid-argument", "on must be a boolean")
        if brightness is not None and (type(brightness) is not int or not 0 <= brightness <= 255):
            return _failure("invalid-argument", "brightness must be an integer 0..255 or null")
        rgb = _parse_color_hex(color)
        if rgb is None:
            return _failure("invalid-argument", "color must be #RRGGBB or #AARRGGBB")
        if suspend_mode is not None and (not isinstance(suspend_mode, str) or suspend_mode not in ("oem", "keep", "off")):
            return _failure("invalid-argument", "suspend_mode must be oem, keep or off")
        red, green, blue = rgb
        args = ["led", "set", "--on" if on else "--off"]
        if on and brightness not in (None, 0):
            args += ["--brightness", str(brightness)]
        args += ["--color", f"{red} {green} {blue}"]
        if suspend_mode is not None:
            args += ["--suspend-mode", suspend_mode]
        return await self._run_cli(args)

    async def apply_limit(self, enabled: bool, upper: int, lower: int) -> dict[str, Any]:
        if not isinstance(enabled, bool):
            return _failure("invalid-argument", "enabled must be a boolean")
        if type(upper) is not int or type(lower) is not int:
            return _failure("invalid-argument", "upper and lower must be integers")
        if not (1 <= upper <= 100 and 1 <= lower <= 100):
            return _failure("invalid-thresholds", "upper and lower thresholds must be between 1 and 100")
        if lower >= upper:
            return _failure("invalid-thresholds", "lower threshold must be below upper threshold")
        if upper - lower < 5:
            return _failure("invalid-thresholds", "threshold gap must be at least 5 percentage points")
        if enabled:
            return await self._run_cli(
                ["limit", "enable", "--upper", str(upper), "--lower", str(lower)]
            )
        disable_result = await self._run_cli(["limit", "disable"])
        if not disable_result["success"]:
            return disable_result
        return await self._run_cli(["limit", "set", "--upper", str(upper), "--lower", str(lower)])

    async def set_manual_charge(self, mode: str) -> dict[str, Any]:
        if mode not in MANUAL_MODES:
            return _failure("invalid-argument", "mode must be auto or inhibit-charge")
        return await self._run_cli(["charge", "set", mode])
