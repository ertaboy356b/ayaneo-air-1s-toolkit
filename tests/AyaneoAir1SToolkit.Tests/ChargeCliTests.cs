using System.Text.Json;
using AyaneoAir1SToolkit.Cli;
using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class ChargeCliTests
{
    private sealed class Harness : IDisposable
    {
        public TempSysfs Fs { get; } = new();
        public SimulatedChargeIo Io { get; }
        public ChargeStateStore Store { get; }
        public ChargeController Controller { get; }

        public Harness(bool createAir1S = true)
        {
            if (createAir1S)
                Fs.CreateAir1S();
            Io = new SimulatedChargeIo(Fs);
            Store = new ChargeStateStore(Path.Combine(Fs.Root, "config/ayaneo-toolkit/state.json"));
            Directory.CreateDirectory(Path.Combine(Fs.Root, "config/ayaneo-toolkit"));
            Controller = new ChargeController(new HardwareProbe(Fs.Root), Io, Store, TimeSpan.FromSeconds(2));
        }

        public (int Exit, string Stdout, string Stderr) Run(params string[] args)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exit = CliRunner.Run(args, stdout, stderr, null, Controller);
            return (exit, stdout.ToString(), stderr.ToString());
        }

        public void Dispose() => Fs.Dispose();
    }

    [Fact]
    public void ChargeStatusReadsJsonWithoutWriting()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        var before = File.ReadAllText(h.Fs.ChargeBehaviourPath);

        var (exit, stdout, stderr) = h.Run("charge", "status");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("charge status", root.GetProperty("command").GetString());
        Assert.Equal("ok", root.GetProperty("charge").GetProperty("state").GetString());
        Assert.Equal("auto", root.GetProperty("charge").GetProperty("current").GetString());
        Assert.True(root.GetProperty("guards").GetProperty("canEnableInhibitCharge").GetBoolean());
        Assert.Equal(20, root.GetProperty("guards").GetProperty("lowBatteryThresholdPercent").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("persisted").GetProperty("desiredMode").ValueKind);
        Assert.Empty(h.Io.Writes);
        Assert.Equal(before, File.ReadAllText(h.Fs.ChargeBehaviourPath));
        Assert.False(File.Exists(h.Store.StatePath));
    }

    [Fact]
    public void ChargeSetWritesSavesStateAndOutputsJson()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");

        var (exit, stdout, stderr) = h.Run("charge", "set", "inhibit-charge");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal("charge set", root.GetProperty("command").GetString());
        Assert.True(root.GetProperty("result").GetProperty("success").GetBoolean());
        Assert.True(root.GetProperty("result").GetProperty("changed").GetBoolean());
        Assert.Equal("inhibit-charge", root.GetProperty("result").GetProperty("appliedMode").GetString());
        Assert.Equal("auto", root.GetProperty("result").GetProperty("previousMode").GetString());
        Assert.Equal("inhibit-charge", root.GetProperty("charge").GetProperty("current").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("errorCode").ValueKind);
        Assert.Equal("inhibit-charge\n", Assert.Single(h.Io.Writes).Contents);
        Assert.Equal(ChargeMode.InhibitCharge, h.Store.Load());
    }

    [Fact]
    public void ChargeToggleAndApplyWorkThroughCli()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        h.Store.Save(ChargeMode.InhibitCharge);

        var (applyExit, applyOut, _) = h.Run("charge", "apply");
        Assert.Equal(CliExitCodes.Success, applyExit);
        using (var doc = JsonDocument.Parse(applyOut))
        {
            Assert.True(doc.RootElement.GetProperty("result").GetProperty("changed").GetBoolean());
            Assert.Equal("inhibit-charge", doc.RootElement.GetProperty("result").GetProperty("appliedMode").GetString());
        }

        var (toggleExit, toggleOut, _) = h.Run("charge", "toggle");
        Assert.Equal(CliExitCodes.Success, toggleExit);
        using (var doc = JsonDocument.Parse(toggleOut))
        {
            Assert.Equal("charge toggle", doc.RootElement.GetProperty("command").GetString());
            Assert.Equal("auto", doc.RootElement.GetProperty("result").GetProperty("appliedMode").GetString());
            Assert.Equal("inhibit-charge", doc.RootElement.GetProperty("result").GetProperty("previousMode").GetString());
        }
        Assert.Equal(ChargeMode.Auto, h.Store.Load());
        Assert.Equal(2, h.Io.Writes.Count);
    }

    [Fact]
    public void ChargeGuardsRefuseWithExitTwoAndNoWrites()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        h.Fs.Write("class/power_supply/ACAD/online", "0\n");

        var (exit, stdout, stderr) = h.Run("charge", "set", "inhibit-charge");

        Assert.Equal(CliExitCodes.UnsupportedDevice, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.False(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean());
        Assert.Equal("ac-offline", doc.RootElement.GetProperty("errorCode").GetString());
        Assert.Empty(h.Io.Writes);
        Assert.Null(h.Store.Load());
    }

    [Fact]
    public void ChargeWriteErrorsExitThreeGracefully()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        h.Io.ThrowOnEveryWrite = true;
        h.Io.NextWriteException = new UnauthorizedAccessException("denied");

        var (exit, stdout, stderr) = h.Run("charge", "set", "inhibit-charge");

        Assert.Equal(CliExitCodes.Error, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal("permission-denied", doc.RootElement.GetProperty("errorCode").GetString());
        Assert.False(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean());
    }

    [Fact]
    public void ChargeStatusPersistenceErrorExitsThree()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        var statePath = h.Store.StatePath;
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, "{malformed");

        var (exit, stdout, stderr) = h.Run("charge", "status");

        Assert.Equal(CliExitCodes.Error, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal("ok", doc.RootElement.GetProperty("charge").GetProperty("state").GetString());
        Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("persisted").GetProperty("error").ValueKind);
        Assert.Empty(h.Io.Writes);

        Directory.CreateDirectory(Path.Combine(h.Fs.Root, "directory-state"));
        var dirStore = new ChargeStateStore(Path.Combine(h.Fs.Root, "directory-state"));
        var dirController = new ChargeController(new HardwareProbe(h.Fs.Root), h.Io, dirStore, TimeSpan.FromSeconds(2));
        var stdout2 = new StringWriter();
        var stderr2 = new StringWriter();
        var exit2 = CliRunner.Run(["charge", "status"], stdout2, stderr2, null, dirController);
        Assert.Equal(CliExitCodes.Error, exit2);
        using var doc2 = JsonDocument.Parse(stdout2.ToString());
        Assert.NotEqual(JsonValueKind.Null, doc2.RootElement.GetProperty("persisted").GetProperty("error").ValueKind);
    }

    [Fact]
    public void ChargeApplyRestoresAutoFromInhibited()
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        h.Fs.Write("class/power_supply/BAT0/charge_behaviour", "[inhibit-charge] auto\n");
        h.Store.Save(ChargeMode.Auto);

        var (exit, stdout, stderr) = h.Run("charge", "apply");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.True(doc.RootElement.GetProperty("result").GetProperty("changed").GetBoolean());
        Assert.Equal("auto", doc.RootElement.GetProperty("result").GetProperty("appliedMode").GetString());
        Assert.Equal("inhibit-charge", doc.RootElement.GetProperty("result").GetProperty("previousMode").GetString());
        Assert.Equal("auto\n", Assert.Single(h.Io.Writes).Contents);
        Assert.Contains("[auto]", File.ReadAllText(h.Fs.ChargeBehaviourPath));
    }

    [Fact]
    public void ChargeStatusUnsupportedOrMissingExitsTwo()
    {
        using var unsupported = new Harness(createAir1S: false);
        unsupported.Fs.Write("class/dmi/id/product_name", "OTHER\n");
        unsupported.Fs.Write("class/dmi/id/sys_vendor", "OTHER\n");
        var (exit, stdout, _) = unsupported.Run("charge", "status");
        Assert.Equal(CliExitCodes.UnsupportedDevice, exit);
        using (var doc = JsonDocument.Parse(stdout))
            Assert.Equal("unsupported-device", doc.RootElement.GetProperty("charge").GetProperty("state").GetString());

        using var missing = new Harness();
        File.Delete(missing.Fs.ChargeBehaviourPath);
        var (missingExit, missingOut, _) = missing.Run("charge", "status");
        Assert.Equal(CliExitCodes.UnsupportedDevice, missingExit);
        using (var doc = JsonDocument.Parse(missingOut))
            Assert.Equal("unavailable", doc.RootElement.GetProperty("charge").GetProperty("state").GetString());
    }

    [Theory]
    [InlineData("charge")]
    [InlineData("charge unknown")]
    [InlineData("charge set")]
    [InlineData("charge set force-discharge")]
    [InlineData("charge set auto extra")]
    [InlineData("charge status extra")]
    [InlineData("charge toggle extra")]
    [InlineData("charge set inhibit-charge --sysfs /tmp/fake")]
    public void ChargeUsageErrorsExitOneWithJson(string commandLine)
    {
        using var h = new Harness();
        h.Fs.Write("class/power_supply/BAT0/capacity", "80\n");
        var args = commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var (exit, stdout, stderr) = h.Run(args);

        Assert.Equal(CliExitCodes.Usage, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("error").ValueKind);
        Assert.Empty(h.Io.Writes);
    }
}
