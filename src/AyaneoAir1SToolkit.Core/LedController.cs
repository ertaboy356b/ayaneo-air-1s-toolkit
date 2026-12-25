namespace AyaneoAir1SToolkit.Core;

public sealed class LedController
{
    public const string DefaultLockPath = "/run/ayaneo-toolkit/led.lock";
    private const string BrightnessPath = HardwarePaths.Led + "/brightness";
    private const string MultiIntensityPath = HardwarePaths.Led + "/multi_intensity";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly HardwareProbe _probe;
    private readonly ISysfsFileSystem _io;
    private readonly LedStateStore _stateStore;
    private readonly TimeSpan _operationTimeout;
    private readonly string _lockPath;

    public LedController() : this(new HardwareProbe(), new RealSysfsFileSystem(), new LedStateStore(), DefaultTimeout, DefaultLockPath)
    {
    }

    internal LedController(
        HardwareProbe probe,
        ISysfsFileSystem? io = null,
        LedStateStore? stateStore = null,
        TimeSpan? operationTimeout = null,
        string? lockPath = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _io = io ?? new RealSysfsFileSystem();
        _stateStore = stateStore ?? new LedStateStore();
        if (operationTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(operationTimeout), "timeout must be positive");
        _operationTimeout = operationTimeout ?? DefaultTimeout;
        _lockPath = Path.GetFullPath(lockPath ?? _stateStore.StatePath + ".lock");
    }

    public LedStatus GetStatus()
    {
        var snapshot = _probe.Detect();
        var inspection = Inspect(snapshot);
        LedDesiredState? persisted = null;
        string? persistenceError = null;
        try
        {
            persisted = _stateStore.Load();
        }
        catch (Exception ex)
        {
            persistenceError = ex.Message;
        }
        return new LedStatus(
            snapshot,
            inspection.State,
            inspection.Capabilities,
            inspection.CurrentColor,
            inspection.CurrentSuspendMode,
            inspection.ErrorMessage,
            persisted,
            persistenceError);
    }

    public LedResult Set(LedSetRequest request) => ExecuteLocked(() =>
    {
        LedDesiredState? persisted;
        try
        {
            persisted = _stateStore.Load();
        }
        catch (Exception ex)
        {
            return LedResult.Fail(LedErrorCodes.PersistenceFailed, $"failed to read persisted LED state: {ex.Message}");
        }

        var snapshot = _probe.Detect();
        var inspection = Inspect(snapshot);
        if (inspection.State != LedInterfaceState.Ok)
            return InspectionFailure(inspection);
        var capabilities = inspection.Capabilities!;
        var currentColor = inspection.CurrentColor!;

        string? requestedSuspend = null;
        if (request.SuspendMode is not null)
        {
            if (!LedSuspendModes.TryParse(request.SuspendMode, out var parsedSuspend))
                return LedResult.Fail(LedErrorCodes.InvalidArgument, $"invalid suspend mode '{request.SuspendMode}' (expected: oem | keep | off)");
            requestedSuspend = parsedSuspend;
        }

        var targetBrightness = capabilities.Brightness;
        if (request.Brightness is not null)
            targetBrightness = Math.Clamp(request.Brightness.Value, 0, capabilities.MaxBrightness);
        if (request.Brightness is not null && request.On is null && request.Brightness.Value == 0)
            targetBrightness = 0;
        if (request.On == true && request.Brightness is null && capabilities.Brightness == 0)
            targetBrightness = capabilities.MaxBrightness;
        if (request.On == false)
            targetBrightness = 0;

        var colorInput = request.Color ?? currentColor;
        var targetColor = LedColor.Clamp(colorInput.Red, colorInput.Green, colorInput.Blue);
        var persistedSuspend = requestedSuspend ?? persisted?.SuspendMode;
        var target = new LedDesiredState(targetBrightness, targetColor, persistedSuspend);
        return ApplyUnderLock(inspection, target, saveState: true, applySuspend: requestedSuspend is not null);
    });

    public LedResult ApplyPersisted() => ExecuteLocked(() =>
    {
        LedDesiredState? persisted;
        try
        {
            persisted = _stateStore.Load();
        }
        catch (Exception ex)
        {
            return LedResult.Fail(LedErrorCodes.PersistenceFailed, $"failed to read persisted LED state: {ex.Message}");
        }
        if (persisted is null)
            return LedResult.Ok(null, null, false);

        var snapshot = _probe.Detect();
        var inspection = Inspect(snapshot);
        if (inspection.State != LedInterfaceState.Ok)
            return InspectionFailure(inspection);
        var capabilities = inspection.Capabilities!;
        var target = new LedDesiredState(
            Math.Clamp(persisted.Brightness, 0, capabilities.MaxBrightness),
            LedColor.Clamp(persisted.Color.Red, persisted.Color.Green, persisted.Color.Blue),
            persisted.SuspendMode);
        return ApplyUnderLock(inspection, target, saveState: false, applySuspend: true, lenientSuspend: true);
    });

    public LedResult ClearPersistedState() => ExecuteLocked(() =>
    {
        try
        {
            _stateStore.Clear();
            return LedResult.Ok(null, null, false);
        }
        catch (Exception ex)
        {
            return LedResult.Fail(LedErrorCodes.PersistenceFailed, $"failed to clear persisted LED state: {ex.Message}");
        }
    });

    private LedResult ExecuteLocked(Func<LedResult> action)
    {
        using var lockStream = ExclusiveFileLock.TryAcquire(_lockPath, _operationTimeout, out var lockError);
        if (lockStream is null)
            return LedResult.Fail(LedErrorCodes.Timeout, lockError!);
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            return LedResult.Fail(LedErrorCodes.WriteFailed, $"unexpected LED operation error: {ex.Message}");
        }
    }

    private LedResult ApplyUnderLock(LedInspection preInspection, LedDesiredState target, bool saveState, bool applySuspend, bool lenientSuspend = false)
    {
        var capabilities = preInspection.Capabilities!;
        var previousState = new LedDesiredState(capabilities.Brightness, preInspection.CurrentColor!, preInspection.CurrentSuspendMode);

        var targetBrightness = Math.Clamp(target.Brightness, 0, capabilities.MaxBrightness);
        var targetColor = LedColor.Clamp(target.Color.Red, target.Color.Green, target.Color.Blue);
        string? targetSuspend = null;
        LedError? suspendWarning = null;
        if (applySuspend && target.SuspendMode is not null)
        {
            if (!LedSuspendModes.TryParse(target.SuspendMode, out var parsedSuspend))
            {
                if (!lenientSuspend)
                    return LedResult.Fail(LedErrorCodes.InvalidArgument, $"invalid suspend mode '{target.SuspendMode}' (expected: oem | keep | off)", previousState: previousState);
                suspendWarning = new LedError(LedErrorCodes.InvalidArgument, $"invalid suspend mode '{target.SuspendMode}' (expected: oem | keep | off)");
            }
            else if (capabilities.SuspendMode is null)
            {
                if (!lenientSuspend)
                    return LedResult.Fail(LedErrorCodes.SuspendModeUnavailable, "suspend_mode attribute is missing or unsupported", previousState: previousState);
                suspendWarning = new LedError(LedErrorCodes.SuspendModeUnavailable, "suspend_mode attribute is missing or unsupported");
            }
            else if (!capabilities.SuspendMode.Advertised.Contains(parsedSuspend, StringComparer.Ordinal))
            {
                if (!lenientSuspend)
                    return LedResult.Fail(LedErrorCodes.ModeNotAdvertised, $"suspend mode '{parsedSuspend}' is not advertised (advertised: {string.Join(", ", capabilities.SuspendMode.Advertised)})", previousState: previousState);
                suspendWarning = new LedError(LedErrorCodes.ModeNotAdvertised, $"suspend mode '{parsedSuspend}' is not advertised (advertised: {string.Join(", ", capabilities.SuspendMode.Advertised)})");
            }
            else
            {
                targetSuspend = parsedSuspend;
            }
        }
        target = new LedDesiredState(targetBrightness, targetColor, target.SuspendMode);

        var targetIntensities = BuildIntensities(capabilities, targetColor);
        var colorChanged = !capabilities.MultiIntensity.SequenceEqual(targetIntensities);
        var brightnessChanged = capabilities.Brightness != targetBrightness;
        var suspendChanged = targetSuspend is not null && !string.Equals(preInspection.CurrentSuspendMode, targetSuspend, StringComparison.Ordinal);

        if (!colorChanged && !brightnessChanged && !suspendChanged)
        {
            if (saveState && !TrySaveState(target, out var saveError))
                return LedResult.Fail(LedErrorCodes.PersistenceFailed, $"failed to persist desired LED state: {saveError}", previousState: previousState);
            var noChangeApplied = suspendWarning is null
                ? target
                : new LedDesiredState(targetBrightness, targetColor, previousState.SuspendMode);
            return LedResult.Ok(noChangeApplied, previousState, false, suspendWarning);
        }

        var wroteColor = false;
        var wroteBrightness = false;
        var wroteSuspend = false;
        try
        {
            if (colorChanged)
            {
                _io.WriteAllText(_probe.PathFor(MultiIntensityPath), string.Join(" ", targetIntensities) + "\n");
                wroteColor = true;
            }
            if (brightnessChanged)
            {
                _io.WriteAllText(_probe.PathFor(BrightnessPath), targetBrightness + "\n");
                wroteBrightness = true;
            }
            if (suspendChanged && !lenientSuspend)
            {
                _io.WriteAllText(_probe.PathFor(HardwarePaths.SuspendMode), targetSuspend + "\n");
                wroteSuspend = true;
            }
        }
        catch (Exception ex)
        {
            var code = MapWriteException(ex);
            var rolledBack = TryRollback(preInspection, out var rollbackError);
            var message = $"failed to write LED attribute: {ex.Message}";
            message += rolledBack ? "; rolled back to previous LED state" : $"; rollback failed: {rollbackError}";
            return LedResult.Fail(code, message, appliedState: rolledBack ? previousState : null, previousState: previousState);
        }

        if (suspendChanged && lenientSuspend)
        {
            try
            {
                _io.WriteAllText(_probe.PathFor(HardwarePaths.SuspendMode), targetSuspend + "\n");
                wroteSuspend = true;
            }
            catch (Exception ex)
            {
                suspendWarning = new LedError(MapWriteException(ex), $"failed to write suspend_mode: {ex.Message}");
            }
        }

        var after = Inspect(_probe.Detect());
        string? mismatch = null;
        if (wroteColor && (after.State != LedInterfaceState.Ok || !after.Capabilities!.MultiIntensity.SequenceEqual(targetIntensities)))
            mismatch = $"multi_intensity expected '{string.Join(" ", targetIntensities)}'";
        else if (wroteBrightness && (after.State != LedInterfaceState.Ok || after.Capabilities!.Brightness != targetBrightness))
            mismatch = $"brightness expected '{targetBrightness}'";
        else if (wroteSuspend && (after.State != LedInterfaceState.Ok || !string.Equals(after.CurrentSuspendMode, targetSuspend, StringComparison.Ordinal)))
        {
            if (lenientSuspend)
            {
                suspendWarning = new LedError(
                    LedErrorCodes.ReadBackMismatch,
                    $"suspend_mode expected '{targetSuspend}' observed '{after.CurrentSuspendMode ?? after.ErrorMessage ?? "unparseable"}'");
                wroteSuspend = false;
            }
            else
            {
                mismatch = $"suspend_mode expected '{targetSuspend}'";
            }
        }
        if (mismatch is not null)
        {
            var observed = after.State == LedInterfaceState.Ok
                ? $"brightness={after.Capabilities!.Brightness}, multi_intensity={string.Join(" ", after.Capabilities.MultiIntensity)}, suspend_mode={after.CurrentSuspendMode ?? "null"}"
                : after.ErrorMessage ?? after.State.ToString();
            var rolledBack = TryRollback(preInspection, out var rollbackError);
            var message = $"read-back mismatch after LED write: {mismatch}; observed {observed}";
            message += rolledBack ? "; rolled back to previous LED state" : $"; rollback failed: {rollbackError}";
            return LedResult.Fail(LedErrorCodes.ReadBackMismatch, message, appliedState: rolledBack ? previousState : null, previousState: previousState);
        }

        if (saveState && !TrySaveState(target, out var persistError))
        {
            var rolledBack = TryRollback(preInspection, out var rollbackError);
            var message = $"failed to persist desired LED state: {persistError}";
            message += rolledBack ? "; rolled back to previous LED state" : $"; rollback failed: {rollbackError}";
            return LedResult.Fail(LedErrorCodes.PersistenceFailed, message, appliedState: rolledBack ? previousState : null, previousState: previousState);
        }

        var changed = colorChanged || brightnessChanged || wroteSuspend;
        var appliedState = suspendWarning is null
            ? target
            : new LedDesiredState(targetBrightness, targetColor, previousState.SuspendMode);
        return LedResult.Ok(appliedState, previousState, changed, suspendWarning);
    }

    private bool TryRollback(LedInspection previous, out string? error)
    {
        var target = previous.Capabilities!;
        var current = Inspect(_probe.Detect());
        var currentOk = current.State == LedInterfaceState.Ok;
        var needColor = !currentOk || !current.Capabilities!.MultiIntensity.SequenceEqual(target.MultiIntensity);
        var needBrightness = !currentOk || current.Capabilities!.Brightness != target.Brightness;
        var needSuspend = target.SuspendMode is not null &&
                          (!currentOk || !string.Equals(current.CurrentSuspendMode, previous.CurrentSuspendMode, StringComparison.Ordinal));
        try
        {
            if (needColor)
                _io.WriteAllText(_probe.PathFor(MultiIntensityPath), string.Join(" ", target.MultiIntensity) + "\n");
            if (needBrightness)
                _io.WriteAllText(_probe.PathFor(BrightnessPath), target.Brightness + "\n");
            if (needSuspend && previous.CurrentSuspendMode is not null)
                _io.WriteAllText(_probe.PathFor(HardwarePaths.SuspendMode), previous.CurrentSuspendMode + "\n");

            var after = Inspect(_probe.Detect());
            if (after.State == LedInterfaceState.Ok &&
                after.Capabilities!.Brightness == target.Brightness &&
                after.Capabilities.MultiIntensity.SequenceEqual(target.MultiIntensity) &&
                (target.SuspendMode is null || string.Equals(after.CurrentSuspendMode, previous.CurrentSuspendMode, StringComparison.Ordinal)))
            {
                error = null;
                return true;
            }
            error = after.State == LedInterfaceState.Ok
                ? $"observed brightness={after.Capabilities!.Brightness}, multi_intensity={string.Join(" ", after.Capabilities.MultiIntensity)}, suspend_mode={after.CurrentSuspendMode ?? "null"}"
                : after.ErrorMessage ?? after.State.ToString();
            return false;
        }
        catch (Exception ex)
        {
            error = $"{MapWriteException(ex)}: {ex.Message}";
            return false;
        }
    }

    private bool TrySaveState(LedDesiredState state, out string? error)
    {
        try
        {
            _stateStore.Save(state);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private LedInspection Inspect(HardwareSnapshot snapshot)
    {
        if (!snapshot.IsSupportedDevice)
            return new LedInspection(LedInterfaceState.UnsupportedDevice, null, null, null, snapshot.UnsupportedReason ?? "unsupported device");

        var led = HardwarePaths.Led;
        var maxBrightness = SysfsParsers.ParseInt(_probe.ReadText(led + "/max_brightness"), 1, int.MaxValue);
        var brightness = SysfsParsers.ParseInt(_probe.ReadText(led + "/brightness"), 0, int.MaxValue);
        var multiIndex = SysfsParsers.ParseWords(_probe.ReadText(led + "/multi_index"));
        var multiIntensity = SysfsParsers.ParseIntList(_probe.ReadText(led + "/multi_intensity"), 0, 255);
        var multiMax = SysfsParsers.ParseIntList(_probe.ReadText(led + "/multi_max_intensity"), 0, 255);

        if (maxBrightness is null || brightness is null || multiIndex.Length == 0 || multiIntensity is null || multiMax is null)
            return new LedInspection(LedInterfaceState.Unavailable, null, null, null, $"missing or malformed required attributes under {led}");

        if (brightness > maxBrightness ||
            multiIndex.Length != 3 ||
            multiIntensity.Length != 3 ||
            multiMax.Length != 3 ||
            multiIndex.Distinct(StringComparer.Ordinal).Count() != 3)
        {
            return new LedInspection(LedInterfaceState.Malformed, null, null, null, $"malformed LED attributes under {led}");
        }
        if (!multiIndex.All(channel => channel is "red" or "green" or "blue"))
            return new LedInspection(LedInterfaceState.UnsupportedValue, null, null, null, $"unsupported multi_index channels: '{string.Join(" ", multiIndex)}'");

        for (var i = 0; i < multiIntensity.Length; i++)
        {
            if (multiIntensity[i] > multiMax[i])
                return new LedInspection(LedInterfaceState.Malformed, null, null, null, "multi_intensity exceeds multi_max_intensity");
        }

        SuspendModeCapabilities? suspend = null;
        var suspendText = _probe.ReadText(HardwarePaths.SuspendMode);
        if (suspendText is not null)
        {
            var parsedSuspend = SysfsParsers.ParseSuspendMode(suspendText);
            if (parsedSuspend is null)
                return new LedInspection(LedInterfaceState.Malformed, null, null, null, $"malformed suspend_mode contents: '{suspendText}'");
            suspend = new SuspendModeCapabilities(HardwarePaths.SuspendMode, parsedSuspend.Advertised, parsedSuspend.Current);
        }

        var capabilities = new LedCapabilities(
            led,
            brightness.Value,
            maxBrightness.Value,
            multiIndex,
            multiIntensity,
            multiMax,
            suspend);
        var color = ColorFromCapabilities(capabilities);
        if (color is null)
            return new LedInspection(LedInterfaceState.UnsupportedValue, null, null, null, "cannot map multi_index to RGB");
        return new LedInspection(LedInterfaceState.Ok, capabilities, color, suspend?.Current, null);
    }

    private static LedColor? ColorFromCapabilities(LedCapabilities capabilities)
    {
        var red = -1;
        var green = -1;
        var blue = -1;
        for (var i = 0; i < capabilities.MultiIndex.Count; i++)
        {
            switch (capabilities.MultiIndex[i])
            {
                case "red":
                    red = capabilities.MultiIntensity[i];
                    break;
                case "green":
                    green = capabilities.MultiIntensity[i];
                    break;
                case "blue":
                    blue = capabilities.MultiIntensity[i];
                    break;
                default:
                    return null;
            }
        }
        return red < 0 || green < 0 || blue < 0 ? null : new LedColor(red, green, blue);
    }

    private static int[] BuildIntensities(LedCapabilities capabilities, LedColor color)
    {
        var clamped = LedColor.Clamp(color.Red, color.Green, color.Blue);
        var values = new int[capabilities.MultiIndex.Count];
        for (var i = 0; i < capabilities.MultiIndex.Count; i++)
        {
            var channel = capabilities.MultiIndex[i] switch
            {
                "red" => clamped.Red,
                "green" => clamped.Green,
                "blue" => clamped.Blue,
                _ => 0,
            };
            values[i] = Math.Clamp(channel, 0, capabilities.MultiMaxIntensity[i]);
        }
        return values;
    }

    private static LedResult InspectionFailure(LedInspection inspection)
    {
        var code = inspection.State switch
        {
            LedInterfaceState.UnsupportedDevice => LedErrorCodes.UnsupportedDevice,
            LedInterfaceState.Unavailable => LedErrorCodes.InterfaceUnavailable,
            LedInterfaceState.Malformed => LedErrorCodes.MalformedAttribute,
            LedInterfaceState.UnsupportedValue => LedErrorCodes.UnsupportedAttributeValue,
            _ => LedErrorCodes.WriteFailed,
        };
        return LedResult.Fail(code, inspection.ErrorMessage ?? inspection.State.ToString());
    }

    private static string MapWriteException(Exception ex)
    {
        if (ex is UnauthorizedAccessException)
            return LedErrorCodes.PermissionDenied;
        if (ex is IOException io)
        {
            var errno = io.HResult & 0xFFFF;
            return errno switch
            {
                1 or 13 => LedErrorCodes.PermissionDenied,
                22 => LedErrorCodes.InvalidArgument,
                16 => LedErrorCodes.Busy,
                110 => LedErrorCodes.Timeout,
                _ => LedErrorCodes.WriteFailed,
            };
        }
        return LedErrorCodes.WriteFailed;
    }

    private sealed record LedInspection(
        LedInterfaceState State,
        LedCapabilities? Capabilities,
        LedColor? CurrentColor,
        string? CurrentSuspendMode,
        string? ErrorMessage);
}
