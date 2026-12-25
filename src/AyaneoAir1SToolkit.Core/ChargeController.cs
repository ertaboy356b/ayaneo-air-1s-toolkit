namespace AyaneoAir1SToolkit.Core;

internal interface ISysfsFileSystem
{
    void WriteAllText(string path, string contents);
}

internal sealed class RealSysfsFileSystem : ISysfsFileSystem
{
    public void WriteAllText(string path, string contents) => File.WriteAllText(path, contents);
}

public sealed class ChargeController
{
    public const string DefaultLockPath = "/run/ayaneo-toolkit/charge.lock";
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly HardwareProbe _probe;
    private readonly ISysfsFileSystem _io;
    private readonly ChargeStateStore _stateStore;
    private readonly LimitStateStore _limitStore;
    private readonly TimeSpan _operationTimeout;
    private readonly string _lockPath;

    public ChargeController() : this(new HardwareProbe(), new RealSysfsFileSystem(), new ChargeStateStore(), DefaultTimeout, DefaultLockPath, new LimitStateStore())
    {
    }

    internal ChargeController(
        HardwareProbe probe,
        ISysfsFileSystem? io = null,
        ChargeStateStore? stateStore = null,
        TimeSpan? operationTimeout = null,
        string? lockPath = null,
        LimitStateStore? limitStore = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _io = io ?? new RealSysfsFileSystem();
        _stateStore = stateStore ?? new ChargeStateStore();
        _limitStore = limitStore ?? new LimitStateStore(Path.Combine(
            Path.GetDirectoryName(_stateStore.StatePath) ?? Path.GetTempPath(),
            "limit-state.json"));
        if (operationTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(operationTimeout), "timeout must be positive");
        _operationTimeout = operationTimeout ?? DefaultTimeout;
        _lockPath = Path.GetFullPath(lockPath ?? _stateStore.StatePath + ".lock");
    }

    public ChargeResult SetMode(ChargeMode mode) =>
        ExecuteLocked(() => CheckManualChargeAllowed() ?? SetModeUnderLock(mode, saveState: true));

    internal ChargeResult SetModeManaged(ChargeMode mode) =>
        ExecuteLocked(() => SetModeUnderLock(mode, saveState: false));

    public ChargeResult Toggle() => ExecuteLocked(() =>
    {
        var manualBlock = CheckManualChargeAllowed();
        if (manualBlock is not null)
            return manualBlock;
        var snapshot = _probe.Detect();
        var inspection = Inspect(snapshot);
        if (inspection.State != ChargeInterfaceState.Ok)
            return InspectionFailure(inspection);
        var target = inspection.Current == ChargeMode.Auto ? ChargeMode.InhibitCharge : ChargeMode.Auto;
        return SetModeUnderLock(target, saveState: true);
    });

    public ChargeResult ApplyPersisted() => ExecuteLocked(() =>
    {
        var manualBlock = CheckManualChargeAllowed();
        if (manualBlock is not null)
            return manualBlock;
        ChargeMode? persisted;
        try
        {
            persisted = _stateStore.Load();
        }
        catch (Exception ex)
        {
            return ChargeResult.Fail(ChargeErrorCodes.PersistenceFailed, $"failed to read persisted state: {ex.Message}");
        }
        return persisted is null
            ? ChargeResult.Ok(null, null, false)
            : SetModeUnderLock(persisted.Value, saveState: false);
    });

    public ChargeResult ClearPersistedState() => ExecuteLocked(() =>
    {
        try
        {
            _stateStore.Clear();
            return ChargeResult.Ok(null, null, false);
        }
        catch (Exception ex)
        {
            return ChargeResult.Fail(ChargeErrorCodes.PersistenceFailed, $"failed to clear persisted state: {ex.Message}");
        }
    });

    public ChargeStatus GetStatus()
    {
        var snapshot = _probe.Detect();
        var inspection = Inspect(snapshot);
        ChargeMode? persisted = null;
        string? persistenceError = null;
        try
        {
            persisted = _stateStore.Load();
        }
        catch (Exception ex)
        {
            persistenceError = ex.Message;
        }
        var guard = EvaluateEnableGuard(snapshot);
        var limitManaged = false;
        string? limitError = null;
        try
        {
            limitManaged = _limitStore.Load()?.Enabled == true;
        }
        catch (Exception ex)
        {
            limitError = ex.Message;
        }
        return new ChargeStatus(
            snapshot,
            inspection.State,
            inspection.Current,
            inspection.Capabilities,
            inspection.ErrorMessage,
            guard.CanEnable,
            guard.Code,
            guard.Message,
            persisted,
            persistenceError,
            limitManaged,
            limitError);
    }

    private ChargeResult? CheckManualChargeAllowed()
    {
        try
        {
            var limit = _limitStore.Load();
            if (limit?.Enabled == true)
                return ChargeResult.Fail(
                    ChargeErrorCodes.ManagedByChargingLimit,
                    "charge behaviour is managed by the active charging limit; disable the charging limit first");
        }
        catch (Exception ex)
        {
            return ChargeResult.Fail(
                ChargeErrorCodes.PersistenceFailed,
                $"failed to read charging limit state: {ex.Message}");
        }
        return null;
    }

    private ChargeResult ExecuteLocked(Func<ChargeResult> action)
    {
        using var lockStream = ExclusiveFileLock.TryAcquire(_lockPath, _operationTimeout, out var lockError);
        if (lockStream is null)
            return ChargeResult.Fail(ChargeErrorCodes.Timeout, lockError!);
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            return ChargeResult.Fail(ChargeErrorCodes.WriteFailed, $"unexpected charge operation error: {ex.Message}");
        }
    }

    private ChargeResult SetModeUnderLock(ChargeMode mode, bool saveState)
    {
        var snapshot = _probe.Detect();
        var inspection = Inspect(snapshot);
        if (inspection.State != ChargeInterfaceState.Ok)
            return InspectionFailure(inspection);

        var previous = inspection.Current!.Value;
        var capabilities = inspection.Capabilities!;
        if (mode == previous)
        {
            if (saveState && !TrySaveState(mode, out var idempotentSaveError))
                return ChargeResult.Fail(ChargeErrorCodes.PersistenceFailed, $"failed to persist desired mode: {idempotentSaveError}", previousMode: previous);
            return ChargeResult.Ok(mode, previous, false);
        }

        var token = mode.ToSysfsToken();
        if (!capabilities.Advertised.Contains(token, StringComparer.Ordinal))
            return ChargeResult.Fail(
                ChargeErrorCodes.ModeNotAdvertised,
                $"requested mode '{token}' is not advertised (advertised: {string.Join(", ", capabilities.Advertised)})",
                previousMode: previous);

        if (mode == ChargeMode.InhibitCharge)
        {
            if (!capabilities.SupportsInhibitCharge)
                return ChargeResult.Fail(
                    ChargeErrorCodes.ModeNotAdvertised,
                    "interface does not advertise both auto and inhibit-charge",
                    previousMode: previous);
            var guard = EvaluateEnableGuard(snapshot);
            if (!guard.CanEnable)
                return ChargeResult.Fail(guard.Code!, guard.Message!, previousMode: previous);
        }

        var chargePath = _probe.PathFor(HardwarePaths.ChargeBehaviour);
        try
        {
            _io.WriteAllText(chargePath, mode.ToWriteContents());
        }
        catch (Exception ex)
        {
            var code = MapWriteException(ex);
            var rolledBack = TryRollback(previous, out var rollbackError);
            var message = $"failed to write charge_behaviour: {ex.Message}";
            message += rolledBack
                ? $"; rolled back to '{previous.ToSysfsToken()}'"
                : $"; rollback failed: {rollbackError}";
            return ChargeResult.Fail(code, message, appliedMode: rolledBack ? previous : null, previousMode: previous);
        }

        var after = _probe.Detect();
        var afterInspection = Inspect(after);
        var observed = afterInspection.State == ChargeInterfaceState.Ok ? afterInspection.Current : null;
        if (observed != mode)
        {
            var rolledBack = TryRollback(previous, out var rollbackError);
            var observedText = observed?.ToSysfsToken() ?? afterInspection.ErrorMessage ?? "unparseable";
            var message = $"read-back mismatch after writing '{token}': observed '{observedText}'";
            message += rolledBack
                ? $"; rolled back to '{previous.ToSysfsToken()}'"
                : $"; rollback failed: {rollbackError}";
            return ChargeResult.Fail(
                ChargeErrorCodes.ReadBackMismatch,
                message,
                appliedMode: rolledBack ? previous : null,
                previousMode: previous);
        }

        if (saveState && !TrySaveState(mode, out var saveError))
        {
            var rolledBack = TryRollback(previous, out var rollbackError);
            var message = $"failed to persist desired mode: {saveError}";
            message += rolledBack
                ? $"; rolled back to '{previous.ToSysfsToken()}'"
                : $"; rollback failed: {rollbackError}";
            return ChargeResult.Fail(
                ChargeErrorCodes.PersistenceFailed,
                message,
                appliedMode: rolledBack ? previous : null,
                previousMode: previous);
        }

        return ChargeResult.Ok(mode, previous, true);
    }

    private bool TryRollback(ChargeMode previous, out string? error)
    {
        var current = Inspect(_probe.Detect());
        if (current.State == ChargeInterfaceState.Ok && current.Current == previous)
        {
            error = null;
            return true;
        }
        try
        {
            _io.WriteAllText(_probe.PathFor(HardwarePaths.ChargeBehaviour), previous.ToWriteContents());
            var after = _probe.Detect();
            var inspection = Inspect(after);
            if (inspection.State == ChargeInterfaceState.Ok && inspection.Current == previous)
            {
                error = null;
                return true;
            }
            error = inspection.State == ChargeInterfaceState.Ok
                ? $"observed '{inspection.Current?.ToSysfsToken()}'"
                : inspection.ErrorMessage ?? inspection.State.ToString();
            return false;
        }
        catch (Exception ex)
        {
            error = $"{MapWriteException(ex)}: {ex.Message}";
            return false;
        }
    }

    private bool TrySaveState(ChargeMode mode, out string? error)
    {
        try
        {
            _stateStore.Save(mode);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private ChargeInspection Inspect(HardwareSnapshot snapshot)
    {
        if (!snapshot.IsSupportedDevice)
            return new ChargeInspection(ChargeInterfaceState.UnsupportedDevice, null, null, snapshot.UnsupportedReason ?? "unsupported device");

        var raw = _probe.ReadText(HardwarePaths.ChargeBehaviour);
        if (raw is null)
            return new ChargeInspection(ChargeInterfaceState.Unavailable, null, null, $"missing or unreadable {HardwarePaths.ChargeBehaviour}");

        var parsed = SysfsParsers.ParseChargeBehaviour(raw);
        if (parsed is null)
            return new ChargeInspection(ChargeInterfaceState.Malformed, null, null, $"malformed charge_behaviour contents: '{raw}'");

        if (!ChargeModes.TryParse(parsed.Current, out var current))
            return new ChargeInspection(ChargeInterfaceState.UnsupportedValue, null, null, $"active charge behaviour '{parsed.Current}' is not a supported mode (expected auto|inhibit-charge)");

        var capabilities = new ChargeCapabilities(
            HardwarePaths.ChargeBehaviour,
            parsed.Advertised,
            parsed.Current,
            parsed.SupportsInhibitCharge);
        return new ChargeInspection(ChargeInterfaceState.Ok, current, capabilities, null);
    }

    private static ChargeResult InspectionFailure(ChargeInspection inspection)
    {
        var code = inspection.State switch
        {
            ChargeInterfaceState.UnsupportedDevice => ChargeErrorCodes.UnsupportedDevice,
            ChargeInterfaceState.Unavailable => ChargeErrorCodes.InterfaceUnavailable,
            ChargeInterfaceState.Malformed => ChargeErrorCodes.MalformedAttribute,
            ChargeInterfaceState.UnsupportedValue => ChargeErrorCodes.UnsupportedAttributeValue,
            _ => ChargeErrorCodes.WriteFailed,
        };
        return ChargeResult.Fail(code, inspection.ErrorMessage ?? inspection.State.ToString());
    }

    private static (bool CanEnable, string? Code, string? Message) EvaluateEnableGuard(HardwareSnapshot snapshot)
    {
        if (snapshot.Battery.AcOnline != true)
            return (false, ChargeErrorCodes.AcOffline, "AC must be online to enable inhibit-charge");

        var threshold = ChargeSafety.LowBatteryThresholdPercent;
        if (snapshot.Battery.Capacity is null)
            return (false, ChargeErrorCodes.LowBattery, $"battery capacity unavailable; refusing to enable inhibit-charge without capacity >= {threshold}%");

        if (snapshot.Battery.Capacity < threshold)
            return (false, ChargeErrorCodes.LowBattery, $"battery capacity {snapshot.Battery.Capacity}% is below {threshold}% threshold; refusing to enable inhibit-charge");

        return (true, null, null);
    }

    private static string MapWriteException(Exception ex)
    {
        if (ex is UnauthorizedAccessException)
            return ChargeErrorCodes.PermissionDenied;
        if (ex is IOException io)
        {
            var errno = io.HResult & 0xFFFF;
            return errno switch
            {
                1 or 13 => ChargeErrorCodes.PermissionDenied,
                22 => ChargeErrorCodes.InvalidArgument,
                16 => ChargeErrorCodes.Busy,
                110 => ChargeErrorCodes.Timeout,
                _ => ChargeErrorCodes.WriteFailed,
            };
        }
        return ChargeErrorCodes.WriteFailed;
    }

    private sealed record ChargeInspection(
        ChargeInterfaceState State,
        ChargeMode? Current,
        ChargeCapabilities? Capabilities,
        string? ErrorMessage);
}
