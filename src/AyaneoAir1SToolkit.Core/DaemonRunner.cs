using System.Text.Json;

namespace AyaneoAir1SToolkit.Core;

public sealed class DaemonRunner
{
    public const string DefaultLockPath = "/run/ayaneo-toolkit/daemon.lock";
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromSeconds(5);

    private readonly ChargeController _charge;
    private readonly LedController _led;
    private readonly LimitStateStore _limitStore;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _lockTimeout;
    private readonly string _lockPath;
    private bool? _lastAcOnline;
    private bool? _lastLimitEnabled;

    public DaemonRunner() : this(new ChargeController(), new LedController(), new LimitStateStore(), () => DateTimeOffset.UtcNow, DefaultLockTimeout, DefaultLockPath)
    {
    }

    internal DaemonRunner(
        ChargeController charge,
        LedController led,
        LimitStateStore? limitStore = null,
        Func<DateTimeOffset>? clock = null,
        TimeSpan? lockTimeout = null,
        string? lockPath = null)
    {
        _charge = charge ?? throw new ArgumentNullException(nameof(charge));
        _led = led ?? throw new ArgumentNullException(nameof(led));
        _limitStore = limitStore ?? new LimitStateStore();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        if (lockTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(lockTimeout), "lock timeout must be positive");
        _lockTimeout = lockTimeout ?? DefaultLockTimeout;
        _lockPath = Path.GetFullPath(lockPath ?? _limitStore.StatePath + ".lock");
    }

    public DaemonStartupResult RunStartup()
    {
        var errors = new List<string>();
        var ledApplied = false;
        var chargeApplied = false;
        var limitEnforced = false;

        try
        {
            var ledResult = _led.ApplyPersisted();
            if (!ledResult.Success)
                errors.Add($"led apply failed: {ledResult.Error?.Code}: {ledResult.Error?.Message}");
            else
            {
                ledApplied = ledResult.Changed;
                if (ledResult.Warning is not null)
                    errors.Add($"led suspend apply warning: {ledResult.Warning.Code}: {ledResult.Warning.Message}");
            }
        }
        catch (Exception ex)
        {
            errors.Add($"led apply error: {ex.Message}");
        }

        ChargeStatus? chargeStatus = null;
        try
        {
            chargeStatus = _charge.GetStatus();
            _lastAcOnline = chargeStatus.Snapshot.Battery.AcOnline;
        }
        catch (Exception ex)
        {
            errors.Add($"charge status error: {ex.Message}");
        }

        ChargingLimitState? limit = null;
        string? limitError = null;
        try
        {
            limit = _limitStore.Load();
        }
        catch (Exception ex)
        {
            limitError = ex.Message;
            errors.Add($"limit state error: {ex.Message}");
        }

        if (limitError is not null)
        {
            _lastLimitEnabled = null;
            TryFailSafeAuto(chargeStatus, errors);
            return new DaemonStartupResult(ledApplied, chargeApplied, false, errors);
        }

        var limitEnabled = limit?.Enabled == true;
        _lastLimitEnabled = limitEnabled;
        if (limitEnabled)
        {
            EvaluateLimit(chargeStatus, limit!, errors);
            limitEnforced = true;
        }
        else
        {
            try
            {
                var chargeResult = _charge.ApplyPersisted();
                if (!chargeResult.Success)
                    errors.Add($"charge apply failed: {chargeResult.Error?.Code}: {chargeResult.Error?.Message}");
                else
                    chargeApplied = chargeResult.Changed;
            }
            catch (Exception ex)
            {
                errors.Add($"charge apply error: {ex.Message}");
            }
        }

        return new DaemonStartupResult(ledApplied, chargeApplied, limitEnforced, errors);
    }

    public DaemonTickResult RunTick()
    {
        var timestamp = _clock();
        var errors = new List<string>();
        var action = "none";
        var ledReapplied = false;
        bool? acOnline = null;
        var limitEnabled = false;
        var limitError = false;

        try
        {
            ChargeStatus? chargeStatus = null;
            try
            {
                chargeStatus = _charge.GetStatus();
                acOnline = chargeStatus.Snapshot.Battery.AcOnline;
            }
            catch (Exception ex)
            {
                errors.Add($"charge status error: {ex.Message}");
            }

            ChargingLimitState? limit = null;
            string? limitLoadError = null;
            try
            {
                limit = _limitStore.Load();
            }
            catch (Exception ex)
            {
                limitLoadError = ex.Message;
                limitError = true;
                errors.Add($"limit state error: {ex.Message}");
            }
            limitEnabled = limitError ? false : limit?.Enabled == true;

            var acTransition = acOnline is not null && _lastAcOnline is not null && acOnline != _lastAcOnline;
            if (acTransition)
            {
                try
                {
                    var ledResult = _led.ApplyPersisted();
                    if (!ledResult.Success)
                        errors.Add($"led reapply failed: {ledResult.Error?.Code}: {ledResult.Error?.Message}");
                    else
                    {
                        ledReapplied = true;
                        if (ledResult.Warning is not null)
                            errors.Add($"led suspend reapply warning: {ledResult.Warning.Code}: {ledResult.Warning.Message}");
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"led reapply error: {ex.Message}");
                }

                if (!limitEnabled && !limitError)
                {
                    try
                    {
                        var manualResult = _charge.ApplyPersisted();
                        if (!manualResult.Success)
                            errors.Add($"manual charge reapply failed: {manualResult.Error?.Code}: {manualResult.Error?.Message}");
                        else if (manualResult.Changed)
                            action = "manual-charge-reapplied";
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"manual charge reapply error: {ex.Message}");
                    }
                }
            }
            if (acOnline is not null)
                _lastAcOnline = acOnline;

            if (limitError)
            {
                action = "limit-state-error";
                TryFailSafeAuto(chargeStatus, errors);
            }
            else if (limitEnabled)
            {
                var policyAction = EvaluateLimit(chargeStatus, limit!, errors);
                if (action == "manual-charge-reapplied")
                    action = $"{action}+{policyAction}";
                else
                    action = policyAction;
            }
            else
            {
                if (_lastLimitEnabled == true)
                {
                    try
                    {
                        var manualResult = _charge.ApplyPersisted();
                        if (!manualResult.Success)
                            errors.Add($"manual charge restore failed: {manualResult.Error?.Code}: {manualResult.Error?.Message}");
                        else
                            action = manualResult.Changed ? "manual-charge-restored" : "limit-disabled";
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"manual charge restore error: {ex.Message}");
                        action = "limit-disabled-error";
                    }
                }
                else if (action == "none")
                {
                    action = "limit-disabled";
                }
                _lastLimitEnabled = false;
            }

            if (limitEnabled && !limitError)
                _lastLimitEnabled = true;
        }
        catch (Exception ex)
        {
            errors.Add($"tick error: {ex.Message}");
        }

        return new DaemonTickResult(timestamp, acOnline, limitEnabled, action, ledReapplied, errors);
    }

    public DaemonRunResult Run(
        CancellationToken cancellationToken,
        TimeSpan? interval = null,
        int? maxTicks = null,
        TextWriter? log = null)
    {
        var effectiveInterval = interval ?? DefaultInterval;
        if (effectiveInterval < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), "interval must not be negative");
        if (effectiveInterval == TimeSpan.Zero && maxTicks is null)
            throw new ArgumentOutOfRangeException(nameof(interval), "interval must be positive for an unbounded daemon run");
        if (maxTicks is < 0)
            throw new ArgumentOutOfRangeException(nameof(maxTicks), "maxTicks must not be negative");

        using var lockStream = ExclusiveFileLock.TryAcquire(_lockPath, _lockTimeout, out var lockError);
        if (lockStream is null)
            return new DaemonRunResult(false, lockError, 0, Array.Empty<string>());

        var allErrors = new List<string>();
        var startup = RunStartup();
        allErrors.AddRange(startup.Errors);
        WriteLog(log, new
        {
            timestamp = _clock(),
            type = "startup",
            ledApplied = startup.LedApplied,
            chargeApplied = startup.ChargeApplied,
            limitEnforced = startup.LimitEnforced,
            errors = startup.Errors,
        });

        var ticks = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (maxTicks is not null && ticks >= maxTicks)
                break;
            var tick = RunTick();
            ticks++;
            allErrors.AddRange(tick.Errors);
            WriteLog(log, new
            {
                timestamp = tick.Timestamp,
                type = "tick",
                acOnline = tick.AcOnline,
                limitEnabled = tick.LimitEnabled,
                action = tick.Action,
                ledReapplied = tick.LedReapplied,
                errors = tick.Errors,
            });
            if (maxTicks is not null && ticks >= maxTicks)
                break;
            if (effectiveInterval > TimeSpan.Zero)
            {
                if (cancellationToken.WaitHandle.WaitOne(effectiveInterval))
                    break;
            }
            else
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        WriteLog(log, new { timestamp = _clock(), type = "shutdown", ticks, errors = allErrors });
        return new DaemonRunResult(true, null, ticks, allErrors);
    }

    private string EvaluateLimit(ChargeStatus? status, ChargingLimitState limit, List<string> errors)
    {
        if (status is null)
        {
            errors.Add("limit policy: charge status unavailable");
            return "limit-status-unavailable";
        }
        if (status.InterfaceState != ChargeInterfaceState.Ok)
        {
            errors.Add($"limit policy: charge interface {status.InterfaceState}: {status.InterfaceError}");
            return "limit-interface-unavailable";
        }

        var acOnline = status.Snapshot.Battery.AcOnline;
        var capacity = status.Snapshot.Battery.Capacity;
        var current = status.ActiveMode;

        if (acOnline != true)
        {
            if (current == ChargeMode.InhibitCharge)
            {
                if (TryManagedMode(ChargeMode.Auto, errors, "limit-ac-offline-auto"))
                    return "limit-ac-offline-auto";
                return "limit-ac-offline-auto-failed";
            }
            return "limit-ac-offline-noop";
        }

        if (capacity is null)
        {
            errors.Add("limit policy: battery capacity unavailable");
            if (current == ChargeMode.InhibitCharge)
            {
                if (TryManagedMode(ChargeMode.Auto, errors, "limit-capacity-unavailable-auto"))
                    return "limit-capacity-unavailable-auto";
                return "limit-capacity-unavailable-auto-failed";
            }
            return "limit-capacity-unavailable";
        }

        if (capacity >= limit.UpperPercent)
        {
            if (current == ChargeMode.InhibitCharge)
                return "limit-hold-inhibit";
            try
            {
                var result = _charge.SetModeManaged(ChargeMode.InhibitCharge);
                if (result.Success)
                    return result.Changed ? "limit-set-inhibit" : "limit-hold-inhibit";
                errors.Add($"limit inhibit failed: {result.Error?.Code}: {result.Error?.Message}");
                TryFailSafeAuto(status, errors);
                return "limit-inhibit-failed";
            }
            catch (Exception ex)
            {
                errors.Add($"limit inhibit error: {ex.Message}");
                TryFailSafeAuto(status, errors);
                return "limit-inhibit-error";
            }
        }

        if (capacity <= limit.LowerPercent)
        {
            if (current == ChargeMode.Auto)
                return "limit-hold-auto";
            try
            {
                var result = _charge.SetModeManaged(ChargeMode.Auto);
                if (result.Success)
                    return result.Changed ? "limit-set-auto" : "limit-hold-auto";
                errors.Add($"limit auto failed: {result.Error?.Code}: {result.Error?.Message}");
                return "limit-auto-failed";
            }
            catch (Exception ex)
            {
                errors.Add($"limit auto error: {ex.Message}");
                return "limit-auto-error";
            }
        }

        return "limit-hold-between";
    }

    private bool TryManagedMode(ChargeMode mode, List<string> errors, string context)
    {
        try
        {
            var result = _charge.SetModeManaged(mode);
            if (result.Success)
                return true;
            errors.Add($"{context} failed: {result.Error?.Code}: {result.Error?.Message}");
            return false;
        }
        catch (Exception ex)
        {
            errors.Add($"{context} error: {ex.Message}");
            return false;
        }
    }

    private void TryFailSafeAuto(ChargeStatus? status, List<string> errors)
    {
        if (status is null || status.InterfaceState != ChargeInterfaceState.Ok)
            return;
        if (status.ActiveMode == ChargeMode.Auto)
            return;
        TryManagedMode(ChargeMode.Auto, errors, "fail-safe-auto");
    }

    private static void WriteLog(TextWriter? log, object entry)
    {
        if (log is null)
            return;
        try
        {
            log.WriteLine(JsonSerializer.Serialize(entry));
            log.Flush();
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
