using System.Text.Json;
using AyaneoAir1SToolkit.Cli;
using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class CliTests
{
    private static (int ExitCode, string Stdout, string Stderr) Run(
        string[] args,
        string? sysfsRoot = null,
        DaemonProbe? daemonProbe = null)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var probe = sysfsRoot is null ? null : new HardwareProbe(sysfsRoot);
        var exit = CliRunner.Run(args, stdout, stderr, probe, daemonProbe: daemonProbe);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void StatusOutputsVersionedJsonAndExitZero()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();

        var (exit, stdout, stderr) = Run(["status"], fs.Root);

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("status", root.GetProperty("command").GetString());
        Assert.True(root.GetProperty("device").GetProperty("supported").GetBoolean());
        Assert.Equal("AIR 1S", root.GetProperty("device").GetProperty("productName").GetString());
        Assert.Equal(97, root.GetProperty("battery").GetProperty("capacity").GetInt32());
        Assert.Equal("Charging", root.GetProperty("battery").GetProperty("status").GetString());
        var metrics = root.GetProperty("battery").GetProperty("metrics");
        Assert.Equal(97, metrics.GetProperty("capacityPercent").GetInt32());
        Assert.Equal(0, metrics.GetProperty("powerWatts").GetDouble());
        Assert.Equal(0, metrics.GetProperty("chargeRatePercentPerHour").GetDouble());
        Assert.Equal("97%", metrics.GetProperty("batteryPercentText").GetString());
        Assert.Equal("0.0 W", metrics.GetProperty("powerText").GetString());
        Assert.Equal("0.0%/h", metrics.GetProperty("chargeRateText").GetString());
        Assert.Contains("BMS battery power (power_now)", metrics.GetProperty("powerTooltip").GetString());
        Assert.Contains("not wall input/true bypass", metrics.GetProperty("chargeRateTooltip").GetString());
        Assert.True(root.GetProperty("charge").GetProperty("supportsInhibitCharge").GetBoolean());
        Assert.Equal("auto", root.GetProperty("charge").GetProperty("current").GetString());
        Assert.True(root.GetProperty("led").GetProperty("available").GetBoolean());
        Assert.Equal(192, LedScale.Air1SMaxChannel);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
    }

    [Fact]
    public void StatusOutputsDerivedBatteryMetricsForChargingPower()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();
        fs.Write("class/power_supply/BAT0/status", "Charging\n");
        fs.Write("class/power_supply/BAT0/power_now", "11300000\n");
        fs.Write("class/power_supply/BAT0/energy_full", "37110000\n");

        var (exit, stdout, _) = Run(["status"], fs.Root);

        Assert.Equal(CliExitCodes.Success, exit);
        using var doc = JsonDocument.Parse(stdout);
        var metrics = doc.RootElement.GetProperty("battery").GetProperty("metrics");
        Assert.Equal(97, metrics.GetProperty("capacityPercent").GetInt32());
        Assert.Equal(11.3, metrics.GetProperty("powerWatts").GetDouble(), 6);
        Assert.Equal("11.3 W", metrics.GetProperty("powerText").GetString());
        Assert.Equal("+30.5%/h", metrics.GetProperty("chargeRateText").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public void StatusReportsDaemonLockProbeState()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();
        var lockDir = Path.Combine(fs.Root, "locks");
        Directory.CreateDirectory(lockDir);
        var lockPath = Path.Combine(lockDir, "daemon.lock");
        var probe = new DaemonProbe(lockPath);

        var (freeExit, freeStdout, _) = Run(["status"], fs.Root, probe);
        Assert.Equal(CliExitCodes.Success, freeExit);
        using (var freeDoc = JsonDocument.Parse(freeStdout))
        {
            var daemon = freeDoc.RootElement.GetProperty("daemon");
            Assert.False(daemon.GetProperty("running").GetBoolean());
            Assert.Equal("not-running", daemon.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, daemon.GetProperty("error").ValueKind);
        }

        using (var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var (runningExit, runningStdout, _) = Run(["status"], fs.Root, probe);
            Assert.Equal(CliExitCodes.Success, runningExit);
            using var runningDoc = JsonDocument.Parse(runningStdout);
            var daemon = runningDoc.RootElement.GetProperty("daemon");
            Assert.True(daemon.GetProperty("running").GetBoolean());
            Assert.Equal("running", daemon.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, daemon.GetProperty("error").ValueKind);
        }

        var unknownProbe = new DaemonProbe(Path.Combine(fs.Root, "missing", "daemon.lock"));
        var (unknownExit, unknownStdout, _) = Run(["status"], fs.Root, unknownProbe);
        Assert.Equal(CliExitCodes.Success, unknownExit);
        using (var unknownDoc = JsonDocument.Parse(unknownStdout))
        {
            var daemon = unknownDoc.RootElement.GetProperty("daemon");
            Assert.Equal(JsonValueKind.Null, daemon.GetProperty("running").ValueKind);
            Assert.Equal("unknown", daemon.GetProperty("status").GetString());
            Assert.Contains("lock directory unavailable", daemon.GetProperty("error").GetString());
        }
    }

    [Fact]
    public void CapabilitiesOutputsFeatureFlags()
    {
        using var fs = new TempSysfs();
        fs.CreateAir1S();

        var (exit, stdout, _) = Run(["capabilities"], fs.Root);

        Assert.Equal(CliExitCodes.Success, exit);
        using var doc = JsonDocument.Parse(stdout);
        var features = doc.RootElement.GetProperty("features");
        Assert.True(features.GetProperty("chargeInhibit").GetProperty("available").GetBoolean());
        Assert.True(features.GetProperty("ledRgb").GetProperty("available").GetBoolean());
        Assert.True(features.GetProperty("ledSuspendMode").GetProperty("available").GetBoolean());
    }

    [Fact]
    public void UnsupportedDeviceExitsTwoWithJson()
    {
        using var fs = new TempSysfs();
        fs.Write("class/dmi/id/product_name", "NOT AYANEO\n");
        fs.Write("class/dmi/id/sys_vendor", "OTHER\n");

        var (exit, stdout, _) = Run(["status"], fs.Root);

        Assert.Equal(CliExitCodes.UnsupportedDevice, exit);
        using var doc = JsonDocument.Parse(stdout);
        Assert.False(doc.RootElement.GetProperty("device").GetProperty("supported").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("charge").GetProperty("available").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("led").GetProperty("available").GetBoolean());
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("status extra")]
    [InlineData("status --sysfs /tmp/fake")]
    public void UsageErrorsExitOneWithJson(string commandLine)
    {
        var args = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (exit, stdout, stderr) = Run(args);

        Assert.Equal(CliExitCodes.Usage, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("error").ValueKind);
    }
}
