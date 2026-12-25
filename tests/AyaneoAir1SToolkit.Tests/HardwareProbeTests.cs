using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class HardwareProbeTests
{
    [Fact]
    public void DetectAir1SReadsCapabilitiesAndStatus()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();

        var snapshot = new HardwareProbe(fs.Root).Detect();

        Assert.True(snapshot.IsSupportedDevice);
        Assert.Equal("AIR 1S", snapshot.Device.ProductName);
        Assert.Equal("AYANEO", snapshot.Device.SysVendor);
        Assert.NotNull(snapshot.Charge);
        Assert.True(snapshot.Charge!.SupportsInhibitCharge);
        Assert.Equal("auto", snapshot.Charge.Current);
        Assert.Equal(new[] { "auto", "inhibit-charge" }, snapshot.Charge.Advertised);
        Assert.NotNull(snapshot.Led);
        Assert.Equal(255, snapshot.Led!.MaxBrightness);
        Assert.Equal(new[] { "red", "green", "blue" }, snapshot.Led.MultiIndex);
        Assert.Equal(new[] { 0, 0, 0 }, snapshot.Led.MultiIntensity);
        Assert.Equal(new[] { 255, 255, 255 }, snapshot.Led.MultiMaxIntensity);
        Assert.NotNull(snapshot.Led.SuspendMode);
        Assert.Equal("oem", snapshot.Led.SuspendMode!.Current);
        Assert.Equal(new[] { "oem", "keep", "off" }, snapshot.Led.SuspendMode.Advertised);
        Assert.Equal(97, snapshot.Battery.Capacity);
        Assert.Equal("Charging", snapshot.Battery.Status);
        Assert.True(snapshot.Battery.AcOnline);
        Assert.Equal("auto", snapshot.Battery.ChargeBehaviour);
    }

    [Fact]
    public void DetectSupportsAir1SLimited()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();
        fs.Write("class/dmi/id/product_name", "AIR 1S Limited\n");

        var snapshot = new HardwareProbe(fs.Root).Detect();

        Assert.True(snapshot.IsSupportedDevice);
        Assert.Equal("AIR 1S Limited", snapshot.Device.ProductName);
    }

    [Fact]
    public void UnknownDeviceAndMissingDmiFailClosed()
    {
        using var fs = new TempSysfs();
        fs.Write("class/dmi/id/product_name", "AYANEO 3\n");
        fs.Write("class/dmi/id/sys_vendor", "AYANEO\n");
        var unknown = new HardwareProbe(fs.Root).Detect();
        Assert.False(unknown.IsSupportedDevice);
        Assert.NotNull(unknown.UnsupportedReason);
        Assert.Null(unknown.Charge);
        Assert.Null(unknown.Led);

        using var empty = new TempSysfs();
        var missing = new HardwareProbe(empty.Root).Detect();
        Assert.False(missing.IsSupportedDevice);
        Assert.Equal("DMI identity unavailable", missing.UnsupportedReason);
    }

    [Fact]
    public void MissingAttributesFailClosed()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();
        File.Delete(Path.Combine(fs.Root, "class/power_supply/BAT0/charge_behaviour"));
        File.Delete(Path.Combine(fs.Root, "class/leds/ayaneo:rgb:joystick_rings/brightness"));
        File.Delete(Path.Combine(fs.Root, "class/leds/ayaneo:rgb:joystick_rings/suspend_mode"));

        var snapshot = new HardwareProbe(fs.Root).Detect();

        Assert.True(snapshot.IsSupportedDevice);
        Assert.Null(snapshot.Charge);
        Assert.Null(snapshot.Led);
        Assert.Null(snapshot.Battery.ChargeBehaviour);

        fs.Write("class/leds/ayaneo:rgb:joystick_rings/brightness", "0\n");
        var ledWithoutSuspend = new HardwareProbe(fs.Root).Detect();
        Assert.NotNull(ledWithoutSuspend.Led);
        Assert.Null(ledWithoutSuspend.Led!.SuspendMode);
    }

    [Theory]
    [InlineData("[auto] inhibit-charge", "auto", new[] { "auto", "inhibit-charge" })]
    [InlineData("auto [inhibit-charge]", "inhibit-charge", new[] { "auto", "inhibit-charge" })]
    [InlineData(" [auto]  inhibit-charge \n", "auto", new[] { "auto", "inhibit-charge" })]
    public void ChargeBehaviourParserReadsBracketedCurrent(string text, string current, string[] advertised)
    {
        var parsed = SysfsParsers.ParseChargeBehaviour(text);

        Assert.NotNull(parsed);
        Assert.Equal(current, parsed!.Current);
        Assert.Equal(advertised, parsed.Advertised);
        Assert.True(parsed.SupportsInhibitCharge);
    }

    [Theory]
    [InlineData("auto inhibit-charge")]
    [InlineData("[auto] [inhibit-charge]")]
    [InlineData("[auto] auto")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("[auto")]
    public void ChargeBehaviourParserRejectsMalformedInput(string? text)
    {
        Assert.Null(SysfsParsers.ParseChargeBehaviour(text));
    }

    [Fact]
    public void ChargeBehaviourWithoutInhibitFailsCapability()
    {
        var parsed = SysfsParsers.ParseChargeBehaviour("[auto]");

        Assert.NotNull(parsed);
        Assert.False(parsed!.SupportsInhibitCharge);
    }

    [Fact]
    public void LedParsingRejectsMalformedAttributes()
    {
        Assert.Null(SysfsParsers.ParseInt("not-a-number", 0, 255));
        Assert.Null(SysfsParsers.ParseInt("256", 0, 255));
        Assert.Equal(new[] { 1, 2 }, SysfsParsers.ParseIntList("1 2", 0, 255));
        Assert.Null(SysfsParsers.ParseIntList("1 x 3", 0, 255));
        Assert.Null(SysfsParsers.ParseSuspendMode("oem keep off"));
        Assert.Null(SysfsParsers.ParseSuspendMode("[bogus] oem"));
        Assert.Null(SysfsParsers.ParseSuspendMode("[oem] keep bogus"));
    }

    [Fact]
    public void LedScaleMatchesKernelFormula()
    {
        Assert.Equal(255, LedScale.MaxBrightness);
        Assert.Equal(192, LedScale.Air1SMaxChannel);
        Assert.Equal(192, LedScale.EffectiveChannel(255, 255));
        Assert.Equal(96, LedScale.EffectiveChannel(255, 128));
        Assert.Equal(0, LedScale.EffectiveChannel(0, 255));
        Assert.Equal(1, LedScale.EffectiveChannel(1, 255));
        Assert.Equal(192, LedScale.EffectiveChannel(300, 255));
    }

    [Fact]
    public void ProbeIsReadOnlyOnFakeSysfs()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();
        var before = Directory.GetFiles(fs.Root, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => File.ReadAllText(p));

        _ = new HardwareProbe(fs.Root).Detect();

        var after = Directory.GetFiles(fs.Root, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => File.ReadAllText(p));
        Assert.Equal(before.OrderBy(kv => kv.Key), after.OrderBy(kv => kv.Key));
    }

    [Fact]
    public void ProductionSysfsRootIsHardcodedAndNotPubliclyInjectable()
    {
        Assert.Equal("/sys", HardwareProbe.DefaultSysfsRoot);
        Assert.Equal("/sys", new HardwareProbe().SysfsRoot);
        var publicConstructors = typeof(HardwareProbe).GetConstructors();
        var only = Assert.Single(publicConstructors);
        Assert.Empty(only.GetParameters());
        using var fs = new TempSysfs();
        Assert.Throws<InvalidOperationException>(() => fs.Write("../outside", "x"));
    }
}
