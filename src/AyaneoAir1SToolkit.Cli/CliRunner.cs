using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using AyaneoAir1SToolkit.Core;

namespace AyaneoAir1SToolkit.Cli;

public static class CliExitCodes
{
    public const int Success = 0;
    public const int Usage = 1;
    public const int UnsupportedDevice = 2;
    public const int Error = 3;
}

public static class CliRunner
{
    public const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static int Run(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        HardwareProbe? probe = null,
        ChargeController? chargeController = null,
        LedController? ledController = null,
        LimitController? limitController = null,
        DaemonRunner? daemonRunner = null,
        DaemonProbe? daemonProbe = null)
    {
        if (args.Length > 0 && args[0] == "charge")
            return RunCharge(args, stdout, stderr, chargeController);
        if (args.Length > 0 && args[0] == "led")
            return RunLed(args, stdout, stderr, ledController);
        if (args.Length > 0 && args[0] == "limit")
            return RunLimit(args, stdout, stderr, limitController);
        if (args.Length > 0 && args[0] == "daemon")
            return RunDaemon(args, stdout, stderr, daemonRunner);

        var command = args.Length > 0 ? args[0] : "";
        if (args.Length != 1 || command is not ("status" or "capabilities"))
        {
            var error = args.Length == 0
                ? "missing command (expected: status | capabilities | charge | led | limit | daemon)"
                : args.Length > 1
                    ? "too many arguments"
                    : $"unknown command: {command}";
            return WriteError(stdout, stderr, command, error, CliExitCodes.Usage);
        }

        try
        {
            var snapshot = (probe ?? new HardwareProbe()).Detect();
            LimitStatus? limitStatus = null;
            if (command == "status")
            {
                try
                {
                    limitStatus = (limitController ?? new LimitController()).GetStatus();
                }
                catch (Exception ex)
                {
                    limitStatus = new LimitStatus(ChargingLimitRules.DefaultState, null, ex.Message);
                }
            }
            DaemonStatus? daemonStatus = null;
            if (command == "status")
            {
                try
                {
                    daemonStatus = (daemonProbe ?? new DaemonProbe()).Detect();
                }
                catch (Exception ex)
                {
                    daemonStatus = DaemonStatus.Unknown($"daemon probe error: {ex.Message}");
                }
            }
            var document = command == "status" ? BuildStatus(snapshot, limitStatus, daemonStatus) : BuildCapabilities(snapshot);
            WriteJson(stdout, document);
            if (!snapshot.IsSupportedDevice)
                return CliExitCodes.UnsupportedDevice;
            if (command == "status" && limitStatus?.PersistenceError is not null)
            {
                stderr.WriteLine($"persisted limit state error: {limitStatus.PersistenceError}");
                return CliExitCodes.Error;
            }
            return CliExitCodes.Success;
        }
        catch (Exception ex)
        {
            return WriteError(stdout, stderr, command, ex.Message, CliExitCodes.Error);
        }
    }

    private static int RunCharge(string[] args, TextWriter stdout, TextWriter stderr, ChargeController? chargeController)
    {
        if (args.Length < 2)
            return WriteError(stdout, stderr, "charge", "missing charge subcommand (expected: status | set <auto|inhibit-charge> | toggle | apply | clear)", CliExitCodes.Usage);

        var subcommand = args[1];
        switch (subcommand)
        {
            case "status":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "charge status", "too many arguments", CliExitCodes.Usage);
                try
                {
                    var controller = chargeController ?? new ChargeController();
                    var status = controller.GetStatus();
                    WriteJson(stdout, BuildChargeStatus(status));
                    if (status.InterfaceState != ChargeInterfaceState.Ok)
                    {
                        stderr.WriteLine(status.InterfaceError ?? "charge interface unavailable");
                        return CliExitCodes.UnsupportedDevice;
                    }
                    if (status.PersistenceError is not null)
                    {
                        stderr.WriteLine($"persisted state error: {status.PersistenceError}");
                        return CliExitCodes.Error;
                    }
                    if (status.LimitError is not null)
                    {
                        stderr.WriteLine($"persisted limit state error: {status.LimitError}");
                        return CliExitCodes.Error;
                    }
                    return CliExitCodes.Success;
                }
                catch (Exception ex)
                {
                    return WriteError(stdout, stderr, "charge status", ex.Message, CliExitCodes.Error);
                }

            case "set":
                if (args.Length != 3)
                    return WriteError(stdout, stderr, "charge set", "expected exactly one mode (auto | inhibit-charge)", CliExitCodes.Usage);
                if (!ChargeModes.TryParse(args[2], out var mode))
                    return WriteError(stdout, stderr, "charge set", $"invalid charge mode '{args[2]}' (expected: auto | inhibit-charge)", CliExitCodes.Usage);
                return RunChargeAction("charge set", args[2], stdout, stderr, chargeController, c => c.SetMode(mode));

            case "toggle":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "charge toggle", "too many arguments", CliExitCodes.Usage);
                return RunChargeAction("charge toggle", null, stdout, stderr, chargeController, c => c.Toggle());

            case "apply":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "charge apply", "too many arguments", CliExitCodes.Usage);
                return RunChargeAction("charge apply", null, stdout, stderr, chargeController, c => c.ApplyPersisted());

            case "clear":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "charge clear", "too many arguments", CliExitCodes.Usage);
                return RunChargeAction("charge clear", null, stdout, stderr, chargeController, c => c.ClearPersistedState());

            default:
                return WriteError(stdout, stderr, "charge", $"unknown charge subcommand: {subcommand} (expected: status | set <auto|inhibit-charge> | toggle | apply | clear)", CliExitCodes.Usage);
        }
    }

    private static int RunChargeAction(
        string command,
        string? argument,
        TextWriter stdout,
        TextWriter stderr,
        ChargeController? chargeController,
        Func<ChargeController, ChargeResult> action)
    {
        try
        {
            var controller = chargeController ?? new ChargeController();
            var result = action(controller);
            ChargeStatus? status = null;
            try
            {
                status = controller.GetStatus();
            }
            catch (Exception)
            {
            }
            WriteJson(stdout, BuildChargeResult(command, argument, result, status));
            if (!result.Success && result.Error is not null)
                stderr.WriteLine(result.Error.Message);
            return result.Success ? CliExitCodes.Success : ExitForChargeError(result.Error?.Code);
        }
        catch (Exception ex)
        {
            return WriteError(stdout, stderr, command, ex.Message, CliExitCodes.Error);
        }
    }

    private static int RunLed(string[] args, TextWriter stdout, TextWriter stderr, LedController? ledController)
    {
        if (args.Length < 2)
            return WriteError(stdout, stderr, "led", "missing led subcommand (expected: status | set [options] | apply | clear)", CliExitCodes.Usage);

        var subcommand = args[1];
        switch (subcommand)
        {
            case "status":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "led status", "too many arguments", CliExitCodes.Usage);
                try
                {
                    var controller = ledController ?? new LedController();
                    var status = controller.GetStatus();
                    WriteJson(stdout, BuildLedStatus(status));
                    if (status.InterfaceState != LedInterfaceState.Ok)
                    {
                        stderr.WriteLine(status.InterfaceError ?? "LED interface unavailable");
                        return CliExitCodes.UnsupportedDevice;
                    }
                    if (status.PersistenceError is not null)
                    {
                        stderr.WriteLine($"persisted state error: {status.PersistenceError}");
                        return CliExitCodes.Error;
                    }
                    return CliExitCodes.Success;
                }
                catch (Exception ex)
                {
                    return WriteError(stdout, stderr, "led status", ex.Message, CliExitCodes.Error);
                }

            case "set":
                if (!TryParseLedSetArguments(args, out var request, out var parseError))
                    return WriteError(stdout, stderr, "led set", parseError!, CliExitCodes.Usage);
                return RunLedAction("led set", stdout, stderr, ledController, c => c.Set(request!));

            case "apply":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "led apply", "too many arguments", CliExitCodes.Usage);
                return RunLedAction("led apply", stdout, stderr, ledController, c => c.ApplyPersisted());

            case "clear":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "led clear", "too many arguments", CliExitCodes.Usage);
                return RunLedAction("led clear", stdout, stderr, ledController, c => c.ClearPersistedState());

            default:
                return WriteError(stdout, stderr, "led", $"unknown led subcommand: {subcommand} (expected: status | set [options] | apply | clear)", CliExitCodes.Usage);
        }
    }

    private static bool TryParseLedSetArguments(string[] args, out LedSetRequest? request, out string? error)
    {
        request = null;
        error = null;
        bool? on = null;
        int? brightness = null;
        LedColor? color = null;
        string? suspendMode = null;
        var any = false;
        for (var i = 2; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--on":
                    if (on is not null)
                    {
                        error = "--on/--off may be specified only once";
                        return false;
                    }
                    on = true;
                    any = true;
                    break;
                case "--off":
                    if (on is not null)
                    {
                        error = "--on/--off may be specified only once";
                        return false;
                    }
                    on = false;
                    any = true;
                    break;
                case "--brightness":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedBrightness))
                    {
                        error = "--brightness requires an integer value";
                        return false;
                    }
                    brightness = parsedBrightness;
                    any = true;
                    break;
                case "--color":
                    if (i + 1 >= args.Length || !TryParseLedColor(args[++i], out var parsedColor))
                    {
                        error = "--color requires RRGGBB hex or 'R G B' channels (0-255)";
                        return false;
                    }
                    color = parsedColor;
                    any = true;
                    break;
                case "--suspend-mode":
                    if (i + 1 >= args.Length || !LedSuspendModes.TryParse(args[++i], out var parsedSuspend))
                    {
                        error = "--suspend-mode requires one of: oem | keep | off";
                        return false;
                    }
                    suspendMode = parsedSuspend;
                    any = true;
                    break;
                default:
                    error = $"unknown led set argument: {arg}";
                    return false;
            }
        }
        if (!any)
        {
            error = "led set requires at least one of: --on, --off, --brightness N, --color VALUE, --suspend-mode MODE";
            return false;
        }
        request = new LedSetRequest(on, brightness, color, suspendMode);
        return true;
    }

    private static bool TryParseLedColor(string value, out LedColor color)
    {
        color = new LedColor(0, 0, 0);
        var text = value.Trim();
        if (text.StartsWith('#'))
            text = text[1..];
        if (text.Contains(' ') || text.Contains(',') || text.Contains('\t'))
        {
            var parts = text.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 3)
                return false;
            var channels = new int[3];
            for (var i = 0; i < 3; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out channels[i]))
                    return false;
            }
            color = LedColor.Clamp(channels[0], channels[1], channels[2]);
            return true;
        }
        if (text.Length != 6)
            return false;
        if (!int.TryParse(text[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red) ||
            !int.TryParse(text[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green) ||
            !int.TryParse(text[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue))
        {
            return false;
        }
        color = new LedColor(red, green, blue);
        return true;
    }

    private static int RunLedAction(
        string command,
        TextWriter stdout,
        TextWriter stderr,
        LedController? ledController,
        Func<LedController, LedResult> action)
    {
        try
        {
            var controller = ledController ?? new LedController();
            var result = action(controller);
            LedStatus? status = null;
            try
            {
                status = controller.GetStatus();
            }
            catch (Exception)
            {
            }
            WriteJson(stdout, BuildLedResult(command, result, status));
            if (!result.Success && result.Error is not null)
                stderr.WriteLine(result.Error.Message);
            return result.Success ? CliExitCodes.Success : ExitForLedError(result.Error?.Code);
        }
        catch (Exception ex)
        {
            return WriteError(stdout, stderr, command, ex.Message, CliExitCodes.Error);
        }
    }

    private static int ExitForLedError(string? code) => code switch
    {
        LedErrorCodes.UnsupportedDevice or
        LedErrorCodes.InterfaceUnavailable or
        LedErrorCodes.MalformedAttribute or
        LedErrorCodes.UnsupportedAttributeValue or
        LedErrorCodes.ModeNotAdvertised or
        LedErrorCodes.SuspendModeUnavailable => CliExitCodes.UnsupportedDevice,
        _ => CliExitCodes.Error,
    };

    private static int RunLimit(string[] args, TextWriter stdout, TextWriter stderr, LimitController? limitController)
    {
        if (args.Length < 2)
            return WriteError(stdout, stderr, "limit", "missing limit subcommand (expected: status | enable [--upper N --lower N] | set --upper N --lower N | disable | clear)", CliExitCodes.Usage);

        var subcommand = args[1];
        switch (subcommand)
        {
            case "status":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "limit status", "too many arguments", CliExitCodes.Usage);
                try
                {
                    var controller = limitController ?? new LimitController();
                    var status = controller.GetStatus();
                    WriteJson(stdout, BuildLimitStatus(status));
                    if (status.PersistenceError is not null)
                    {
                        stderr.WriteLine($"persisted limit state error: {status.PersistenceError}");
                        return CliExitCodes.Error;
                    }
                    return CliExitCodes.Success;
                }
                catch (Exception ex)
                {
                    return WriteError(stdout, stderr, "limit status", ex.Message, CliExitCodes.Error);
                }

            case "enable":
                if (!TryParseLimitArguments(args, 2, requireBoth: false, out var upper, out var lower, out var enableError))
                    return WriteError(stdout, stderr, "limit enable", enableError!, CliExitCodes.Usage);
                return RunLimitAction("limit enable", stdout, stderr, limitController, c => c.Enable(upper, lower));

            case "set":
                if (!TryParseLimitArguments(args, 2, requireBoth: true, out var setUpper, out var setLower, out var setError))
                    return WriteError(stdout, stderr, "limit set", setError!, CliExitCodes.Usage);
                return RunLimitAction("limit set", stdout, stderr, limitController, c => c.SetThresholds(setUpper!.Value, setLower!.Value));

            case "disable":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "limit disable", "too many arguments", CliExitCodes.Usage);
                return RunLimitAction("limit disable", stdout, stderr, limitController, c => c.Disable());

            case "clear":
                if (args.Length != 2)
                    return WriteError(stdout, stderr, "limit clear", "too many arguments", CliExitCodes.Usage);
                return RunLimitAction("limit clear", stdout, stderr, limitController, c => c.Clear());

            default:
                return WriteError(stdout, stderr, "limit", $"unknown limit subcommand: {subcommand} (expected: status | enable | set | disable | clear)", CliExitCodes.Usage);
        }
    }

    private static bool TryParseLimitArguments(
        string[] args,
        int startIndex,
        bool requireBoth,
        out int? upper,
        out int? lower,
        out string? error)
    {
        upper = null;
        lower = null;
        error = null;
        for (var i = startIndex; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--upper":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedUpper))
                    {
                        error = "--upper requires an integer percentage";
                        return false;
                    }
                    upper = parsedUpper;
                    break;
                case "--lower":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLower))
                    {
                        error = "--lower requires an integer percentage";
                        return false;
                    }
                    lower = parsedLower;
                    break;
                default:
                    error = $"unknown limit argument: {args[i]}";
                    return false;
            }
        }
        if (requireBoth && (upper is null || lower is null))
        {
            error = "limit set requires both --upper N and --lower N";
            return false;
        }
        return true;
    }

    private static int RunLimitAction(
        string command,
        TextWriter stdout,
        TextWriter stderr,
        LimitController? limitController,
        Func<LimitController, LimitResult> action)
    {
        try
        {
            var controller = limitController ?? new LimitController();
            var result = action(controller);
            var status = controller.GetStatus();
            WriteJson(stdout, BuildLimitResult(command, result, status));
            if (!result.Success && result.Error is not null)
                stderr.WriteLine(result.Error.Message);
            return result.Success
                ? CliExitCodes.Success
                : result.Error?.Code == LimitErrorCodes.InvalidThresholds
                    ? CliExitCodes.UnsupportedDevice
                    : CliExitCodes.Error;
        }
        catch (Exception ex)
        {
            return WriteError(stdout, stderr, command, ex.Message, CliExitCodes.Error);
        }
    }

    private static int RunDaemon(string[] args, TextWriter stdout, TextWriter stderr, DaemonRunner? daemonRunner)
    {
        TimeSpan? interval = null;
        int? maxTicks = null;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--interval":
                    if (i + 1 >= args.Length ||
                        !double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ||
                        seconds < 0 ||
                        double.IsNaN(seconds) ||
                        double.IsInfinity(seconds))
                    {
                        return WriteError(stdout, stderr, "daemon", "--interval requires a non-negative number of seconds", CliExitCodes.Usage);
                    }
                    interval = TimeSpan.FromSeconds(seconds);
                    break;
                case "--max-ticks":
                    if (i + 1 >= args.Length ||
                        !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) ||
                        ticks < 0)
                    {
                        return WriteError(stdout, stderr, "daemon", "--max-ticks requires a non-negative integer", CliExitCodes.Usage);
                    }
                    maxTicks = ticks;
                    break;
                default:
                    return WriteError(stdout, stderr, "daemon", $"unknown daemon argument: {args[i]}", CliExitCodes.Usage);
            }
        }

        if (interval is { } parsedInterval && parsedInterval == TimeSpan.Zero && maxTicks is null)
            return WriteError(stdout, stderr, "daemon", "--interval must be positive unless --max-ticks is provided", CliExitCodes.Usage);

        try
        {
            var runner = daemonRunner ?? new DaemonRunner();
            DaemonRunResult result;
            if (daemonRunner is null)
            {
                using var cts = new CancellationTokenSource();
                ConsoleCancelEventHandler handler = (_, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    cts.Cancel();
                };
                Console.CancelKeyPress += handler;
                try
                {
                    using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
                    {
                        context.Cancel = true;
                        cts.Cancel();
                    });
                    using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
                    {
                        context.Cancel = true;
                        cts.Cancel();
                    });
                    result = runner.Run(cts.Token, interval, maxTicks, stdout);
                }
                finally
                {
                    Console.CancelKeyPress -= handler;
                }
            }
            else
            {
                result = runner.Run(CancellationToken.None, interval, maxTicks, stdout);
            }
            if (!result.Success)
            {
                stderr.WriteLine(result.Error ?? "daemon failed");
                return CliExitCodes.Error;
            }
            return CliExitCodes.Success;
        }
        catch (Exception ex)
        {
            return WriteError(stdout, stderr, "daemon", ex.Message, CliExitCodes.Error);
        }
    }

    private static int ExitForChargeError(string? code) => code switch
    {
        ChargeErrorCodes.UnsupportedDevice or
        ChargeErrorCodes.InterfaceUnavailable or
        ChargeErrorCodes.MalformedAttribute or
        ChargeErrorCodes.UnsupportedAttributeValue or
        ChargeErrorCodes.ModeNotAdvertised or
        ChargeErrorCodes.AcOffline or
        ChargeErrorCodes.LowBattery or
        ChargeErrorCodes.ManagedByChargingLimit => CliExitCodes.UnsupportedDevice,
        _ => CliExitCodes.Error,
    };

    private static int WriteError(TextWriter stdout, TextWriter stderr, string command, string error, int exitCode)
    {
        stderr.WriteLine(error);
        WriteJson(stdout, new Dictionary<string, object?>
        {
            ["schemaVersion"] = SchemaVersion,
            ["command"] = command,
            ["error"] = error,
        });
        return exitCode;
    }

    private static void WriteJson(TextWriter stdout, object document) =>
        stdout.WriteLine(JsonSerializer.Serialize(document, JsonOptions));

    private static Dictionary<string, object?> BuildStatus(HardwareSnapshot s, LimitStatus? limitStatus = null, DaemonStatus? daemonStatus = null) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = "status",
        ["device"] = DeviceMap(s),
        ["battery"] = BatteryMap(s.Battery),
        ["daemon"] = new Dictionary<string, object?>
        {
            ["running"] = daemonStatus?.Running,
            ["status"] = daemonStatus?.Status ?? "unknown",
            ["error"] = daemonStatus?.Error,
        },
        ["charge"] = s.Charge is null
            ? new Dictionary<string, object?>
            {
                ["available"] = false,
                ["path"] = HardwarePaths.ChargeBehaviour,
                ["current"] = null,
                ["advertised"] = Array.Empty<string>(),
                ["supportsInhibitCharge"] = false,
            }
            : new Dictionary<string, object?>
            {
                ["available"] = true,
                ["path"] = s.Charge.Path,
                ["current"] = s.Charge.Current,
                ["advertised"] = s.Charge.Advertised,
                ["supportsInhibitCharge"] = s.Charge.SupportsInhibitCharge,
            },
        ["led"] = s.Led is null
            ? new Dictionary<string, object?>
            {
                ["available"] = false,
                ["path"] = HardwarePaths.Led,
                ["brightness"] = null,
                ["maxBrightness"] = null,
                ["multiIndex"] = Array.Empty<string>(),
                ["multiIntensity"] = Array.Empty<int>(),
                ["multiMaxIntensity"] = Array.Empty<int>(),
                ["suspendMode"] = null,
            }
            : new Dictionary<string, object?>
            {
                ["available"] = true,
                ["path"] = s.Led.Path,
                ["brightness"] = s.Led.Brightness,
                ["maxBrightness"] = s.Led.MaxBrightness,
                ["multiIndex"] = s.Led.MultiIndex,
                ["multiIntensity"] = s.Led.MultiIntensity,
                ["multiMaxIntensity"] = s.Led.MultiMaxIntensity,
                ["suspendMode"] = s.Led.SuspendMode is null
                    ? null
                    : new Dictionary<string, object?>
                    {
                        ["path"] = s.Led.SuspendMode.Path,
                        ["current"] = s.Led.SuspendMode.Current,
                        ["advertised"] = s.Led.SuspendMode.Advertised,
                    },
            },
        ["limit"] = limitStatus is null ? null : new Dictionary<string, object?>
        {
            ["managed"] = limitStatus.State.Enabled,
            ["enabled"] = limitStatus.PersistedState?.Enabled ?? limitStatus.State.Enabled,
            ["upperPercent"] = limitStatus.State.UpperPercent,
            ["lowerPercent"] = limitStatus.State.LowerPercent,
            ["error"] = limitStatus.PersistenceError,
        },
        ["error"] = null,
    };

    private static Dictionary<string, object?> BuildCapabilities(HardwareSnapshot s) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = "capabilities",
        ["device"] = DeviceMap(s),
        ["features"] = new Dictionary<string, object?>
        {
            ["chargeInhibit"] = new Dictionary<string, object?>
            {
                ["available"] = s.Charge?.SupportsInhibitCharge == true,
                ["path"] = HardwarePaths.ChargeBehaviour,
                ["current"] = s.Charge?.Current,
                ["advertised"] = s.Charge?.Advertised ?? Array.Empty<string>(),
                ["supportsInhibitCharge"] = s.Charge?.SupportsInhibitCharge ?? false,
            },
            ["ledRgb"] = new Dictionary<string, object?>
            {
                ["available"] = s.Led is not null,
                ["path"] = HardwarePaths.Led,
                ["brightness"] = s.Led?.Brightness,
                ["maxBrightness"] = s.Led?.MaxBrightness,
                ["multiIndex"] = s.Led?.MultiIndex ?? Array.Empty<string>(),
                ["multiIntensity"] = s.Led?.MultiIntensity ?? Array.Empty<int>(),
                ["multiMaxIntensity"] = s.Led?.MultiMaxIntensity ?? Array.Empty<int>(),
            },
            ["ledSuspendMode"] = new Dictionary<string, object?>
            {
                ["available"] = s.Led?.SuspendMode is not null,
                ["path"] = HardwarePaths.SuspendMode,
                ["current"] = s.Led?.SuspendMode?.Current,
                ["advertised"] = s.Led?.SuspendMode?.Advertised ?? Array.Empty<string>(),
            },
        },
        ["error"] = null,
    };

    private static Dictionary<string, object?> BuildChargeStatus(ChargeStatus s) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = "charge status",
        ["device"] = DeviceMap(s.Snapshot),
        ["battery"] = BatteryMap(s.Snapshot.Battery),
        ["charge"] = ChargeSummary(s),
        ["guards"] = new Dictionary<string, object?>
        {
            ["lowBatteryThresholdPercent"] = ChargeSafety.LowBatteryThresholdPercent,
            ["acOnline"] = s.Snapshot.Battery.AcOnline,
            ["capacity"] = s.Snapshot.Battery.Capacity,
            ["canEnableInhibitCharge"] = s.CanEnableInhibitCharge,
            ["enableBlockCode"] = s.EnableBlockCode,
            ["enableBlockMessage"] = s.EnableBlockMessage,
        },
        ["persisted"] = new Dictionary<string, object?>
        {
            ["desiredMode"] = s.PersistedDesiredMode?.ToSysfsToken(),
            ["error"] = s.PersistenceError,
        },
        ["limitManaged"] = s.LimitManaged,
        ["limitError"] = s.LimitError,
        ["error"] = s.InterfaceError,
    };

    private static Dictionary<string, object?> BuildChargeResult(
        string command,
        string? argument,
        ChargeResult result,
        ChargeStatus? status) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = command,
        ["argument"] = argument,
        ["result"] = new Dictionary<string, object?>
        {
            ["success"] = result.Success,
            ["changed"] = result.Changed,
            ["appliedMode"] = result.AppliedMode?.ToSysfsToken(),
            ["previousMode"] = result.PreviousMode?.ToSysfsToken(),
        },
        ["charge"] = status is null ? null : ChargeSummary(status),
        ["limitManaged"] = status?.LimitManaged,
        ["errorCode"] = result.Error?.Code,
        ["error"] = result.Error?.Message,
    };

    private static Dictionary<string, object?> ChargeSummary(ChargeStatus s) => new()
    {
        ["state"] = s.InterfaceState switch
        {
            ChargeInterfaceState.Ok => "ok",
            ChargeInterfaceState.UnsupportedDevice => "unsupported-device",
            ChargeInterfaceState.Unavailable => "unavailable",
            ChargeInterfaceState.Malformed => "malformed",
            ChargeInterfaceState.UnsupportedValue => "unsupported-value",
            _ => "error",
        },
        ["available"] = s.InterfaceState == ChargeInterfaceState.Ok && s.Capabilities is not null,
        ["path"] = HardwarePaths.ChargeBehaviour,
        ["current"] = s.ActiveMode?.ToSysfsToken(),
        ["advertised"] = s.Capabilities?.Advertised ?? Array.Empty<string>(),
        ["supportsInhibitCharge"] = s.Capabilities?.SupportsInhibitCharge ?? false,
        ["error"] = s.InterfaceError,
    };

    private static Dictionary<string, object?> BuildLedStatus(LedStatus s) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = "led status",
        ["device"] = DeviceMap(s.Snapshot),
        ["led"] = LedSummary(s),
        ["persisted"] = new Dictionary<string, object?>
        {
            ["desired"] = s.PersistedDesiredState is null ? null : LedStateMap(s.PersistedDesiredState),
            ["error"] = s.PersistenceError,
        },
        ["error"] = s.InterfaceError,
    };

    private static Dictionary<string, object?> BuildLedResult(string command, LedResult result, LedStatus? status) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = command,
        ["result"] = new Dictionary<string, object?>
        {
            ["success"] = result.Success,
            ["changed"] = result.Changed,
            ["applied"] = result.AppliedState is null ? null : LedStateMap(result.AppliedState),
            ["previous"] = result.PreviousState is null ? null : LedStateMap(result.PreviousState),
        },
        ["led"] = status is null ? null : LedSummary(status),
        ["warningCode"] = result.Warning?.Code,
        ["warning"] = result.Warning?.Message,
        ["errorCode"] = result.Error?.Code,
        ["error"] = result.Error?.Message,
    };

    private static Dictionary<string, object?> LedSummary(LedStatus s) => new()
    {
        ["state"] = s.InterfaceState switch
        {
            LedInterfaceState.Ok => "ok",
            LedInterfaceState.UnsupportedDevice => "unsupported-device",
            LedInterfaceState.Unavailable => "unavailable",
            LedInterfaceState.Malformed => "malformed",
            LedInterfaceState.UnsupportedValue => "unsupported-value",
            _ => "error",
        },
        ["available"] = s.InterfaceState == LedInterfaceState.Ok && s.Capabilities is not null,
        ["path"] = HardwarePaths.Led,
        ["brightness"] = s.Capabilities?.Brightness,
        ["maxBrightness"] = s.Capabilities?.MaxBrightness,
        ["multiIndex"] = s.Capabilities?.MultiIndex ?? Array.Empty<string>(),
        ["multiIntensity"] = s.Capabilities?.MultiIntensity ?? Array.Empty<int>(),
        ["multiMaxIntensity"] = s.Capabilities?.MultiMaxIntensity ?? Array.Empty<int>(),
        ["color"] = s.CurrentColor is null ? null : new Dictionary<string, object?>
        {
            ["red"] = s.CurrentColor.Red,
            ["green"] = s.CurrentColor.Green,
            ["blue"] = s.CurrentColor.Blue,
        },
        ["suspendModeSupported"] = s.SuspendModeSupported,
        ["suspendMode"] = s.Capabilities?.SuspendMode is null
            ? null
            : new Dictionary<string, object?>
            {
                ["path"] = s.Capabilities.SuspendMode.Path,
                ["current"] = s.Capabilities.SuspendMode.Current,
                ["advertised"] = s.Capabilities.SuspendMode.Advertised,
            },
        ["error"] = s.InterfaceError,
    };

    private static Dictionary<string, object?> LedStateMap(LedDesiredState state) => new()
    {
        ["brightness"] = state.Brightness,
        ["color"] = new Dictionary<string, object?>
        {
            ["red"] = state.Color.Red,
            ["green"] = state.Color.Green,
            ["blue"] = state.Color.Blue,
        },
        ["suspendMode"] = state.SuspendMode,
    };

    private static Dictionary<string, object?> BuildLimitStatus(LimitStatus s) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = "limit status",
        ["limit"] = LimitStateMap(s.State),
        ["persisted"] = new Dictionary<string, object?>
        {
            ["present"] = s.PersistedState is not null,
            ["error"] = s.PersistenceError,
        },
        ["error"] = s.PersistenceError,
    };

    private static Dictionary<string, object?> BuildLimitResult(string command, LimitResult result, LimitStatus status) => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["command"] = command,
        ["result"] = new Dictionary<string, object?>
        {
            ["success"] = result.Success,
            ["changed"] = result.Changed,
            ["applied"] = result.AppliedState is null ? null : LimitStateMap(result.AppliedState),
            ["previous"] = result.PreviousState is null ? null : LimitStateMap(result.PreviousState),
        },
        ["limit"] = LimitStateMap(status.State),
        ["persisted"] = new Dictionary<string, object?>
        {
            ["present"] = status.PersistedState is not null,
            ["error"] = status.PersistenceError,
        },
        ["errorCode"] = result.Error?.Code,
        ["error"] = result.Error?.Message,
    };

    private static Dictionary<string, object?> LimitStateMap(ChargingLimitState state) => new()
    {
        ["enabled"] = state.Enabled,
        ["upperPercent"] = state.UpperPercent,
        ["lowerPercent"] = state.LowerPercent,
        ["gapPercent"] = state.UpperPercent - state.LowerPercent,
    };

    private static Dictionary<string, object?> DeviceMap(HardwareSnapshot s) => new()
    {
        ["supported"] = s.IsSupportedDevice,
        ["productName"] = s.Device.ProductName,
        ["sysVendor"] = s.Device.SysVendor,
        ["productFamily"] = s.Device.ProductFamily,
        ["boardName"] = s.Device.BoardName,
        ["reason"] = s.UnsupportedReason,
    };

    private static Dictionary<string, object?> BatteryMap(BatteryStatus battery)
    {
        var metrics = BatteryMetrics.From(battery);
        return new()
        {
            ["capacity"] = battery.Capacity,
            ["status"] = battery.Status,
            ["acOnline"] = battery.AcOnline,
            ["energyNow"] = battery.EnergyNow,
            ["energyFull"] = battery.EnergyFull,
            ["powerNow"] = battery.PowerNow,
            ["chargeBehaviour"] = battery.ChargeBehaviour,
            ["metrics"] = new Dictionary<string, object?>
            {
                ["capacityPercent"] = metrics.CapacityPercent,
                ["powerWatts"] = metrics.PowerWatts,
                ["chargeRatePercentPerHour"] = metrics.ChargeRatePercentPerHour,
                ["kernelStatus"] = metrics.KernelStatus,
                ["batteryPercentText"] = metrics.BatteryPercentText,
                ["powerText"] = metrics.PowerText,
                ["chargeRateText"] = metrics.ChargeRateText,
                ["batteryTooltip"] = BatteryMetrics.BatteryTooltip,
                ["powerTooltip"] = BatteryMetrics.PowerTooltip,
                ["chargeRateTooltip"] = BatteryMetrics.ChargeRateTooltip,
            },
        };
    }
}
