using AyaneoAir1SToolkit.App;
using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class AppViewModelTests
{
    [Fact]
    public async Task ManualBypassIsUserControlledWhenLimitOffAndCaveatRemains()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(80);
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);

        var refresh = await vm.RefreshAsync();

        Assert.True(refresh.Success);
        Assert.True(vm.DeviceSupported);
        Assert.True(vm.ManualBypassGatePassed);
        Assert.True(vm.CanChangeManualCharge);
        Assert.Contains("Charge-behaviour token control only", vm.ManualBypassGateText);
        Assert.Contains("true bypass/battery effect unverified", vm.ManualBypassGateText);
        Assert.Contains("lower-SoC validation deferred", vm.ManualBypassGateText);
        Assert.True(vm.SuspendModeControlEnabled);
        Assert.Contains("root-only", vm.SuspendModeNote);
        Assert.Contains("token control", vm.LimitExplanation);
        Assert.Contains("unverified", vm.LimitExplanation);
        Assert.Contains("Charge behaviour: auto", vm.ChargeText);
        Assert.Contains("LED: brightness 0/255", vm.LedText);
        Assert.Contains("suspend_mode oem", vm.LedText);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.False(System.IO.File.Exists(h.ChargeStore.StatePath));

        var result = await vm.SetManualChargeAsync(ChargeMode.InhibitCharge);

        Assert.True(result.Success);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Equal(ChargeMode.InhibitCharge, h.ChargeStore.Load());
        Assert.NotEmpty(h.Io.Charge.Writes);

        var auto = await vm.SetManualChargeAsync(ChargeMode.Auto);

        Assert.True(auto.Success);
        Assert.Contains("[auto]", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.ChargeStore.Load());
    }

    [Fact]
    public async Task ChargingLimitLocksManualBypassAndGatePathWorksWhenUnlocked()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(80);
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);

        await vm.RefreshAsync();
        Assert.True(vm.CanChangeManualCharge);

        var enabled = await vm.ApplyLimitAsync(true, 80, 70);

        Assert.True(enabled.Success);
        Assert.True(vm.LimitEnabled);
        Assert.True(vm.LimitManaged);
        Assert.False(vm.CanChangeManualCharge);
        Assert.Contains("Locked by Charge Limit", vm.ManualBypassGateText);

        var locked = await vm.SetManualChargeAsync(ChargeMode.InhibitCharge);

        Assert.False(locked.Success);
        Assert.Equal("managed-by-charging-limit", locked.ErrorCode);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.Contains("[auto]", h.ChargeText);

        var disabled = await vm.ApplyLimitAsync(false, 75, 70);

        Assert.True(disabled.Success);
        Assert.False(vm.LimitEnabled);
        Assert.True(vm.CanChangeManualCharge);
        Assert.False(vm.LimitManaged);

        var manual = await vm.SetManualChargeAsync(ChargeMode.InhibitCharge);

        Assert.True(manual.Success);
        Assert.True(manual.Changed);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Equal(ChargeMode.InhibitCharge, h.ChargeStore.Load());
        Assert.Contains("charge: inhibit-charge", vm.PersistedText);
    }

    [Fact]
    public async Task ChargingLimitValidatesBoundsAndGapBeforeSaving()
    {
        using var h = new ToolkitHarness();
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);

        await vm.RefreshAsync();

        foreach (var (upper, lower) in new[] { (80, 80), (80, 76), (101, 70), (80, 0), (60, 70) })
        {
            var invalid = await vm.ApplyLimitAsync(true, upper, lower);
            Assert.False(invalid.Success);
            Assert.Equal("invalid-thresholds", invalid.ErrorCode);
            Assert.False(System.IO.File.Exists(h.LimitStore.StatePath));
        }

        var valid = await vm.ApplyLimitAsync(true, 85, 75);
        Assert.True(valid.Success);
        Assert.True(valid.Changed);
        Assert.Equal(new ChargingLimitState(true, 85, 75), h.LimitStore.Load());
        Assert.True(vm.LimitEnabled);
        Assert.Equal(85, vm.LimitUpperPercent);
        Assert.Equal(75, vm.LimitLowerPercent);
        Assert.Contains("limit: enabled 85/75", vm.PersistedText);

        var disabled = await vm.ApplyLimitAsync(false, 82, 70);
        Assert.True(disabled.Success);
        Assert.Equal(new ChargingLimitState(false, 82, 70), h.LimitStore.Load());
        Assert.False(vm.LimitEnabled);
        Assert.Equal(82, vm.LimitUpperPercent);
        Assert.Equal(70, vm.LimitLowerPercent);
        Assert.Empty(h.Io.Charge.Writes);
    }

    [Fact]
    public async Task UnsupportedDeviceAndMissingLedAreHandledGracefully()
    {
        using var unsupported = new ToolkitHarness(createAir1S: false);
        unsupported.Fs.Write("class/dmi/id/product_name", "OTHER\n");
        unsupported.Fs.Write("class/dmi/id/sys_vendor", "OTHER\n");
        var vm = new ToolkitViewModel(unsupported.Charge, unsupported.Led, unsupported.Limit);

        var refresh = await vm.RefreshAsync();

        Assert.True(refresh.Success);
        Assert.False(vm.DeviceSupported);
        Assert.Contains("Unsupported", vm.DeviceText);
        Assert.False(vm.CanUseLed);
        Assert.False(vm.CanUseLimit);
        Assert.False(vm.CanChangeManualCharge);
        var led = await vm.ApplyLedAsync(true, 50, 1, 2, 3);
        Assert.False(led.Success);
        Assert.Equal("unsupported-device", led.ErrorCode);
        Assert.Empty(unsupported.Io.Led.Writes);

        using var missingLed = new ToolkitHarness();
        System.IO.File.Delete(System.IO.Path.Combine(missingLed.LedDir, "brightness"));
        var vm2 = new ToolkitViewModel(missingLed.Charge, missingLed.Led, missingLed.Limit);
        await vm2.RefreshAsync();
        Assert.True(vm2.DeviceSupported);
        Assert.False(vm2.LedAvailable);
        Assert.False(vm2.CanUseLed);
        Assert.Contains("unavailable", vm2.LedText);
    }

    [Fact]
    public async Task LedApplyPropagatesPermissionErrorsAndRefreshesState()
    {
        using var h = new ToolkitHarness();
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);
        await vm.RefreshAsync();

        h.Io.Led.FailWritesByPathSuffix["/brightness"] = new UnauthorizedAccessException("denied");
        var failed = await vm.ApplyLedAsync(true, 50, 1, 2, 3);

        Assert.False(failed.Success);
        Assert.Equal("permission-denied", failed.ErrorCode);
        Assert.Equal("permission-denied", vm.LastOperationErrorCode);
        Assert.Contains("denied", vm.LastOperationError);
        Assert.Equal("0\n", h.BrightnessText);
        Assert.Equal("0 0 0\n", h.IntensityText);

        h.Io.Led.FailWritesByPathSuffix.Clear();
        var applied = await vm.ApplyLedAsync(true, 50, 1, 2, 3);

        Assert.True(applied.Success);
        Assert.True(applied.Changed);
        Assert.Equal("50\n", h.BrightnessText);
        Assert.Equal("1 2 3\n", h.IntensityText);
        Assert.Equal(50, vm.LedBrightness);
        Assert.Equal(new LedColor(1, 2, 3), vm.LedColor);
        Assert.Contains("led: brightness=50, rgb=1 2 3", vm.PersistedText);
        Assert.Contains("LED: brightness 50/255", vm.LedText);
    }

    [Fact]
    public async Task RefreshSurfacesPersistedErrorsWithoutCrashing()
    {
        using var h = new ToolkitHarness();
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(h.LimitStore.StatePath)!);
        System.IO.File.WriteAllText(h.LimitStore.StatePath, "{bad");
        System.IO.File.WriteAllText(h.LedStore.StatePath, "{bad");
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);

        var refresh = await vm.RefreshAsync();

        Assert.True(refresh.Success);
        Assert.True(vm.DeviceSupported);
        Assert.Contains("limit persisted state error", vm.StatusError);
        Assert.Contains("led persisted state error", vm.StatusError);
        Assert.NotEqual("", vm.LimitError);
        Assert.True(vm.CanUseLed); // current live LED still readable; only persisted state is malformed
        var limitAttempt = await vm.ApplyLimitAsync(true, 80, 70);
        Assert.False(limitAttempt.Success);
        Assert.Equal("persistence-failed", limitAttempt.ErrorCode);
    }
    [Fact]
    public async Task LedApplyOnWithDefaultOrZeroBrightnessTurnsOnAndExplicitBrightnessIsHonored()
    {
        using var h = new ToolkitHarness();
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);
        await vm.RefreshAsync();
        Assert.Equal("0\n", h.BrightnessText);

        var onDefault = await vm.ApplyLedAsync(true, null, 10, 20, 30);

        Assert.True(onDefault.Success);
        Assert.Equal("255\n", h.BrightnessText);
        Assert.Equal("10 20 30\n", h.IntensityText);
        Assert.Equal(255, vm.LedBrightness);
        Assert.Equal(new LedColor(10, 20, 30), vm.LedColor);

        var off = await vm.ApplyLedAsync(false, null, 10, 20, 30);
        Assert.True(off.Success);
        Assert.Equal("0\n", h.BrightnessText);
        Assert.Equal(0, vm.LedBrightness);

        // On + zero/blank brightness from off must default to max, not leave the LED dark.
        var onZero = await vm.ApplyLedAsync(true, 0, 10, 20, 30);
        Assert.True(onZero.Success);
        Assert.Equal("255\n", h.BrightnessText);
        Assert.Equal(255, vm.LedBrightness);

        await vm.ApplyLedAsync(false, null, 10, 20, 30);
        var onExplicit = await vm.ApplyLedAsync(true, 50, 10, 20, 30);
        Assert.True(onExplicit.Success);
        Assert.Equal("50\n", h.BrightnessText);
        Assert.Equal(50, vm.LedBrightness);
    }

    [Fact]
    public async Task LedSuspendModeToggleMapsOffOemAndPermissionErrorDoesNotCorruptColor()
    {
        using var h = new ToolkitHarness();
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);
        await vm.RefreshAsync();
        Assert.True(vm.SuspendModeControlEnabled);
        var applied = await vm.ApplyLedAsync(true, 64, 10, 20, 30);
        Assert.True(applied.Success);
        Assert.Equal("64\n", h.BrightnessText);
        Assert.Equal("10 20 30\n", h.IntensityText);

        var off = await vm.SetLedSuspendModeAsync(true);

        Assert.True(off.Success);
        Assert.Contains("[off]", h.SuspendText);
        Assert.Equal("64\n", h.BrightnessText);
        Assert.Equal("10 20 30\n", h.IntensityText);
        Assert.Equal("off", vm.LedCurrentSuspendMode);
        Assert.Equal("off", h.LedStore.Load()!.SuspendMode);

        h.Io.Led.FailWritesByPathSuffix["/suspend_mode"] = new UnauthorizedAccessException("denied");
        var denied = await vm.SetLedSuspendModeAsync(false);

        Assert.False(denied.Success);
        Assert.Equal("permission-denied", denied.ErrorCode);
        Assert.Equal("permission-denied", vm.LastOperationErrorCode);
        Assert.Contains("[off]", h.SuspendText);
        Assert.Equal("64\n", h.BrightnessText);
        Assert.Equal("10 20 30\n", h.IntensityText);
        Assert.Equal("off", h.LedStore.Load()!.SuspendMode);
        Assert.Equal("off", vm.LedCurrentSuspendMode);

        h.Io.Led.FailWritesByPathSuffix.Clear();
        var oem = await vm.SetLedSuspendModeAsync(false);

        Assert.True(oem.Success);
        Assert.Contains("[oem]", h.SuspendText);
        Assert.Equal("64\n", h.BrightnessText);
        Assert.Equal("10 20 30\n", h.IntensityText);
        Assert.Equal("oem", h.LedStore.Load()!.SuspendMode);
        Assert.Equal("oem", vm.LedCurrentSuspendMode);

        using var missing = new ToolkitHarness();
        System.IO.File.Delete(System.IO.Path.Combine(missing.LedDir, "suspend_mode"));
        var vm2 = new ToolkitViewModel(missing.Charge, missing.Led, missing.Limit);
        await vm2.RefreshAsync();
        Assert.False(vm2.SuspendModeControlEnabled);
        var unavailable = await vm2.SetLedSuspendModeAsync(true);
        Assert.False(unavailable.Success);
        Assert.Equal("suspend-mode-unavailable", unavailable.ErrorCode);
        Assert.Empty(missing.Io.Led.Writes);
    }

    [Fact]
    public void ColorPickerAndHexSelectionStayInSyncAndRejectInvalidHex()
    {
        var selection = new LedColorSelection();

        // Picker change ->#RRGGBB hex.
        selection.SetColor(255, 128, 0);
        Assert.Equal("#FF8000", selection.Hex);
        Assert.Null(selection.Error);

        // Valid hex text -> selected color (with/without #).
        Assert.True(selection.SetFromHex("#112233"));
        Assert.Equal((17, 34, 51), (selection.Red, selection.Green, selection.Blue));
        Assert.Equal("#112233", selection.Hex);
        Assert.True(selection.SetFromHex("AABBCC"));
        Assert.Equal((170, 187, 204), (selection.Red, selection.Green, selection.Blue));
        Assert.Equal("#AABBCC", selection.Hex);

        // 8-digit ARGB strips alpha; alpha does not affect RGB.
        Assert.True(selection.SetFromHex("#FF112233"));
        Assert.Equal("#112233", selection.Hex);

        // Invalid hex reports a concise error and leaves the selected color unchanged.
        foreach (var invalid in new[] { null, "", "#12345", "#GGGGGG", "red", "#11223344extra" })
        {
            Assert.False(selection.SetFromHex(invalid));
            Assert.Equal("invalid-color: use #RRGGBB", selection.Error);
            Assert.Equal("#112233", selection.Hex);
        }

        selection.SetColor(300, -5, 128);
        Assert.Equal("#FF0080", selection.Hex);
        Assert.Null(selection.Error);

        var (hue, saturation, value) = ColorHsv.FromRgb(255, 128, 0);
        Assert.Equal((255, 128, 0), ColorHsv.ToRgb(hue, saturation, value));
        Assert.Equal((0, 0, 0), ColorHsv.ToRgb(0, 0, 0));
        Assert.Equal((255, 255, 255), ColorHsv.ToRgb(0, 0, 1));
    }

    [Fact]
    public async Task InvalidHexBlocksLedApplyWhileValidHexWritesSelectedRgb()
    {
        using var h = new ToolkitHarness();
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);
        await vm.RefreshAsync();
        var selection = new LedColorSelection();

        Assert.False(selection.SetFromHex("#12"));
        Assert.Equal("invalid-color: use #RRGGBB", selection.Error);
        Assert.Empty(h.Io.Led.Writes);

        Assert.True(selection.SetFromHex("#0A141E"));
        var applied = await vm.ApplyLedAsync(true, 50, selection.Red, selection.Green, selection.Blue);

        Assert.True(applied.Success);
        Assert.Equal("50\n", h.BrightnessText);
        Assert.Equal("10 20 30\n", h.IntensityText);
        Assert.Equal("#0A141E", selection.Hex);
        Assert.Null(selection.Error);
    }

    private sealed class RecordingLimitStateStore(string path) : LimitStateStore(path)
    {
        public List<ChargingLimitState> Saves { get; } = new();

        public override void Save(ChargingLimitState state)
        {
            Saves.Add(state);
            base.Save(state);
        }
    }

    [Fact]
    public async Task DisablingChargingLimitNeverPersistsAnEnabledStateWithNewThresholds()
    {
        using var h = new ToolkitHarness();
        var store = new RecordingLimitStateStore(Path.Combine(h.Fs.Root, "config/ayaneo-toolkit/recording-limit.json"));
        var limit = new LimitController(store);
        var vm = new ToolkitViewModel(h.Charge, h.Led, limit);
        await vm.RefreshAsync();

        var enabled = await vm.ApplyLimitAsync(true, 80, 70);
        Assert.True(enabled.Success);
        store.Saves.Clear();

        var disabled = await vm.ApplyLimitAsync(false, 82, 70);

        Assert.True(disabled.Success);
        Assert.NotEmpty(store.Saves);
        Assert.All(store.Saves, saved => Assert.False(saved.Enabled));
        Assert.Equal(new ChargingLimitState(false, 82, 70), store.Load());
        Assert.False(vm.LimitEnabled);
        Assert.True(vm.CanChangeManualCharge);
    }


    [Fact]
    public async Task BatteryMetricsHeaderValuesAndMetricsOnlyRefreshPreserveOtherState()
    {
        using var h = new ToolkitHarness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        h.Fs.Write("class/power_supply/BAT0/status", "Charging\n");
        h.Fs.Write("class/power_supply/BAT0/power_now", "11300000\n");
        h.Fs.Write("class/power_supply/BAT0/energy_full", "37110000\n");
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);

        await vm.RefreshAsync();
        Assert.Equal("80%", vm.BatteryPercentText);
        Assert.Equal("11.3 W", vm.BatteryPowerText);
        Assert.Equal("+30.5%/h", vm.BatteryChargeRateText);
        Assert.Equal("Charging", vm.BatteryMetrics.KernelStatus);

        await vm.ApplyLimitAsync(true, 80, 70);
        var ledBefore = vm.LedBrightness;
        var ledColorBefore = vm.LedColor;
        var limitBefore = vm.LimitEnabled;
        var chargeBefore = vm.CurrentChargeMode;

        h.Fs.Write("class/power_supply/BAT0/capacity", "81\n");
        h.Fs.Write("class/power_supply/BAT0/status", "Discharging\n");
        h.Fs.Write("class/power_supply/BAT0/power_now", "5500000\n");
        var result = await vm.RefreshMetricsAsync();

        Assert.True(result.Success);
        Assert.Equal("81%", vm.BatteryPercentText);
        Assert.Equal("5.5 W", vm.BatteryPowerText);
        Assert.Equal("-14.8%/h", vm.BatteryChargeRateText);
        // Metrics-only polling must not rewrite LED/limit/charge state.
        Assert.Equal(ledBefore, vm.LedBrightness);
        Assert.Equal(ledColorBefore, vm.LedColor);
        Assert.Equal(limitBefore, vm.LimitEnabled);
        Assert.Equal(chargeBefore, vm.CurrentChargeMode);
        Assert.Contains("limit: enabled 80/70", vm.PersistedText);
    }

    [Fact]
    public async Task BatteryMetricsMissingDataShowsDashes()
    {
        using var h = new ToolkitHarness();
        h.SetCapacity(null);
        File.Delete(Path.Combine(h.Fs.Root, "class/power_supply/BAT0/power_now"));
        File.Delete(Path.Combine(h.Fs.Root, "class/power_supply/BAT0/energy_full"));
        h.Fs.Write("class/power_supply/BAT0/status", "Unknown\n");
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);

        await vm.RefreshAsync();

        Assert.Equal("—", vm.BatteryPercentText);
        Assert.Equal("—", vm.BatteryPowerText);
        Assert.Equal("—", vm.BatteryChargeRateText);
    }

    [Fact]
    public async Task LimitDaemonWarningShowsWhenLimitEnabledAndMissingOrStoppedAndClearsWhenRunning()
    {
        using var h = new ToolkitHarness();
        var probe = new DaemonProbe(h.DaemonLockPath);
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit, probe);

        await vm.RefreshAsync();
        Assert.False(vm.ShowLimitDaemonWarning); // limit off by default: no warning regardless of daemon

        var enabled = await vm.ApplyLimitAsync(true, 80, 70);
        Assert.True(enabled.Success);
        Assert.True(vm.LimitEnabled);
        Assert.Equal(DaemonRunningState.NotRunning, vm.DaemonStatus.State);
        Assert.True(vm.ShowLimitDaemonWarning);
        Assert.Equal("Limit inactive: background service not running", vm.LimitDaemonWarning);

        var persistedBefore = h.LimitStore.Load();
        var ledgerBefore = vm.LedBrightness;
        using (var held = new FileStream(h.DaemonLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var metricsResult = await vm.RefreshMetricsAsync();
            Assert.True(metricsResult.Success);
            Assert.Equal(DaemonRunningState.Running, vm.DaemonStatus.State);
            Assert.True(vm.DaemonStatus.Running);
            Assert.False(vm.ShowLimitDaemonWarning);
            Assert.Equal("", vm.LimitDaemonWarning);
            Assert.Equal(persistedBefore, h.LimitStore.Load());
            Assert.Equal(ledgerBefore, vm.LedBrightness);
            Assert.True(vm.LimitEnabled);
        }

        await vm.RefreshMetricsAsync();
        Assert.Equal(DaemonRunningState.NotRunning, vm.DaemonStatus.State);
        Assert.True(vm.ShowLimitDaemonWarning);

        var disabled = await vm.ApplyLimitAsync(false, 80, 70);
        Assert.True(disabled.Success);
        await vm.RefreshAsync();
        Assert.False(vm.ShowLimitDaemonWarning);
        Assert.Equal("", vm.LimitDaemonWarning);
    }

    [Fact]
    public async Task LimitDaemonWarningShowsForUnknownProbeAndClearsWithRunningDaemonOnFullRefresh()
    {
        using var h = new ToolkitHarness();
        var unknownProbe = new DaemonProbe(Path.Combine(h.Fs.Root, "missing-lock-dir/daemon.lock"));
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit, unknownProbe);

        await vm.RefreshAsync();
        await vm.ApplyLimitAsync(true, 80, 70);
        Assert.Equal(DaemonRunningState.Unknown, vm.DaemonStatus.State);
        Assert.Null(vm.DaemonStatus.Running);
        Assert.True(vm.ShowLimitDaemonWarning);
        Assert.Equal("Limit inactive: background service not running", vm.LimitDaemonWarning);

        // Full Refresh with a running daemon lock on the same probe path.
        var lockDir = Path.Combine(h.Fs.Root, "missing-lock-dir");
        Directory.CreateDirectory(lockDir);
        var runningProbe = new DaemonProbe(Path.Combine(lockDir, "daemon.lock"));
        var vm2 = new ToolkitViewModel(h.Charge, h.Led, h.Limit, runningProbe);
        await vm2.RefreshAsync();
        Assert.True(vm2.LimitEnabled);
        Assert.Equal(DaemonRunningState.NotRunning, vm2.DaemonStatus.State);
        Assert.True(vm2.ShowLimitDaemonWarning);
        using (var held = new FileStream(runningProbe.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await vm2.RefreshAsync();
            Assert.Equal(DaemonRunningState.Running, vm2.DaemonStatus.State);
            Assert.False(vm2.ShowLimitDaemonWarning);
        }
    }

    [Fact]
    public async Task ApplyLimitConfirmationIncludesSavedThresholdsAndPersistsCustomValues()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(75);
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit);
        await vm.RefreshAsync();

        var enabled = await vm.ApplyLimitAsync(true, 85, 75);
        Assert.True(enabled.Success);
        Assert.Equal("Charge Limit on: upper 85% / lower 75%", enabled.Message);
        Assert.Equal("Charge Limit on: upper 85% / lower 75%", vm.LastOperationMessage);
        Assert.Equal(new ChargingLimitState(true, 85, 75), h.LimitStore.Load());
        Assert.Equal(85, vm.LimitUpperPercent);
        Assert.Equal(75, vm.LimitLowerPercent);

        var disabled = await vm.ApplyLimitAsync(false, 75, 60);
        Assert.True(disabled.Success);
        Assert.Equal("Charge Limit off: upper 75% / lower 60%", disabled.Message);
        Assert.Equal(new ChargingLimitState(false, 75, 60), h.LimitStore.Load());
        Assert.Equal(75, vm.LimitUpperPercent);
        Assert.Equal(60, vm.LimitLowerPercent);
        Assert.False(vm.LimitEnabled);
    }

    [Fact]
    public async Task MetricsOnlyPollingRefreshesLiveChargeAndLimitStateWithoutChangingLedOrLimitThresholdValues()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(75);
        var probe = new DaemonProbe(h.DaemonLockPath);
        var vm = new ToolkitViewModel(h.Charge, h.Led, h.Limit, probe);
        await vm.RefreshAsync();
        var applied = await vm.ApplyLedAsync(true, 64, 10, 20, 30);
        Assert.True(applied.Success);
        var enabled = await vm.ApplyLimitAsync(true, 85, 75);
        Assert.True(enabled.Success);
        var ledBrightness = vm.LedBrightness;
        var ledColor = vm.LedColor;
        var upper = vm.LimitUpperPercent;
        var lower = vm.LimitLowerPercent;

        // Simulate external/daemon-managed charge change + limit state change while polling.
        h.Fs.Write("class/power_supply/BAT0/charge_behaviour", "[inhibit-charge] auto\n");
        var running = await vm.RefreshMetricsAsync();
        Assert.True(running.Success);
        Assert.Equal(ChargeMode.InhibitCharge, vm.CurrentChargeMode);
        Assert.Contains("inhibit-charge", vm.ChargeText);
        Assert.True(vm.LimitEnabled);
        Assert.False(vm.CanChangeManualCharge);
        Assert.Equal(ledBrightness, vm.LedBrightness);
        Assert.Equal(ledColor, vm.LedColor);
        Assert.Equal(upper, vm.LimitUpperPercent);
        Assert.Equal(lower, vm.LimitLowerPercent);

        h.LimitStore.Save(new ChargingLimitState(false, 90, 60));
        var disabled = await vm.RefreshMetricsAsync();
        Assert.True(disabled.Success);
        Assert.False(vm.LimitEnabled);
        Assert.True(vm.CanChangeManualCharge);
        Assert.False(vm.ShowLimitDaemonWarning);
        Assert.Equal(ledBrightness, vm.LedBrightness);
        Assert.Equal(ledColor, vm.LedColor);
        Assert.Equal(upper, vm.LimitUpperPercent);
        Assert.Equal(lower, vm.LimitLowerPercent);
    }
}
