using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class LimitAndDaemonTests
{
    [Fact]
    public void LimitStateStoreValidatesSchemaBoundsAndGap()
    {
        using var h = new ToolkitHarness();
        Assert.Null(h.LimitStore.Load());
        Assert.Equal(new ChargingLimitState(false, 80, 70), h.Limit.GetStatus().State);
        Assert.Null(h.Limit.GetStatus().PersistedState);

        var invalidStates = new[]
        {
            new ChargingLimitState(true, 80, 80),
            new ChargingLimitState(true, 80, 76),
            new ChargingLimitState(true, 101, 70),
            new ChargingLimitState(true, 80, 0),
            new ChargingLimitState(true, 60, 70),
        };
        foreach (var state in invalidStates)
            Assert.Throws<InvalidDataException>(() => h.LimitStore.Save(state));

        h.LimitStore.Save(new ChargingLimitState(true, 85, 75));
        Assert.Equal(new ChargingLimitState(true, 85, 75), h.LimitStore.Load());
        h.LimitStore.Clear();
        Assert.Null(h.LimitStore.Load());

        var statePath = h.LimitStore.StatePath;
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        foreach (var bad in new[]
                 {
                     "{bad",
                     "[]",
                     "{\"schemaVersion\":2,\"enabled\":true,\"upperPercent\":80,\"lowerPercent\":70}",
                     "{\"schemaVersion\":1,\"enabled\":\"yes\",\"upperPercent\":80,\"lowerPercent\":70}",
                     "{\"schemaVersion\":1,\"enabled\":true,\"upperPercent\":80,\"lowerPercent\":77}",
                 })
        {
            File.WriteAllText(statePath, bad);
            Assert.Throws<InvalidDataException>(() => h.LimitStore.Load());
            var status = h.Limit.GetStatus();
            Assert.NotNull(status.PersistenceError);
            Assert.Null(status.PersistedState);
        }
        Assert.False(File.Exists(h.ChargeStore.StatePath));
        Assert.False(File.Exists(h.LedStore.StatePath));
    }

    [Fact]
    public void LimitEnableSetDisableClearSemantics()
    {
        using var h = new ToolkitHarness();

        var enable = h.Limit.Enable();
        Assert.True(enable.Success);
        Assert.True(enable.Changed);
        Assert.Equal(new ChargingLimitState(true, 80, 70), enable.AppliedState);
        Assert.Equal(new ChargingLimitState(true, 80, 70), h.LimitStore.Load());

        var noop = h.Limit.Enable();
        Assert.True(noop.Success);
        Assert.False(noop.Changed);

        Assert.Equal(LimitErrorCodes.InvalidThresholds, h.Limit.Enable(81, 77).Error!.Code);
        Assert.Equal(LimitErrorCodes.InvalidThresholds, h.Limit.SetThresholds(80, 80).Error!.Code);
        Assert.Equal(new ChargingLimitState(true, 80, 70), h.LimitStore.Load());

        var set = h.Limit.SetThresholds(75, 70);
        Assert.True(set.Success);
        Assert.True(set.Changed);
        Assert.Equal(new ChargingLimitState(true, 75, 70), set.AppliedState);
        Assert.Equal(new ChargingLimitState(true, 75, 70), h.LimitStore.Load());

        var disable = h.Limit.Disable();
        Assert.True(disable.Success);
        Assert.True(disable.Changed);
        Assert.Equal(new ChargingLimitState(false, 75, 70), h.LimitStore.Load());
        Assert.True(h.Limit.Disable().Success);
        Assert.False(h.Limit.Disable().Changed);

        var enableOverride = h.Limit.Enable(upperPercent: 85);
        Assert.True(enableOverride.Success);
        Assert.Equal(new ChargingLimitState(true, 85, 70), enableOverride.AppliedState);

        var clear = h.Limit.Clear();
        Assert.True(clear.Success);
        Assert.True(clear.Changed);
        Assert.False(File.Exists(h.LimitStore.StatePath));
        Assert.False(h.Limit.Clear().Changed);
        Assert.Equal(ChargingLimitRules.DefaultState, h.Limit.GetStatus().State);
    }

    [Fact]
    public void ManualChargeControlsLockedWhileLimitEnabled()
    {
        using var h = new ToolkitHarness();
        h.SetCapacity(80);
        h.ChargeStore.Save(ChargeMode.Auto);
        Assert.True(h.Limit.Enable().Success);

        var set = h.Charge.SetMode(ChargeMode.InhibitCharge);
        Assert.False(set.Success);
        Assert.Equal(ChargeErrorCodes.ManagedByChargingLimit, set.Error!.Code);
        Assert.Equal(ChargeErrorCodes.ManagedByChargingLimit, h.Charge.Toggle().Error!.Code);
        Assert.Equal(ChargeErrorCodes.ManagedByChargingLimit, h.Charge.ApplyPersisted().Error!.Code);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.Equal("[auto] inhibit-charge\n", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.ChargeStore.Load());
        Assert.True(h.Charge.GetStatus().LimitManaged);

        var managed = h.Charge.SetModeManaged(ChargeMode.InhibitCharge);
        Assert.True(managed.Success);
        Assert.True(managed.Changed);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.ChargeStore.Load());
        h.Io.Charge.Writes.Clear();

        Assert.True(h.Limit.Disable().Success);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.False(h.Charge.GetStatus().LimitManaged);

        var manual = h.Charge.SetMode(ChargeMode.Auto);
        Assert.True(manual.Success);
        Assert.Contains("[auto]", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.ChargeStore.Load());
        Assert.True(h.Charge.Toggle().Success);
        Assert.Equal(ChargeMode.InhibitCharge, h.ChargeStore.Load());
        Assert.True(h.Charge.ApplyPersisted().Success);
    }

    [Fact]
    public void HysteresisCrossesUpperLowerAndDoesNotFlapBetween()
    {
        using var h = new ToolkitHarness();
        Assert.True(h.Limit.Enable().Success);
        h.SetAc(true);
        h.SetCapacity(69);

        var tick = h.Daemon.RunTick();
        Assert.Equal("limit-hold-auto", tick.Action);
        Assert.Empty(h.Io.Charge.Writes);

        h.SetCapacity(75);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-hold-between", tick.Action);
        Assert.Empty(h.Io.Charge.Writes);

        h.SetCapacity(80);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-set-inhibit", tick.Action);
        Assert.True(tick.Success);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Null(h.ChargeStore.Load());

        h.SetCapacity(79);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-hold-between", tick.Action);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        h.SetCapacity(71);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-hold-between", tick.Action);
        Assert.Single(h.Io.Charge.Writes);

        h.SetCapacity(70);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-set-auto", tick.Action);
        Assert.Contains("[auto]", h.ChargeText);
        Assert.Equal(2, h.Io.Charge.Writes.Count);

        h.SetCapacity(75);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-hold-between", tick.Action);
        Assert.Equal(2, h.Io.Charge.Writes.Count);

        h.SetCapacity(81);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-set-inhibit", tick.Action);
        Assert.Equal(3, h.Io.Charge.Writes.Count);
        Assert.Null(h.ChargeStore.Load());
    }

    [Fact]
    public void AcOfflineFailSafeNeverEnablesInhibitAndRestoresAuto()
    {
        using var h = new ToolkitHarness();
        Assert.True(h.Limit.Enable().Success);
        h.SetCapacity(85);
        h.SetAc(false);

        var tick = h.Daemon.RunTick();
        Assert.Equal("limit-ac-offline-noop", tick.Action);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.Equal("[auto] inhibit-charge\n", h.ChargeText);

        h.SetCharge("[inhibit-charge] auto\n");
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-ac-offline-auto", tick.Action);
        Assert.Contains("[auto]", h.ChargeText);

        h.SetAc(true);
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-set-inhibit", tick.Action);
        Assert.Contains("[inhibit-charge]", h.ChargeText);

        h.SetAc(false);
        h.Io.Charge.Writes.Clear();
        tick = h.Daemon.RunTick();
        Assert.Equal("limit-ac-offline-auto", tick.Action);
        Assert.Contains("[auto]", h.ChargeText);
    }

    [Fact]
    public void PolicyErrorsFailSafeAndDoNotCrashNextTick()
    {
        using var h = new ToolkitHarness();
        Assert.True(h.Limit.Enable().Success);
        h.SetAc(true);
        h.SetCapacity(85);
        h.Io.Charge.NextWriteException = new UnauthorizedAccessException("denied");

        var failed = h.Daemon.RunTick();
        Assert.Equal("limit-inhibit-failed", failed.Action);
        Assert.Contains(failed.Errors, error => error.Contains("permission-denied", StringComparison.Ordinal));
        Assert.Equal("[auto] inhibit-charge\n", h.ChargeText);

        var recovered = h.Daemon.RunTick();
        Assert.Equal("limit-set-inhibit", recovered.Action);
        Assert.True(recovered.Success);
        Assert.Contains("[inhibit-charge]", h.ChargeText);

        h.SetCapacity(null);
        var capacityMissing = h.Daemon.RunTick();
        Assert.Equal("limit-capacity-unavailable-auto", capacityMissing.Action);
        Assert.Contains(capacityMissing.Errors, error => error.Contains("capacity unavailable", StringComparison.Ordinal));
        Assert.Contains("[auto]", h.ChargeText);

        File.Delete(h.Fs.ChargeBehaviourPath);
        var unavailable = h.Daemon.RunTick();
        Assert.Equal("limit-interface-unavailable", unavailable.Action);
        Assert.Contains(unavailable.Errors, error => error.Contains("interface", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DaemonStartupAppliesPersistedChargeAndLedOnlyWhenLimitDisabled()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(80);

        var empty = h.Daemon.RunStartup();
        Assert.True(empty.Success);
        Assert.False(empty.LedApplied);
        Assert.False(empty.ChargeApplied);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.Empty(h.Io.Led.Writes);

        h.ChargeStore.Save(ChargeMode.InhibitCharge);
        h.LedStore.Save(new LedDesiredState(50, new LedColor(10, 20, 30), null));

        var applied = h.Daemon.RunStartup();
        Assert.True(applied.Success);
        Assert.True(applied.LedApplied);
        Assert.True(applied.ChargeApplied);
        Assert.False(applied.LimitEnforced);
        Assert.Equal(2, h.Io.Led.Writes.Count);
        Assert.Equal("10 20 30\n", h.Io.Led.Writes[0].Contents);
        Assert.Equal("50\n", h.Io.Led.Writes[1].Contents);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Equal(ChargeMode.InhibitCharge, h.ChargeStore.Load());

        using var limited = new ToolkitHarness();
        limited.SetAc(true);
        limited.SetCapacity(75);
        limited.ChargeStore.Save(ChargeMode.InhibitCharge);
        Assert.True(limited.Limit.Enable().Success);
        limited.Io.Charge.Writes.Clear();

        var limitedStartup = limited.Daemon.RunStartup();
        Assert.True(limitedStartup.Success);
        Assert.True(limitedStartup.LimitEnforced);
        Assert.False(limitedStartup.ChargeApplied);
        Assert.Empty(limited.Io.Charge.Writes);
        Assert.Equal(ChargeMode.InhibitCharge, limited.ChargeStore.Load());
    }

    [Fact]
    public void AcTransitionReappliesPersistedLedAndManualCharge()
    {
        using var h = new ToolkitHarness();
        h.LedStore.Save(new LedDesiredState(40, new LedColor(4, 5, 6), null));
        h.ChargeStore.Save(ChargeMode.Auto);
        h.SetAc(true);
        h.SetCapacity(70);

        Assert.True(h.Daemon.RunStartup().Success);
        Assert.Equal("4 5 6\n", h.IntensityText);
        Assert.Equal("40\n", h.BrightnessText);
        h.Io.Led.Writes.Clear();

        h.Fs.Write("class/power_supply/BAT0/charge_behaviour", "[inhibit-charge] auto\n");
        h.Fs.Write("class/leds/ayaneo:rgb:joystick_rings/brightness", "0\n");
        h.Fs.Write("class/leds/ayaneo:rgb:joystick_rings/multi_intensity", "0 0 0\n");

        h.SetAc(false);
        var offline = h.Daemon.RunTick();
        Assert.True(offline.AcOnline == false);
        Assert.True(offline.LedReapplied);
        Assert.Equal(2, h.Io.Led.Writes.Count);
        Assert.Equal("4 5 6\n", h.IntensityText);
        Assert.Equal("40\n", h.BrightnessText);
        Assert.Contains("[auto]", h.ChargeText);
        Assert.Equal("manual-charge-reapplied", offline.Action);

        h.Io.Led.Writes.Clear();
        var steady = h.Daemon.RunTick();
        Assert.False(steady.LedReapplied);
        Assert.Empty(h.Io.Led.Writes);

        h.Fs.Write("class/leds/ayaneo:rgb:joystick_rings/brightness", "0\n");
        h.SetAc(true);
        var online = h.Daemon.RunTick();
        Assert.True(online.LedReapplied);
        Assert.Equal("40\n", h.BrightnessText);
    }

    [Fact]
    public void LimitDisableRestoresPersistedManualModeOnlyIfPresent()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(80);
        h.ChargeStore.Save(ChargeMode.Auto);
        Assert.True(h.Limit.Enable().Success);

        var startup = h.Daemon.RunStartup();
        Assert.True(startup.Success);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.ChargeStore.Load());
        h.Io.Charge.Writes.Clear();

        Assert.True(h.Limit.Disable().Success);
        Assert.Empty(h.Io.Charge.Writes);
        Assert.Contains("[inhibit-charge]", h.ChargeText);

        var restore = h.Daemon.RunTick();
        Assert.Equal("manual-charge-restored", restore.Action);
        Assert.Contains("[auto]", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.ChargeStore.Load());

        using var noManualState = new ToolkitHarness();
        noManualState.SetAc(true);
        noManualState.SetCapacity(80);
        Assert.True(noManualState.Limit.Enable().Success);
        Assert.True(noManualState.Daemon.RunStartup().Success);
        Assert.Contains("[inhibit-charge]", noManualState.ChargeText);
        noManualState.Io.Charge.Writes.Clear();
        Assert.True(noManualState.Limit.Disable().Success);
        var tick = noManualState.Daemon.RunTick();
        Assert.Equal("limit-disabled", tick.Action);
        Assert.Empty(noManualState.Io.Charge.Writes);
        Assert.Contains("[inhibit-charge]", noManualState.ChargeText);
    }

    [Fact]
    public async Task DaemonSingleInstanceLockAndRunLoopErrorResilience()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(80);
        Assert.True(h.Limit.Enable().Success);
        h.Io.Charge.NextWriteException = new UnauthorizedAccessException("denied");
        var log = new StringWriter();

        var result = h.Daemon.Run(CancellationToken.None, TimeSpan.Zero, maxTicks: 2, log: log);

        Assert.True(result.Success);
        Assert.Equal(2, result.TickCount);
        Assert.NotEmpty(result.Errors);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        var logText = log.ToString();
        Assert.Contains("\"type\":\"startup\"", logText);
        Assert.Contains("\"type\":\"tick\"", logText);
        Assert.Contains("\"type\":\"shutdown\"", logText);

        using var lockHarness = new ToolkitHarness();
        var runner1 = lockHarness.Daemon;
        var runner2 = new DaemonRunner(
            lockHarness.Charge,
            lockHarness.Led,
            lockHarness.LimitStore,
            () => lockHarness.Now,
            TimeSpan.FromMilliseconds(100),
            Path.Combine(lockHarness.Fs.Root, "locks/daemon.lock"));
        using var cts = new CancellationTokenSource();
        var firstTask = Task.Run(() => runner1.Run(cts.Token, TimeSpan.FromMilliseconds(50)));
        var lockPath = Path.Combine(lockHarness.Fs.Root, "locks/daemon.lock");
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (!File.Exists(lockPath) && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        Assert.True(File.Exists(lockPath));

        var second = runner2.Run(CancellationToken.None, TimeSpan.FromMilliseconds(10), maxTicks: 1);
        Assert.False(second.Success);
        Assert.Contains("lock", second.Error, StringComparison.OrdinalIgnoreCase);
        cts.Cancel();
        var first = await firstTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(first.Success);
        if (OperatingSystem.IsLinux())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite, File.GetUnixFileMode(lockPath));
    }

    [Fact]
    public void DaemonAppliesLedColorWhenPersistedSuspendUnwritableOrMissing()
    {
        using var h = new ToolkitHarness();
        h.LedStore.Save(new LedDesiredState(45, new LedColor(7, 8, 9), "keep"));
        h.Io.Led.FailWritesByPathSuffix["/suspend_mode"] = new UnauthorizedAccessException("denied");

        var startup = h.Daemon.RunStartup();

        Assert.True(startup.LedApplied);
        Assert.Contains(startup.Errors, error => error.Contains("led suspend apply warning", StringComparison.Ordinal) && error.Contains("permission-denied", StringComparison.Ordinal));
        Assert.Equal("7 8 9\n", h.IntensityText);
        Assert.Equal("45\n", h.BrightnessText);
        Assert.Equal("[oem] keep off\n", h.SuspendText);

        using var missing = new ToolkitHarness();
        missing.LedStore.Save(new LedDesiredState(35, new LedColor(2, 4, 6), "keep"));
        File.Delete(Path.Combine(missing.LedDir, "suspend_mode"));

        var missingStartup = missing.Daemon.RunStartup();

        Assert.True(missingStartup.LedApplied);
        Assert.Contains(missingStartup.Errors, error => error.Contains("led suspend apply warning", StringComparison.Ordinal) && error.Contains("suspend-mode-unavailable", StringComparison.Ordinal));
        Assert.Equal("2 4 6\n", missing.IntensityText);
        Assert.Equal("35\n", missing.BrightnessText);

        missing.SetAc(false);
        missing.Io.Led.Writes.Clear();
        missing.Fs.Write("class/leds/ayaneo:rgb:joystick_rings/brightness", "0\n");
        missing.Fs.Write("class/leds/ayaneo:rgb:joystick_rings/multi_intensity", "0 0 0\n");
        var tick = missing.Daemon.RunTick();

        Assert.True(tick.LedReapplied);
        Assert.Equal("2 4 6\n", missing.IntensityText);
        Assert.Equal("35\n", missing.BrightnessText);
        Assert.Contains(tick.Errors, error => error.Contains("led suspend reapply warning", StringComparison.Ordinal));
    }

    [Fact]
    public void DaemonMalformedLimitStateFailsSafeWithoutCrash()
    {
        using var h = new ToolkitHarness();
        h.SetAc(true);
        h.SetCapacity(85);
        h.SetCharge("[inhibit-charge] auto\n");
        Directory.CreateDirectory(Path.GetDirectoryName(h.LimitStore.StatePath)!);
        File.WriteAllText(h.LimitStore.StatePath, "{bad");

        var tick = h.Daemon.RunTick();

        Assert.Equal("limit-state-error", tick.Action);
        Assert.Contains(tick.Errors, error => error.Contains("limit state", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("[auto]", h.ChargeText);
        Assert.True(tick.Success == false);
    }
}
