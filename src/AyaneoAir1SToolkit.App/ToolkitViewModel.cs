using AyaneoAir1SToolkit.Core;

namespace AyaneoAir1SToolkit.App;

public sealed record UiOperationResult(bool Success, bool Changed, string? ErrorCode, string? Message);

public sealed class ToolkitViewModel
{
    private readonly ChargeController _charge;
    private readonly LedController _led;
    private readonly LimitController _limit;
    private readonly DaemonProbe _daemonProbe;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string[] _ledSuspendModesAdvertised = Array.Empty<string>();

    public bool ManualBypassGatePassed => true;
    public bool DeviceSupported { get; private set; }
    public string DeviceText { get; private set; } = "Not loaded";
    public string BatteryText { get; private set; } = "Battery: —";
    public BatteryMetrics BatteryMetrics { get; private set; } = BatteryMetrics.Empty;
    public string BatteryPercentText => BatteryMetrics.BatteryPercentText;
    public string BatteryPowerText => BatteryMetrics.PowerText;
    public string BatteryChargeRateText => BatteryMetrics.ChargeRateText;
    public string ChargeText { get; private set; } = "Charge behaviour: —";
    public DaemonStatus DaemonStatus { get; private set; } = DaemonStatus.Unknown();
    public const string LimitInactiveWarning = "Limit inactive: background service not running";
    public bool ShowLimitDaemonWarning => LimitEnabled && DaemonStatus.State != DaemonRunningState.Running;
    public string LimitDaemonWarning => ShowLimitDaemonWarning ? LimitInactiveWarning : "";
    public string LedText { get; private set; } = "LED: —";
    public string PersistedText { get; private set; } = "Persisted state: —";
    public string StatusError { get; private set; } = "";
    public string LastOperationMessage { get; private set; } = "";
    public string LastOperationError { get; private set; } = "";
    public string? LastOperationErrorCode { get; private set; }
    public bool LedAvailable { get; private set; }
    public int LedBrightness { get; private set; }
    public int LedMaxBrightness { get; private set; } = 255;
    public LedColor LedColor { get; private set; } = new(0, 0, 0);
    public string? LedCurrentSuspendMode { get; private set; }
    public string LedSuspendModesText { get; private set; } = "—";
    public bool SuspendModeControlEnabled => DeviceSupported && LedAvailable &&
        _ledSuspendModesAdvertised.Contains("oem", StringComparer.Ordinal) &&
        _ledSuspendModesAdvertised.Contains("off", StringComparer.Ordinal);
    public string SuspendModeNote => "suspend_mode is root-only / privileged mechanism pending; non-root writes return permission-denied (no non-root claim).";
    public bool LimitEnabled { get; private set; }
    public bool LimitManaged => LimitEnabled;
    public int LimitUpperPercent { get; private set; } = ChargingLimitRules.DefaultUpperPercent;
    public int LimitLowerPercent { get; private set; } = ChargingLimitRules.DefaultLowerPercent;
    public string LimitError { get; private set; } = "";
    public string LimitExplanation => "Charging limit uses charge-behaviour token control; battery effect/true bypass is unverified pending lower-SoC validation.";
    public ChargeMode? CurrentChargeMode { get; private set; }
    public bool ChargeInterfaceAvailable { get; private set; }
    public bool CanUseLed => DeviceSupported && LedAvailable;
    public bool CanUseLimit => DeviceSupported;
    public bool CanChangeManualCharge =>
        DeviceSupported && ChargeInterfaceAvailable && !LimitEnabled;
    public string ManualBypassGateText => LimitEnabled
        ? "Locked by Charge Limit — charging limit wins; disable Charge Limit for manual Bypass Charging"
        : "Charge-behaviour token control only — true bypass/battery effect unverified (lower-SoC validation deferred)";

    public static ToolkitViewModel CreateDefault() =>
        new(new ChargeController(), new LedController(), new LimitController());

    internal ToolkitViewModel(
        ChargeController charge,
        LedController led,
        LimitController limit,
        DaemonProbe? daemonProbe = null)
    {
        _charge = charge ?? throw new ArgumentNullException(nameof(charge));
        _led = led ?? throw new ArgumentNullException(nameof(led));
        _limit = limit ?? throw new ArgumentNullException(nameof(limit));
        _daemonProbe = daemonProbe ?? new DaemonProbe();
    }

    public async Task<UiOperationResult> RefreshAsync()
    {
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                RefreshCore();
                return new UiOperationResult(true, false, null, StatusError == "" ? null : StatusError);
            });
        }
        catch (Exception ex)
        {
            return Fail("refresh-error", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Polling path: refresh ONLY battery metrics without updating LED/limit/charge
    /// form state or touching persisted settings. Skips when another operation holds
    /// the gate (no overlapping requests/busy interference).
    /// </summary>
    public async Task<UiOperationResult> RefreshMetricsAsync()
    {
        if (!await _gate.WaitAsync(0))
            return new UiOperationResult(true, false, null, null);
        try
        {
            return await Task.Run(() =>
            {
                var status = _charge.GetStatus();
                ApplyMetrics(status.Snapshot.Battery);
                // Refresh live charge/limit/daemon state so post-daemon-tick charge
                // behaviour and Bypass checkbox update without overwriting form values.
                CurrentChargeMode = status.ActiveMode;
                ChargeInterfaceAvailable = status.InterfaceState == ChargeInterfaceState.Ok;
                ChargeText = status.InterfaceState == ChargeInterfaceState.Ok && status.ActiveMode is not null
                    ? $"Charge behaviour: {status.ActiveMode.Value.ToSysfsToken()} (advertised: {string.Join(", ", status.Capabilities?.Advertised ?? Array.Empty<string>())})"
                    : $"Charge behaviour: unavailable ({status.InterfaceError ?? status.InterfaceState.ToString()})";
                try
                {
                    var limitStatus = _limit.GetStatus();
                    if (limitStatus.PersistenceError is null)
                        LimitEnabled = limitStatus.State.Enabled;
                }
                catch
                {
                    // Best-effort live limit state; keep previous enabled state on error.
                }
                DaemonStatus = ProbeDaemon();
                return new UiOperationResult(true, false, null, null);
            });
        }
        catch (Exception ex)
        {
            // Polling must not overwrite the operation message/error or existing metrics.
            return new UiOperationResult(false, false, "metrics-error", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UiOperationResult> ApplyLedAsync(bool on, int? brightness, int red, int green, int blue)
    {
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                // On with blank/zero brightness means "default to max when off" (Core semantics), not explicit off.
                var effectiveBrightness = on && (brightness is null || brightness <= 0) ? null : brightness;
                var result = _led.Set(new LedSetRequest(
                    On: on,
                    Brightness: effectiveBrightness,
                    Color: new LedColor(red, green, blue)));
                RefreshCore();
                if (!result.Success)
                    return Fail(result.Error?.Code ?? "error", result.Error?.Message ?? "LED operation failed");
                var message = result.Warning is null
                    ? "LED settings applied"
                    : $"LED settings applied with warning: {result.Warning.Code}: {result.Warning.Message}";
                LastOperationError = "";
                LastOperationErrorCode = null;
                LastOperationMessage = message;
                return new UiOperationResult(true, result.Changed, null, message);
            });
        }
        catch (Exception ex)
        {
            return Fail("led-error", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UiOperationResult> SetLedSuspendModeAsync(bool off)
    {
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                if (!SuspendModeControlEnabled)
                    return Fail("suspend-mode-unavailable", "suspend_mode is unavailable or does not advertise oem/off");
                var result = _led.Set(new LedSetRequest(SuspendMode: off ? "off" : "oem"));
                RefreshCore();
                if (!result.Success)
                    return Fail(result.Error?.Code ?? "error", result.Error?.Message ?? "LED sleep mode failed");
                LastOperationError = "";
                LastOperationErrorCode = null;
                LastOperationMessage = off ? "Sleep mode LED off" : "Sleep mode LED default";
                return new UiOperationResult(true, result.Changed, null, LastOperationMessage);
            });
        }
        catch (Exception ex)
        {
            return Fail("led-error", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UiOperationResult> SetManualChargeAsync(ChargeMode mode)
    {
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var limitStatus = _limit.GetStatus();
                if (limitStatus.PersistenceError is not null)
                    return Fail("persistence-failed", $"failed to read charging limit state: {limitStatus.PersistenceError}");
                if (limitStatus.State.Enabled)
                    return Fail("managed-by-charging-limit", "Locked by Charge Limit — charging limit wins");
                var result = _charge.SetMode(mode);
                RefreshCore();
                if (!result.Success)
                    return Fail(result.Error?.Code ?? "error", result.Error?.Message ?? "Charge operation failed");
                LastOperationError = "";
                LastOperationErrorCode = null;
                LastOperationMessage = $"Charge behaviour set to {result.AppliedMode?.ToSysfsToken() ?? "unknown"}";
                return new UiOperationResult(true, result.Changed, null, LastOperationMessage);
            });
        }
        catch (Exception ex)
        {
            return Fail("charge-error", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<UiOperationResult> ApplyLimitAsync(bool enabled, int upperPercent, int lowerPercent)
    {
        await _gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var requested = new ChargingLimitState(enabled, upperPercent, lowerPercent);
                if (!ChargingLimitRules.Validate(requested, out var validationError))
                    return Fail(LimitErrorCodes.InvalidThresholds, validationError ?? "invalid charging limit thresholds");

                var changed = false;
                if (enabled)
                {
                    var result = _limit.Enable(upperPercent, lowerPercent);
                    if (!result.Success)
                        return Fail(result.Error?.Code ?? "error", result.Error?.Message ?? "Limit operation failed");
                    changed = result.Changed;
                }
                else
                {
                    // Disable before changing thresholds: never persist a still-enabled limit with new thresholds.
                    var disable = _limit.Disable();
                    if (!disable.Success)
                        return Fail(disable.Error?.Code ?? "error", disable.Error?.Message ?? "Limit disable failed");
                    changed |= disable.Changed;
                    var set = _limit.SetThresholds(upperPercent, lowerPercent);
                    if (!set.Success)
                        return Fail(set.Error?.Code ?? "error", set.Error?.Message ?? "Limit threshold save failed");
                    changed |= set.Changed;
                }

                RefreshCore();
                LastOperationError = "";
                LastOperationErrorCode = null;
                LastOperationMessage = $"Charge Limit {(enabled ? "on" : "off")}: upper {upperPercent}% / lower {lowerPercent}%";
                return new UiOperationResult(true, changed, null, LastOperationMessage);
            });
        }
        catch (Exception ex)
        {
            return Fail("limit-error", ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void RefreshCore()
    {
        var errors = new List<string>();
        var persistedParts = new List<string>();

        ChargeStatus? chargeStatus = null;
        try
        {
            chargeStatus = _charge.GetStatus();
        }
        catch (Exception ex)
        {
            errors.Add($"charge status error: {ex.Message}");
        }

        LedStatus? ledStatus = null;
        try
        {
            ledStatus = _led.GetStatus();
        }
        catch (Exception ex)
        {
            errors.Add($"LED status error: {ex.Message}");
        }

        LimitStatus? limitStatus = null;
        try
        {
            limitStatus = _limit.GetStatus();
        }
        catch (Exception ex)
        {
            errors.Add($"limit status error: {ex.Message}");
        }

        if (chargeStatus is not null)
        {
            var snapshot = chargeStatus.Snapshot;
            DeviceSupported = snapshot.IsSupportedDevice;
            DeviceText = snapshot.IsSupportedDevice
                ? $"{snapshot.Device.SysVendor} {snapshot.Device.ProductName} ({snapshot.Device.BoardName})"
                : $"Unsupported: {snapshot.UnsupportedReason ?? "unknown device"}";
            BatteryText = snapshot.Battery.Capacity is null
                ? "Battery: unavailable"
                : $"Battery: {snapshot.Battery.Capacity}% | {snapshot.Battery.Status ?? "unknown"} | AC online: {snapshot.Battery.AcOnline?.ToString() ?? "unknown"}";
            ApplyMetrics(snapshot.Battery);
            CurrentChargeMode = chargeStatus.ActiveMode;
            ChargeInterfaceAvailable = chargeStatus.InterfaceState == ChargeInterfaceState.Ok;
            ChargeText = chargeStatus.InterfaceState == ChargeInterfaceState.Ok && chargeStatus.ActiveMode is not null
                ? $"Charge behaviour: {chargeStatus.ActiveMode.Value.ToSysfsToken()} (advertised: {string.Join(", ", chargeStatus.Capabilities?.Advertised ?? Array.Empty<string>())})"
                : $"Charge behaviour: unavailable ({chargeStatus.InterfaceError ?? chargeStatus.InterfaceState.ToString()})";
            persistedParts.Add(chargeStatus.PersistedDesiredMode is null
                ? "charge: none"
                : $"charge: {chargeStatus.PersistedDesiredMode.Value.ToSysfsToken()}");
            if (chargeStatus.PersistenceError is not null)
                errors.Add($"charge persisted state error: {chargeStatus.PersistenceError}");
            if (chargeStatus.LimitError is not null)
                errors.Add($"limit persisted state error: {chargeStatus.LimitError}");
        }
        else
        {
            DeviceSupported = false;
            DeviceText = "Device status unavailable";
            BatteryText = "Battery: unavailable";
            ApplyMetrics(null);
            ChargeText = "Charge behaviour: unavailable";
            CurrentChargeMode = null;
            ChargeInterfaceAvailable = false;
        }

        if (ledStatus is not null)
        {
            LedAvailable = ledStatus.InterfaceState == LedInterfaceState.Ok && ledStatus.Capabilities is not null;
            if (ledStatus.Capabilities is not null)
            {
                var caps = ledStatus.Capabilities;
                LedBrightness = caps.Brightness;
                LedMaxBrightness = caps.MaxBrightness;
                LedColor = ledStatus.CurrentColor ?? new LedColor(0, 0, 0);
                _ledSuspendModesAdvertised = caps.SuspendMode?.Advertised.ToArray() ?? Array.Empty<string>();
                LedCurrentSuspendMode = caps.SuspendMode?.Current;
                LedSuspendModesText = caps.SuspendMode is null
                    ? "unavailable"
                    : $"{caps.SuspendMode.Current} (advertised: {string.Join(", ", caps.SuspendMode.Advertised)})";
                LedText = $"LED: brightness {caps.Brightness}/{caps.MaxBrightness}, RGB {caps.MultiIntensity[0]} {caps.MultiIntensity[1]} {caps.MultiIntensity[2]}, suspend_mode {LedSuspendModesText}";
            }
            else
            {
                LedAvailable = false;
                LedText = $"LED: unavailable ({ledStatus.InterfaceError ?? ledStatus.InterfaceState.ToString()})";
                _ledSuspendModesAdvertised = Array.Empty<string>();
                LedCurrentSuspendMode = null;
                LedSuspendModesText = "unavailable";
            }
            persistedParts.Add(ledStatus.PersistedDesiredState is null
                ? "led: none"
                : $"led: brightness={ledStatus.PersistedDesiredState.Brightness}, rgb={ledStatus.PersistedDesiredState.Color.ToTriplet()}, suspend={ledStatus.PersistedDesiredState.SuspendMode ?? "none"}");
            if (ledStatus.PersistenceError is not null)
                errors.Add($"led persisted state error: {ledStatus.PersistenceError}");
        }
        else
        {
            LedAvailable = false;
            LedText = "LED: unavailable";
            _ledSuspendModesAdvertised = Array.Empty<string>();
            LedCurrentSuspendMode = null;
            LedSuspendModesText = "unavailable";
        }

        if (limitStatus is not null)
        {
            LimitEnabled = limitStatus.State.Enabled;
            LimitUpperPercent = limitStatus.State.UpperPercent;
            LimitLowerPercent = limitStatus.State.LowerPercent;
            LimitError = limitStatus.PersistenceError ?? "";
            persistedParts.Add(limitStatus.PersistedState is null
                ? "limit: none"
                : $"limit: {(limitStatus.PersistedState.Enabled ? "enabled" : "disabled")} {limitStatus.PersistedState.UpperPercent}/{limitStatus.PersistedState.LowerPercent}");
            if (limitStatus.PersistenceError is not null)
                errors.Add($"limit persisted state error: {limitStatus.PersistenceError}");
        }
        else
        {
            LimitEnabled = false;
            LimitError = "unavailable";
            persistedParts.Add("limit: unavailable");
        }

        DaemonStatus = ProbeDaemon();
        PersistedText = $"Persisted state: {string.Join("; ", persistedParts)}";
        StatusError = string.Join("; ", errors);
    }

    private void ApplyMetrics(BatteryStatus? battery)
    {
        BatteryMetrics = battery is null ? BatteryMetrics.Empty : BatteryMetrics.From(battery);
    }

    private DaemonStatus ProbeDaemon()
    {
        try
        {
            return _daemonProbe.Detect();
        }
        catch (Exception ex)
        {
            return DaemonStatus.Unknown($"daemon probe error: {ex.Message}");
        }
    }

    private UiOperationResult Fail(string code, string message)
    {
        LastOperationErrorCode = code;
        LastOperationError = message;
        LastOperationMessage = "";
        return new UiOperationResult(false, false, code, message);
    }
}
