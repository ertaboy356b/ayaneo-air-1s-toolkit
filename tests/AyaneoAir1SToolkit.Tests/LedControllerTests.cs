using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class LedControllerTests
{
    private sealed class Harness : IDisposable
    {
        public TempSysfs Fs { get; } = new();
        public SimulatedLedIo Io { get; }
        public LedStateStore Store { get; }
        public LedController Controller { get; }

        public Harness(TimeSpan? timeout = null, bool createAir1S = true)
        {
            if (createAir1S)
                Fs.CreateAir1S();
            Io = new SimulatedLedIo(Fs);
            Store = new LedStateStore(Path.Combine(Fs.Root, "config/ayaneo-toolkit/led-state.json"));
            Directory.CreateDirectory(Path.Combine(Fs.Root, "config/ayaneo-toolkit"));
            Controller = new LedController(new HardwareProbe(Fs.Root), Io, Store, timeout ?? TimeSpan.FromSeconds(2));
        }

        public string LedDir => Path.Combine(Fs.Root, "class/leds/ayaneo:rgb:joystick_rings");
        public string BrightnessText => File.ReadAllText(Path.Combine(LedDir, "brightness"));
        public string IntensityText => File.ReadAllText(Path.Combine(LedDir, "multi_intensity"));
        public string SuspendText => File.ReadAllText(Path.Combine(LedDir, "suspend_mode"));

        public void WriteLed(string attr, string content) => Fs.Write("class/leds/ayaneo:rgb:joystick_rings/" + attr, content);

        public void Dispose() => Fs.Dispose();
    }

    [Fact]
    public void SetOnColorWritesIntensityThenBrightnessAndPersists()
    {
        using var h = new Harness();

        var result = h.Controller.Set(new LedSetRequest(On: true, Brightness: 128, Color: new LedColor(255, 0, 128)));

        Assert.True(result.Success);
        Assert.True(result.Changed);
        Assert.Equal(128, result.AppliedState!.Brightness);
        Assert.Equal(new LedColor(255, 0, 128), result.AppliedState.Color);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.EndsWith("/multi_intensity", h.Io.Writes[0].Path);
        Assert.Equal("255 0 128\n", h.Io.Writes[0].Contents);
        Assert.EndsWith("/brightness", h.Io.Writes[1].Path);
        Assert.Equal("128\n", h.Io.Writes[1].Contents);
        Assert.Equal("128\n", h.BrightnessText);
        Assert.Equal("255 0 128\n", h.IntensityText);
        Assert.Equal("[oem] keep off\n", h.SuspendText);
        Assert.DoesNotContain(h.Io.Writes, write => write.Path.EndsWith("/trigger", StringComparison.Ordinal));
        var persisted = h.Store.Load();
        Assert.NotNull(persisted);
        Assert.Equal(128, persisted!.Brightness);
        Assert.Equal(new LedColor(255, 0, 128), persisted.Color);
        Assert.Null(persisted.SuspendMode);
    }

    [Fact]
    public void ColorChannelOrderFollowsMultiIndexAndClamps()
    {
        using var h = new Harness();
        h.WriteLed("multi_index", "blue green red\n");

        var result = h.Controller.Set(new LedSetRequest(On: true, Brightness: 999, Color: new LedColor(300, -10, 64)));

        Assert.True(result.Success);
        Assert.Equal(255, result.AppliedState!.Brightness);
        Assert.Equal("64 0 255\n", h.Io.Writes[0].Contents);
        Assert.Equal("255\n", h.Io.Writes[1].Contents);
        Assert.Equal("64 0 255\n", h.IntensityText);
        Assert.Equal(new LedColor(255, 0, 64), result.AppliedState.Color);
    }

    [Fact]
    public void OffWritesBrightnessZeroOnlyAndOnUsesExistingColor()
    {
        using var h = new Harness();
        Assert.True(h.Controller.Set(new LedSetRequest(On: true, Brightness: 80, Color: new LedColor(10, 20, 30))).Success);
        h.Io.Writes.Clear();

        var off = h.Controller.Set(new LedSetRequest(On: false, Color: new LedColor(10, 20, 30)));
        Assert.True(off.Success);
        Assert.True(off.Changed);
        Assert.Equal(0, off.AppliedState!.Brightness);
        var offWrite = Assert.Single(h.Io.Writes);
        Assert.EndsWith("/brightness", offWrite.Path);
        Assert.Equal("0\n", offWrite.Contents);
        Assert.Equal("0\n", h.BrightnessText);
        h.Io.Writes.Clear();

        var on = h.Controller.Set(new LedSetRequest(On: true));
        Assert.True(on.Success);
        Assert.Equal(255, on.AppliedState!.Brightness);
        Assert.Equal("10 20 30\n", h.IntensityText);
        Assert.Equal(255, int.Parse(h.BrightnessText.Trim()));
        Assert.Single(h.Io.Writes);
    }

    [Fact]
    public void IdempotentSetSkipsWrites()
    {
        using var h = new Harness();
        Assert.True(h.Controller.Set(new LedSetRequest(On: true, Brightness: 50, Color: new LedColor(1, 2, 3))).Success);
        h.Io.Writes.Clear();

        var result = h.Controller.Set(new LedSetRequest(On: true, Brightness: 50, Color: new LedColor(1, 2, 3)));

        Assert.True(result.Success);
        Assert.False(result.Changed);
        Assert.Empty(h.Io.Writes);
    }

    [Fact]
    public void SuspendModeWritesOnlyWhenAdvertisedAndRejectsUnsupported()
    {
        using var h = new Harness();

        var keep = h.Controller.Set(new LedSetRequest(SuspendMode: "keep"));
        Assert.True(keep.Success);
        Assert.True(keep.Changed);
        Assert.Equal("keep", keep.AppliedState!.SuspendMode);
        var write = Assert.Single(h.Io.Writes);
        Assert.EndsWith("/suspend_mode", write.Path);
        Assert.Equal("keep\n", write.Contents);
        Assert.Contains("[keep]", h.SuspendText);
        Assert.Equal("keep", h.Store.Load()!.SuspendMode);

        h.Io.Writes.Clear();
        h.WriteLed("suspend_mode", "[oem] keep off\n");
        h.WriteLed("suspend_mode", "[oem] off\n");
        var notAdvertised = h.Controller.Set(new LedSetRequest(SuspendMode: "keep"));
        Assert.False(notAdvertised.Success);
        Assert.Equal(LedErrorCodes.ModeNotAdvertised, notAdvertised.Error!.Code);
        Assert.Empty(h.Io.Writes);

        var invalid = h.Controller.Set(new LedSetRequest(SuspendMode: "bogus"));
        Assert.Equal(LedErrorCodes.InvalidArgument, invalid.Error!.Code);
        Assert.Empty(h.Io.Writes);
    }

    [Fact]
    public void PersistedSuspendIsPreservedButNotWrittenOnColorOnlySet()
    {
        using var h = new Harness();
        h.Store.Save(new LedDesiredState(0, new LedColor(0, 0, 0), "keep"));
        h.WriteLed("suspend_mode", "[oem] keep off\n");

        var set = h.Controller.Set(new LedSetRequest(On: true, Brightness: 77, Color: new LedColor(1, 2, 3)));

        Assert.True(set.Success);
        Assert.True(set.Changed);
        Assert.Equal("keep", set.AppliedState!.SuspendMode);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.DoesNotContain(h.Io.Writes, write => write.Path.EndsWith("/suspend_mode", StringComparison.Ordinal));
        Assert.Equal("[oem] keep off\n", h.SuspendText);
        Assert.Equal("keep", h.Store.Load()!.SuspendMode);

        h.Io.Writes.Clear();
        var apply = h.Controller.ApplyPersisted();
        Assert.True(apply.Success);
        Assert.True(apply.Changed);
        var suspendWrite = Assert.Single(h.Io.Writes);
        Assert.EndsWith("/suspend_mode", suspendWrite.Path);
        Assert.Equal("keep\n", suspendWrite.Contents);
        Assert.Contains("[keep]", h.SuspendText);
    }

    [Fact]
    public void PersistedSuspendMissingOrUnadvertisedDoesNotBlockColorOnlySet()
    {
        using var missing = new Harness();
        missing.Store.Save(new LedDesiredState(0, new LedColor(0, 0, 0), "keep"));
        File.Delete(Path.Combine(missing.LedDir, "suspend_mode"));

        var missingSet = missing.Controller.Set(new LedSetRequest(On: true, Brightness: 50, Color: new LedColor(4, 5, 6)));

        Assert.True(missingSet.Success);
        Assert.Equal(2, missing.Io.Writes.Count);
        Assert.Equal("keep", missing.Store.Load()!.SuspendMode);
        missing.Io.Writes.Clear();
        var missingApply = missing.Controller.ApplyPersisted();
        Assert.True(missingApply.Success);
        Assert.Equal(LedErrorCodes.SuspendModeUnavailable, missingApply.Warning!.Code);
        Assert.Null(missingApply.Error);
        Assert.Empty(missing.Io.Writes);

        using var unadvertised = new Harness();
        unadvertised.Store.Save(new LedDesiredState(0, new LedColor(0, 0, 0), "keep"));
        unadvertised.WriteLed("suspend_mode", "[oem] off\n");

        var unadvertisedSet = unadvertised.Controller.Set(new LedSetRequest(On: true, Brightness: 50, Color: new LedColor(4, 5, 6)));

        Assert.True(unadvertisedSet.Success);
        Assert.Equal(2, unadvertised.Io.Writes.Count);
        Assert.Equal("keep", unadvertised.Store.Load()!.SuspendMode);
        unadvertised.Io.Writes.Clear();
        var unadvertisedApply = unadvertised.Controller.ApplyPersisted();
        Assert.True(unadvertisedApply.Success);
        Assert.Equal(LedErrorCodes.ModeNotAdvertised, unadvertisedApply.Warning!.Code);
        Assert.Null(unadvertisedApply.Error);
        Assert.Empty(unadvertised.Io.Writes);
    }

    [Fact]
    public void PersistedSuspendUnwritableDoesNotBlockColorOnlySetButApplyFails()
    {
        using var h = new Harness();
        h.Store.Save(new LedDesiredState(0, new LedColor(0, 0, 0), "keep"));
        h.Io.FailWritesByPathSuffix["/suspend_mode"] = new UnauthorizedAccessException("denied");

        var set = h.Controller.Set(new LedSetRequest(On: true, Brightness: 60, Color: new LedColor(7, 8, 9)));

        Assert.True(set.Success);
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.DoesNotContain(h.Io.Writes, write => write.Path.EndsWith("/suspend_mode", StringComparison.Ordinal));
        Assert.Equal("keep", h.Store.Load()!.SuspendMode);

        var apply = h.Controller.ApplyPersisted();
        Assert.True(apply.Success);
        Assert.Equal(LedErrorCodes.PermissionDenied, apply.Warning!.Code);
        Assert.Null(apply.Error);
        Assert.Equal("60\n", h.BrightnessText);
        Assert.Equal("7 8 9\n", h.IntensityText);
        Assert.Equal("[oem] keep off\n", h.SuspendText);
    }

    [Fact]
    public void ApplyPersistedAppliesColorWhenPersistedSuspendUnwritableOrMissing()
    {
        using var h = new Harness();
        h.Store.Save(new LedDesiredState(70, new LedColor(11, 22, 33), "keep"));
        h.Io.FailWritesByPathSuffix["/suspend_mode"] = new UnauthorizedAccessException("denied");

        var apply = h.Controller.ApplyPersisted();

        Assert.True(apply.Success);
        Assert.True(apply.Changed);
        Assert.Equal(LedErrorCodes.PermissionDenied, apply.Warning!.Code);
        Assert.Equal("11 22 33\n", h.IntensityText);
        Assert.Equal("70\n", h.BrightnessText);
        Assert.Equal("[oem] keep off\n", h.SuspendText);
        Assert.Equal("11 22 33\n", h.Io.Writes[0].Contents);
        Assert.Equal("70\n", h.Io.Writes[1].Contents);

        using var missing = new Harness();
        missing.Store.Save(new LedDesiredState(40, new LedColor(1, 2, 3), "keep"));
        File.Delete(Path.Combine(missing.LedDir, "suspend_mode"));

        var missingApply = missing.Controller.ApplyPersisted();

        Assert.True(missingApply.Success);
        Assert.True(missingApply.Changed);
        Assert.Equal(LedErrorCodes.SuspendModeUnavailable, missingApply.Warning!.Code);
        Assert.Equal("1 2 3\n", missing.IntensityText);
        Assert.Equal("40\n", missing.BrightnessText);
    }

    [Fact]
    public void MissingSuspendModeIsUnsupportedButColorStillWorks()
    {
        using var h = new Harness();
        File.Delete(Path.Combine(h.LedDir, "suspend_mode"));

        var suspend = h.Controller.Set(new LedSetRequest(On: true, Brightness: 10, SuspendMode: "keep"));
        Assert.False(suspend.Success);
        Assert.Equal(LedErrorCodes.SuspendModeUnavailable, suspend.Error!.Code);
        Assert.Empty(h.Io.Writes);

        var color = h.Controller.Set(new LedSetRequest(On: true, Brightness: 10, Color: new LedColor(9, 8, 7)));
        Assert.True(color.Success);
        Assert.Equal(2, h.Io.Writes.Count);
        var status = h.Controller.GetStatus();
        Assert.True(status.SuspendModeSupported == false);
    }

    [Fact]
    public void SuspendPermissionFailureRollsBackColorAndBrightness()
    {
        using var h = new Harness();
        Assert.True(h.Controller.Set(new LedSetRequest(On: true, Brightness: 30, Color: new LedColor(1, 2, 3))).Success);
        h.Io.Writes.Clear();
        h.Io.FailWritesByPathSuffix["/suspend_mode"] = new UnauthorizedAccessException("denied");

        var result = h.Controller.Set(new LedSetRequest(On: true, Brightness: 99, Color: new LedColor(9, 9, 9), SuspendMode: "keep"));

        Assert.False(result.Success);
        Assert.Equal(LedErrorCodes.PermissionDenied, result.Error!.Code);
        Assert.Contains("rolled back", result.Error.Message);
        Assert.Equal(30, int.Parse(h.BrightnessText.Trim()));
        Assert.Equal("1 2 3\n", h.IntensityText);
        Assert.Equal("[oem] keep off\n", h.SuspendText);
        var persisted = h.Store.Load();
        Assert.NotNull(persisted);
        Assert.Equal(30, persisted!.Brightness);
        Assert.Equal(new LedColor(1, 2, 3), persisted.Color);
    }

    [Fact]
    public void ReadBackMismatchRollsBack()
    {
        using var h = new Harness();
        h.Io.OverrideStoredTextOnce = "garbage\n";

        var result = h.Controller.Set(new LedSetRequest(On: true, Brightness: 55, Color: new LedColor(4, 5, 6)));

        Assert.False(result.Success);
        Assert.Equal(LedErrorCodes.ReadBackMismatch, result.Error!.Code);
        Assert.Contains("rolled back", result.Error.Message);
        Assert.Equal("0\n", h.BrightnessText);
        Assert.Equal("0 0 0\n", h.IntensityText);
        Assert.Null(h.Store.Load());
    }

    [Fact]
    public void WriteErrorsMapGracefully()
    {
        using var h = new Harness();
        h.Io.NextWriteException = new UnauthorizedAccessException("denied");
        var denied = h.Controller.Set(new LedSetRequest(On: true, Brightness: 10, Color: new LedColor(1, 1, 1)));
        Assert.Equal(LedErrorCodes.PermissionDenied, denied.Error!.Code);

        using var invalid = new Harness();
        invalid.Io.NextWriteException = new IOException("invalid", 22);
        Assert.Equal(LedErrorCodes.InvalidArgument, invalid.Controller.Set(new LedSetRequest(On: true, Brightness: 10)).Error!.Code);

        using var busy = new Harness();
        busy.Io.NextWriteException = new IOException("busy", 16);
        Assert.Equal(LedErrorCodes.Busy, busy.Controller.Set(new LedSetRequest(On: true, Brightness: 10)).Error!.Code);

        using var timedOut = new Harness();
        timedOut.Io.NextWriteException = new IOException("timeout", 110);
        Assert.Equal(LedErrorCodes.Timeout, timedOut.Controller.Set(new LedSetRequest(On: true, Brightness: 10)).Error!.Code);

        using var perm = new Harness();
        perm.Io.NextWriteException = new IOException("perm", 1);
        Assert.Equal(LedErrorCodes.PermissionDenied, perm.Controller.Set(new LedSetRequest(On: true, Brightness: 10)).Error!.Code);
    }

    [Fact]
    public void MissingMalformedWrongDeviceAndUnsupportedIndexFailClosed()
    {
        using var wrong = new Harness();
        wrong.Fs.Write("class/dmi/id/product_name", "OTHER\n");
        Assert.Equal(LedErrorCodes.UnsupportedDevice, wrong.Controller.Set(new LedSetRequest(On: true)).Error!.Code);
        Assert.Empty(wrong.Io.Writes);

        using var missing = new Harness();
        File.Delete(Path.Combine(missing.LedDir, "brightness"));
        Assert.Equal(LedErrorCodes.InterfaceUnavailable, missing.Controller.Set(new LedSetRequest(On: true)).Error!.Code);
        Assert.Empty(missing.Io.Writes);

        using var malformed = new Harness();
        malformed.WriteLed("multi_intensity", "1 2\n");
        Assert.Equal(LedErrorCodes.MalformedAttribute, malformed.Controller.Set(new LedSetRequest(On: true)).Error!.Code);
        Assert.Empty(malformed.Io.Writes);

        using var badIndex = new Harness();
        badIndex.WriteLed("multi_index", "red green yellow\n");
        Assert.Equal(LedErrorCodes.UnsupportedAttributeValue, badIndex.Controller.Set(new LedSetRequest(On: true)).Error!.Code);
        Assert.Empty(badIndex.Io.Writes);

        using var badSuspend = new Harness();
        badSuspend.WriteLed("suspend_mode", "oem keep off\n");
        Assert.Equal(LedErrorCodes.MalformedAttribute, badSuspend.Controller.GetStatus().InterfaceState == LedInterfaceState.Malformed ? LedErrorCodes.MalformedAttribute : "unexpected");
    }

    [Fact]
    public void PersistenceSaveLoadClearApplyMalformedAndFailureRollback()
    {
        using var h = new Harness();
        Assert.Null(h.Store.Load());
        var desired = new LedDesiredState(77, new LedColor(10, 20, 30), "off");
        h.Store.Save(desired);
        Assert.Equal(desired, h.Store.Load());
        h.Store.Clear();
        Assert.Null(h.Store.Load());

        h.Store.Save(new LedDesiredState(88, new LedColor(7, 8, 9), null));
        var apply = h.Controller.ApplyPersisted();
        Assert.True(apply.Success);
        Assert.True(apply.Changed);
        Assert.Equal(88, apply.AppliedState!.Brightness);
        Assert.Equal("7 8 9\n", h.Io.Writes[0].Contents);
        Assert.Equal("88\n", h.Io.Writes[1].Contents);
        h.Io.Writes.Clear();
        var again = h.Controller.ApplyPersisted();
        Assert.True(again.Success);
        Assert.False(again.Changed);
        Assert.Empty(h.Io.Writes);

        var cleared = h.Controller.ClearPersistedState();
        Assert.True(cleared.Success);
        Assert.Null(h.Store.Load());
        var noState = h.Controller.ApplyPersisted();
        Assert.True(noState.Success);
        Assert.False(noState.Changed);
        Assert.Empty(h.Io.Writes);

        using var malformed = new Harness();
        var statePath = malformed.Store.StatePath;
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        foreach (var bad in new[]
                 {
                     "{bad",
                     "[]",
                     "{\"schemaVersion\":2,\"brightness\":10,\"color\":{\"red\":1,\"green\":2,\"blue\":3},\"suspendMode\":null}",
                     "{\"schemaVersion\":1,\"brightness\":256,\"color\":{\"red\":1,\"green\":2,\"blue\":3},\"suspendMode\":null}",
                     "{\"schemaVersion\":1,\"brightness\":10,\"color\":{\"red\":1,\"green\":2},\"suspendMode\":null}",
                     "{\"schemaVersion\":1,\"brightness\":10,\"color\":{\"red\":1,\"green\":2,\"blue\":3},\"suspendMode\":\"bogus\"}",
                 })
        {
            File.WriteAllText(statePath, bad);
            Assert.Throws<InvalidDataException>(() => malformed.Store.Load());
            var result = malformed.Controller.ApplyPersisted();
            Assert.Equal(LedErrorCodes.PersistenceFailed, result.Error!.Code);
            Assert.Empty(malformed.Io.Writes);
        }

        using var failSave = new Harness();
        var parentFile = Path.Combine(failSave.Fs.Root, "parent-is-file");
        File.WriteAllText(parentFile, "x");
        var badStatePath = Path.Combine(parentFile, "led-state.json");
        Directory.CreateDirectory(Path.Combine(failSave.Fs.Root, "lock"));
        var controller = new LedController(
            new HardwareProbe(failSave.Fs.Root),
            failSave.Io,
            new LedStateStore(badStatePath),
            TimeSpan.FromSeconds(2),
            Path.Combine(failSave.Fs.Root, "lock/led.lock"));
        var failing = controller.Set(new LedSetRequest(On: true, Brightness: 44, Color: new LedColor(5, 6, 7)));
        Assert.False(failing.Success);
        Assert.Equal(LedErrorCodes.PersistenceFailed, failing.Error!.Code);
        Assert.Contains("rolled back", failing.Error.Message);
        Assert.Equal("0\n", failSave.BrightnessText);
        Assert.Equal("0 0 0\n", failSave.IntensityText);
    }

    [Fact]
    public async Task ConcurrentOperationsAreSerializedRespectTimeoutAndLockMode()
    {
        using var h = new Harness(TimeSpan.FromSeconds(2));
        h.Io.EnteredFirstWrite = new ManualResetEventSlim();
        h.Io.ReleaseFirstWrite = new ManualResetEventSlim();
        var secondController = new LedController(new HardwareProbe(h.Fs.Root), h.Io, h.Store, TimeSpan.FromSeconds(2));

        var first = Task.Run(() => h.Controller.Set(new LedSetRequest(On: true, Brightness: 20, Color: new LedColor(1, 1, 1))));
        Assert.True(h.Io.EnteredFirstWrite.Wait(TimeSpan.FromSeconds(2)));
        var second = Task.Run(() => secondController.Set(new LedSetRequest(On: true, Brightness: 30, Color: new LedColor(2, 2, 2))));
        await Task.Delay(100);
        Assert.False(second.IsCompleted);
        h.Io.ReleaseFirstWrite.Set();
        var results = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(results, result => Assert.True(result.Success));
        var lockPath = h.Store.StatePath + ".lock";
        Assert.True(File.Exists(lockPath));
        if (OperatingSystem.IsLinux())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite, File.GetUnixFileMode(lockPath));

        using var timeoutHarness = new Harness(TimeSpan.FromMilliseconds(100));
        timeoutHarness.Io.EnteredFirstWrite = new ManualResetEventSlim();
        timeoutHarness.Io.ReleaseFirstWrite = new ManualResetEventSlim();
        var sharedLock = Path.Combine(timeoutHarness.Fs.Root, "lock/led.lock");
        Directory.CreateDirectory(Path.Combine(timeoutHarness.Fs.Root, "lock"));
        var firstController = new LedController(
            new HardwareProbe(timeoutHarness.Fs.Root),
            timeoutHarness.Io,
            new LedStateStore(Path.Combine(timeoutHarness.Fs.Root, "config/a/led-state.json")),
            TimeSpan.FromSeconds(2),
            sharedLock);
        var secondTimeoutController = new LedController(
            new HardwareProbe(timeoutHarness.Fs.Root),
            timeoutHarness.Io,
            new LedStateStore(Path.Combine(timeoutHarness.Fs.Root, "config/b/led-state.json")),
            TimeSpan.FromMilliseconds(100),
            sharedLock);
        var slow = Task.Run(() => firstController.Set(new LedSetRequest(On: true, Brightness: 10, Color: new LedColor(3, 3, 3))));
        Assert.True(timeoutHarness.Io.EnteredFirstWrite.Wait(TimeSpan.FromSeconds(2)));
        var timedOut = secondTimeoutController.Set(new LedSetRequest(On: true, Brightness: 11, Color: new LedColor(4, 4, 4)));
        Assert.False(timedOut.Success);
        Assert.Equal(LedErrorCodes.Timeout, timedOut.Error!.Code);
        timeoutHarness.Io.ReleaseFirstWrite.Set();
        var slowResult = await slow.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(slowResult.Success);
    }

    [Fact]
    public void ProductionConstructorsHardcodedAndWritesStayInTempRoot()
    {
        Assert.Equal("/run/ayaneo-toolkit/led.lock", LedController.DefaultLockPath);
        Assert.Empty(Assert.Single(typeof(LedController).GetConstructors()).GetParameters());
        Assert.Empty(Assert.Single(typeof(LedStateStore).GetConstructors()).GetParameters());
        Assert.EndsWith(Path.Combine("ayaneo-toolkit", "led-state.json"), LedStateStore.DefaultStatePath());

        using var h = new Harness();
        Assert.True(h.Controller.Set(new LedSetRequest(On: true, Brightness: 40, Color: new LedColor(8, 9, 10), SuspendMode: "oem")).Success);
        Assert.All(h.Io.Writes, write => Assert.StartsWith(Path.GetFullPath(h.Fs.Root), write.Path));
        Assert.DoesNotContain(h.Io.Writes, write => write.Path.EndsWith("/trigger", StringComparison.Ordinal));
    }
}
