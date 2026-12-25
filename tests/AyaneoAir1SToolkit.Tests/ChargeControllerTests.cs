using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class ChargeControllerTests
{
    private sealed class Harness : IDisposable
    {
        public TempSysfs Fs { get; } = new();
        public SimulatedChargeIo Io { get; }
        public ChargeStateStore Store { get; }
        public ChargeController Controller { get; }

        public Harness(TimeSpan? timeout = null, bool createAir1S = true)
        {
            if (createAir1S)
                Fs.CreateAir1S();
            Io = new SimulatedChargeIo(Fs);
            Store = new ChargeStateStore(Path.Combine(Fs.Root, "config/ayaneo-toolkit/state.json"));
            Directory.CreateDirectory(Path.Combine(Fs.Root, "config/ayaneo-toolkit"));
            Controller = new ChargeController(new HardwareProbe(Fs.Root), Io, Store, timeout ?? TimeSpan.FromSeconds(2));
        }

        public string ChargeText => File.ReadAllText(Fs.ChargeBehaviourPath);

        public void SetAc(bool online) => Fs.Write("class/power_supply/ACAD/online", online ? "1\n" : "0\n");

        public void SetCapacity(int? capacity)
        {
            var path = Path.Combine(Fs.Root, "class/power_supply/BAT0/capacity");
            if (capacity is null)
                File.Delete(path);
            else
                Fs.Write("class/power_supply/BAT0/capacity", capacity.Value + "\n");
        }

        public void SetCharge(string text) => Fs.Write("class/power_supply/BAT0/charge_behaviour", text);

        public void Dispose() => Fs.Dispose();
    }

    [Fact]
    public void SetModeWritesExactTokensVerifiesReadBackAndPersists()
    {
        using var h = new Harness();
        h.SetCapacity(80);

        var enable = h.Controller.SetMode(ChargeMode.InhibitCharge);

        Assert.True(enable.Success);
        Assert.True(enable.Changed);
        Assert.Equal(ChargeMode.InhibitCharge, enable.AppliedMode);
        Assert.Equal(ChargeMode.Auto, enable.PreviousMode);
        var write = Assert.Single(h.Io.Writes);
        Assert.Equal(h.Fs.ChargeBehaviourPath, write.Path);
        Assert.Equal("inhibit-charge\n", write.Contents);
        Assert.Contains("[inhibit-charge]", h.ChargeText);
        Assert.Equal(ChargeMode.InhibitCharge, h.Store.Load());

        var disable = h.Controller.SetMode(ChargeMode.Auto);

        Assert.True(disable.Success);
        Assert.True(disable.Changed);
        Assert.Equal(ChargeMode.Auto, disable.AppliedMode);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal("auto\n", h.Io.Writes[1].Contents);
        Assert.Contains("[auto]", h.ChargeText);
        Assert.Equal(ChargeMode.Auto, h.Store.Load());
    }

    [Fact]
    public void SetModeNeverWritesUnadvertisedOrUnsupportedTokens()
    {
        using var h = new Harness();
        h.SetCapacity(80);
        h.SetCharge("[auto] inhibit-charge force-discharge\n");

        Assert.True(h.Controller.SetMode(ChargeMode.InhibitCharge).Success);
        Assert.Equal("inhibit-charge\n", h.Io.Writes[0].Contents);
        Assert.True(h.Controller.SetMode(ChargeMode.Auto).Success);
        Assert.Equal("auto\n", h.Io.Writes[1].Contents);
        Assert.DoesNotContain("force-discharge", string.Join("", h.Io.Writes.Select(w => w.Contents)));

        h.SetCharge("[auto]\n");
        var result = h.Controller.SetMode(ChargeMode.InhibitCharge);

        Assert.False(result.Success);
        Assert.Equal(ChargeErrorCodes.ModeNotAdvertised, result.Error!.Code);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal("[auto]\n", h.ChargeText);
    }

    [Fact]
    public void IdempotentSetDoesNotWrite()
    {
        using var h = new Harness();
        h.SetCapacity(80);

        var result = h.Controller.SetMode(ChargeMode.Auto);

        Assert.True(result.Success);
        Assert.False(result.Changed);
        Assert.Equal(ChargeMode.Auto, result.AppliedMode);
        Assert.Equal(ChargeMode.Auto, result.PreviousMode);
        Assert.Empty(h.Io.Writes);
        Assert.Equal(ChargeMode.Auto, h.Store.Load());
    }

    [Fact]
    public void ReadBackMismatchRollsBackToPreviousState()
    {
        using var h = new Harness();
        h.SetCapacity(80);
        h.Io.UpdateOnWrite = false;

        var result = h.Controller.SetMode(ChargeMode.InhibitCharge);

        Assert.False(result.Success);
        Assert.Equal(ChargeErrorCodes.ReadBackMismatch, result.Error!.Code);
        Assert.Contains("rolled back to 'auto'", result.Error.Message);
        Assert.Single(h.Io.Writes);
        Assert.Equal("inhibit-charge\n", h.Io.Writes[0].Contents);
        Assert.Equal("[auto] inhibit-charge\n", h.ChargeText);
        Assert.Null(h.Store.Load());
    }

    [Fact]
    public void ReadBackMismatchWithCorruptStateWritesRollback()
    {
        using var h = new Harness();
        h.SetCapacity(80);
        h.Io.OverrideStoredTextOnce = "garbage\n";

        var result = h.Controller.SetMode(ChargeMode.InhibitCharge);

        Assert.False(result.Success);
        Assert.Equal(ChargeErrorCodes.ReadBackMismatch, result.Error!.Code);
        Assert.Contains("rolled back to 'auto'", result.Error.Message);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal("inhibit-charge\n", h.Io.Writes[0].Contents);
        Assert.Equal("auto\n", h.Io.Writes[1].Contents);
        Assert.Contains("[auto]", h.ChargeText);
    }

    private sealed class MutateThenFailIo : ISysfsFileSystem
    {
        public int Writes { get; private set; }

        public void WriteAllText(string path, string contents)
        {
            Writes++;
            if (Writes == 1)
            {
                File.WriteAllText(path, "[inhibit-charge] auto\n");
                throw new UnauthorizedAccessException("denied");
            }
            throw new IOException("busy", 16);
        }
    }

    [Fact]
    public void WriteErrorsMapGracefullyAndRollback()
    {
        using var h = new Harness();
        h.SetCapacity(80);
        h.Io.NextWriteException = new UnauthorizedAccessException("denied");

        var result = h.Controller.SetMode(ChargeMode.InhibitCharge);

        Assert.False(result.Success);
        Assert.Equal(ChargeErrorCodes.PermissionDenied, result.Error!.Code);
        Assert.Contains("rolled back to 'auto'", result.Error.Message);
        Assert.Single(h.Io.Writes);
        Assert.Equal("[auto] inhibit-charge\n", h.ChargeText);

        using var h2 = new Harness();
        h2.SetCapacity(80);
        h2.Io.NextWriteException = new IOException("invalid", 22);
        Assert.Equal(ChargeErrorCodes.InvalidArgument, h2.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);

        using var h3 = new Harness();
        h3.SetCapacity(80);
        h3.Io.NextWriteException = new IOException("busy", 16);
        Assert.Equal(ChargeErrorCodes.Busy, h3.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);

        using var hPerm = new Harness();
        hPerm.SetCapacity(80);
        hPerm.Io.NextWriteException = new IOException("perm", 1);
        Assert.Equal(ChargeErrorCodes.PermissionDenied, hPerm.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);

        using var hTimeout = new Harness();
        hTimeout.SetCapacity(80);
        hTimeout.Io.NextWriteException = new IOException("timed out", 110);
        Assert.Equal(ChargeErrorCodes.Timeout, hTimeout.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);

        using var hRollbackFail = new Harness();
        hRollbackFail.SetCapacity(80);
        var failingIo = new MutateThenFailIo();
        var failingController = new ChargeController(new HardwareProbe(hRollbackFail.Fs.Root), failingIo, hRollbackFail.Store, TimeSpan.FromSeconds(2));
        var failedRollback = failingController.SetMode(ChargeMode.InhibitCharge);
        Assert.False(failedRollback.Success);
        Assert.Equal(ChargeErrorCodes.PermissionDenied, failedRollback.Error!.Code);
        Assert.Contains("rollback failed", failedRollback.Error.Message);
        Assert.Equal(2, failingIo.Writes);
    }

    [Fact]
    public void MissingMalformedUnsupportedAndWrongDeviceFailClosed()
    {
        using var wrongDevice = new Harness(createAir1S: false);
        wrongDevice.Fs.Write("class/dmi/id/product_name", "OTHER\n");
        wrongDevice.Fs.Write("class/dmi/id/sys_vendor", "AYANEO\n");
        var wrongResult = wrongDevice.Controller.SetMode(ChargeMode.InhibitCharge);
        Assert.Equal(ChargeErrorCodes.UnsupportedDevice, wrongResult.Error!.Code);
        Assert.Empty(wrongDevice.Io.Writes);

        using var missing = new Harness();
        File.Delete(missing.Fs.ChargeBehaviourPath);
        Assert.Equal(ChargeErrorCodes.InterfaceUnavailable, missing.Controller.SetMode(ChargeMode.Auto).Error!.Code);
        Assert.Empty(missing.Io.Writes);

        using var malformed = new Harness();
        malformed.SetCharge("auto inhibit-charge\n");
        Assert.Equal(ChargeErrorCodes.MalformedAttribute, malformed.Controller.SetMode(ChargeMode.Auto).Error!.Code);
        Assert.Empty(malformed.Io.Writes);

        using var unsupportedValue = new Harness();
        unsupportedValue.SetCharge("[inhibit-charge-awake] auto\n");
        Assert.Equal(ChargeErrorCodes.UnsupportedAttributeValue, unsupportedValue.Controller.SetMode(ChargeMode.Auto).Error!.Code);
        Assert.Empty(unsupportedValue.Io.Writes);
    }

    [Fact]
    public void GuardsRefuseEnablingButNeverBlockDisabling()
    {
        using var acOff = new Harness();
        acOff.SetCapacity(80);
        acOff.SetAc(false);
        Assert.Equal(ChargeErrorCodes.AcOffline, acOff.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);
        Assert.Empty(acOff.Io.Writes);

        acOff.SetCharge("[inhibit-charge] auto\n");
        var disable = acOff.Controller.SetMode(ChargeMode.Auto);
        Assert.True(disable.Success);
        Assert.Equal("auto\n", Assert.Single(acOff.Io.Writes).Contents);

        using var low = new Harness();
        low.SetCapacity(19);
        Assert.Equal(ChargeErrorCodes.LowBattery, low.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);
        Assert.Empty(low.Io.Writes);

        low.SetCapacity(20);
        Assert.True(low.Controller.SetMode(ChargeMode.InhibitCharge).Success);

        low.SetCapacity(5);
        Assert.True(low.Controller.SetMode(ChargeMode.Auto).Success);

        using var missingCapacity = new Harness();
        missingCapacity.SetCapacity(null);
        Assert.Equal(ChargeErrorCodes.LowBattery, missingCapacity.Controller.SetMode(ChargeMode.InhibitCharge).Error!.Code);
        Assert.Empty(missingCapacity.Io.Writes);
    }

    [Fact]
    public void ToggleFlipsMode()
    {
        using var h = new Harness();
        h.SetCapacity(80);

        var on = h.Controller.Toggle();
        Assert.True(on.Success);
        Assert.Equal(ChargeMode.InhibitCharge, on.AppliedMode);
        Assert.Equal(ChargeMode.Auto, on.PreviousMode);

        var off = h.Controller.Toggle();
        Assert.True(off.Success);
        Assert.Equal(ChargeMode.Auto, off.AppliedMode);
        Assert.Equal(ChargeMode.InhibitCharge, off.PreviousMode);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal(ChargeMode.Auto, h.Store.Load());
    }

    [Fact]
    public void PersistenceSaveLoadClearAndApplySemantics()
    {
        using var h = new Harness();
        Assert.Null(h.Store.Load());
        h.Store.Save(ChargeMode.InhibitCharge);
        Assert.Equal(ChargeMode.InhibitCharge, h.Store.Load());
        h.Store.Save(ChargeMode.Auto);
        Assert.Equal(ChargeMode.Auto, h.Store.Load());
        h.Store.Clear();
        Assert.Null(h.Store.Load());

        h.SetCapacity(80);
        h.Store.Save(ChargeMode.InhibitCharge);
        var apply = h.Controller.ApplyPersisted();
        Assert.True(apply.Success);
        Assert.True(apply.Changed);
        Assert.Equal(ChargeMode.InhibitCharge, apply.AppliedMode);
        Assert.Single(h.Io.Writes);
        Assert.Contains("[inhibit-charge]", h.ChargeText);

        var applyAgain = h.Controller.ApplyPersisted();
        Assert.True(applyAgain.Success);
        Assert.False(applyAgain.Changed);
        Assert.Single(h.Io.Writes);

        var cleared = h.Controller.ClearPersistedState();
        Assert.True(cleared.Success);
        Assert.Null(h.Store.Load());

        using var applyAuto = new Harness();
        applyAuto.SetCapacity(80);
        applyAuto.SetCharge("[inhibit-charge] auto\n");
        applyAuto.Store.Save(ChargeMode.Auto);
        var restoreAuto = applyAuto.Controller.ApplyPersisted();
        Assert.True(restoreAuto.Success);
        Assert.True(restoreAuto.Changed);
        Assert.Equal(ChargeMode.Auto, restoreAuto.AppliedMode);
        Assert.Equal(ChargeMode.InhibitCharge, restoreAuto.PreviousMode);
        Assert.Equal("auto\n", Assert.Single(applyAuto.Io.Writes).Contents);
        Assert.Contains("[auto]", applyAuto.ChargeText);

        h.Store.Clear();
        var noState = h.Controller.ApplyPersisted();
        Assert.True(noState.Success);
        Assert.False(noState.Changed);
        Assert.Single(h.Io.Writes);

        using var malformed = new Harness();
        malformed.SetCapacity(80);
        var statePath = Path.Combine(malformed.Fs.Root, "config/ayaneo-toolkit/state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, "{not json");
        var malformedResult = malformed.Controller.ApplyPersisted();
        Assert.Equal(ChargeErrorCodes.PersistenceFailed, malformedResult.Error!.Code);
        Assert.Empty(malformed.Io.Writes);
        Assert.Throws<InvalidDataException>(() => malformed.Store.Load());
        foreach (var invalidState in new[]
                 {
                     "[]",
                     "{\"schemaVersion\":2,\"desiredChargeMode\":\"auto\"}",
                     "{\"schemaVersion\":1}",
                     "{\"schemaVersion\":1,\"desiredChargeMode\":\"force-discharge\"}",
                 })
        {
            File.WriteAllText(statePath, invalidState);
            Assert.Throws<InvalidDataException>(() => malformed.Store.Load());
            var invalidResult = malformed.Controller.ApplyPersisted();
            Assert.Equal(ChargeErrorCodes.PersistenceFailed, invalidResult.Error!.Code);
            Assert.Empty(malformed.Io.Writes);
        }

        using var acOff = new Harness();
        acOff.SetCapacity(80);
        acOff.SetAc(false);
        acOff.Store.Save(ChargeMode.InhibitCharge);
        var refused = acOff.Controller.ApplyPersisted();
        Assert.Equal(ChargeErrorCodes.AcOffline, refused.Error!.Code);
        Assert.Empty(acOff.Io.Writes);
        Assert.Equal(ChargeMode.InhibitCharge, acOff.Store.Load());
    }

    [Fact]
    public void PersistenceFailureAfterWriteRollsBackHardware()
    {
        using var h = new Harness();
        h.SetCapacity(80);
        var stateDirectory = Path.Combine(h.Fs.Root, "state-is-a-directory");
        Directory.CreateDirectory(stateDirectory);
        var controller = new ChargeController(
            new HardwareProbe(h.Fs.Root),
            h.Io,
            new ChargeStateStore(stateDirectory),
            TimeSpan.FromSeconds(2));

        var result = controller.SetMode(ChargeMode.InhibitCharge);

        Assert.False(result.Success);
        Assert.Equal(ChargeErrorCodes.PersistenceFailed, result.Error!.Code);
        Assert.Contains("rolled back to 'auto'", result.Error.Message);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal("inhibit-charge\n", h.Io.Writes[0].Contents);
        Assert.Equal("auto\n", h.Io.Writes[1].Contents);
        Assert.Equal("[auto] inhibit-charge\n", h.ChargeText);
    }

    [Fact]
    public async Task ConcurrentOperationsAreSerializedAndRespectTimeout()
    {
        using var h = new Harness(TimeSpan.FromSeconds(2));
        h.SetCapacity(80);
        h.Io.EnteredFirstWrite = new ManualResetEventSlim();
        h.Io.ReleaseFirstWrite = new ManualResetEventSlim();
        var secondController = new ChargeController(new HardwareProbe(h.Fs.Root), h.Io, h.Store, TimeSpan.FromSeconds(2));

        var first = Task.Run(() => h.Controller.SetMode(ChargeMode.InhibitCharge));
        Assert.True(h.Io.EnteredFirstWrite.Wait(TimeSpan.FromSeconds(2)));
        var second = Task.Run(() => secondController.SetMode(ChargeMode.Auto));
        await Task.Delay(100);
        Assert.False(second.IsCompleted);
        h.Io.ReleaseFirstWrite.Set();
        var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(results, result => Assert.True(result.Success));
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal("inhibit-charge\n", h.Io.Writes[0].Contents);
        Assert.Equal("auto\n", h.Io.Writes[1].Contents);
        var lockPath = h.Store.StatePath + ".lock";
        Assert.True(File.Exists(lockPath));
        if (OperatingSystem.IsLinux())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite, File.GetUnixFileMode(lockPath));

        using var timeoutHarness = new Harness(TimeSpan.FromMilliseconds(100));
        timeoutHarness.SetCapacity(80);
        timeoutHarness.Io.EnteredFirstWrite = new ManualResetEventSlim();
        timeoutHarness.Io.ReleaseFirstWrite = new ManualResetEventSlim();
        var sharedLock = Path.Combine(timeoutHarness.Fs.Root, "lock/charge.lock");
        Directory.CreateDirectory(Path.Combine(timeoutHarness.Fs.Root, "lock"));
        var firstController = new ChargeController(
            new HardwareProbe(timeoutHarness.Fs.Root),
            timeoutHarness.Io,
            new ChargeStateStore(Path.Combine(timeoutHarness.Fs.Root, "config/a/state.json")),
            TimeSpan.FromSeconds(2),
            sharedLock);
        var secondTimeoutController = new ChargeController(
            new HardwareProbe(timeoutHarness.Fs.Root),
            timeoutHarness.Io,
            new ChargeStateStore(Path.Combine(timeoutHarness.Fs.Root, "config/b/state.json")),
            TimeSpan.FromMilliseconds(100),
            sharedLock);
        var slow = Task.Run(() => firstController.SetMode(ChargeMode.InhibitCharge));
        Assert.True(timeoutHarness.Io.EnteredFirstWrite.Wait(TimeSpan.FromSeconds(2)));
        var timedOut = secondTimeoutController.SetMode(ChargeMode.Auto);
        Assert.False(timedOut.Success);
        Assert.Equal(ChargeErrorCodes.Timeout, timedOut.Error!.Code);
        timeoutHarness.Io.ReleaseFirstWrite.Set();
        var slowResult = await slow.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(slowResult.Success);
        Assert.Single(timeoutHarness.Io.Writes);
    }

    [Fact]
    public async Task ConcurrentStateSavesLeaveValidState()
    {
        using var fs = new TempSysfs();
        var store = new ChargeStateStore(Path.Combine(fs.Root, "config/ayaneo-toolkit/state.json"));

        var saves = Enumerable.Range(0, 20)
            .Select(i => Task.Run(() => store.Save(i % 2 == 0 ? ChargeMode.Auto : ChargeMode.InhibitCharge)));
        await Task.WhenAll(saves);

        Assert.NotNull(store.Load());
        Assert.Empty(Directory.GetFiles(Path.Combine(fs.Root, "config/ayaneo-toolkit"), "*.tmp"));
    }

    [Fact]
    public void ProductionConstructorsAreHardcodedAndNotPubliclyInjectable()
    {
        Assert.Equal(20, ChargeSafety.LowBatteryThresholdPercent);
        Assert.Equal("/sys", HardwareProbe.DefaultSysfsRoot);
        Assert.Equal("/run/ayaneo-toolkit/charge.lock", ChargeController.DefaultLockPath);
        Assert.Empty(Assert.Single(typeof(ChargeController).GetConstructors()).GetParameters());
        Assert.Empty(Assert.Single(typeof(ChargeStateStore).GetConstructors()).GetParameters());
        var managedMethod = typeof(ChargeController).GetMethod("SetModeManaged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(managedMethod);
        Assert.False(managedMethod!.IsPublic);
        Assert.EndsWith(Path.Combine("ayaneo-toolkit", "state.json"), ChargeStateStore.DefaultStatePath());

        using var h = new Harness();
        h.SetCapacity(80);
        Assert.True(h.Controller.SetMode(ChargeMode.InhibitCharge).Success);
        Assert.All(h.Io.Writes, write => Assert.StartsWith(Path.GetFullPath(h.Fs.Root), write.Path));
    }
}
