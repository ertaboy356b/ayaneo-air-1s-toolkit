using System.Text.Json;
using AyaneoAir1SToolkit.Cli;
using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class LedCliTests
{
    private sealed class Harness : IDisposable
    {
        public TempSysfs Fs { get; } = new();
        public SimulatedLedIo Io { get; }
        public LedStateStore Store { get; }
        public LedController Controller { get; }

        public Harness(bool createAir1S = true)
        {
            if (createAir1S)
                Fs.CreateAir1S();
            Io = new SimulatedLedIo(Fs);
            Store = new LedStateStore(Path.Combine(Fs.Root, "config/ayaneo-toolkit/led-state.json"));
            Directory.CreateDirectory(Path.Combine(Fs.Root, "config/ayaneo-toolkit"));
            Controller = new LedController(new HardwareProbe(Fs.Root), Io, Store, TimeSpan.FromSeconds(2));
        }

        public (int Exit, string Stdout, string Stderr) Run(params string[] args)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exit = CliRunner.Run(args, stdout, stderr, null, null, Controller);
            return (exit, stdout.ToString(), stderr.ToString());
        }

        public string LedDir => Path.Combine(Fs.Root, "class/leds/ayaneo:rgb:joystick_rings");
        public void Dispose() => Fs.Dispose();
    }

    [Fact]
    public void LedStatusOutputsJsonWithoutWriting()
    {
        using var h = new Harness();
        var before = File.ReadAllText(Path.Combine(h.LedDir, "brightness"));

        var (exit, stdout, stderr) = h.Run("led", "status");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("led status", root.GetProperty("command").GetString());
        Assert.Equal("ok", root.GetProperty("led").GetProperty("state").GetString());
        Assert.Equal(0, root.GetProperty("led").GetProperty("brightness").GetInt32());
        Assert.Equal(255, root.GetProperty("led").GetProperty("maxBrightness").GetInt32());
        Assert.True(root.GetProperty("led").GetProperty("suspendModeSupported").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("persisted").GetProperty("desired").ValueKind);
        Assert.Empty(h.Io.Writes);
        Assert.Equal(before, File.ReadAllText(Path.Combine(h.LedDir, "brightness")));
        Assert.False(File.Exists(h.Store.StatePath));
    }

    [Fact]
    public void LedSetColorBrightnessAndOffWorkThroughCli()
    {
        using var h = new Harness();

        var (exit, stdout, stderr) = h.Run("led", "set", "--on", "--brightness", "128", "--color", "FF0080");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal("led set", root.GetProperty("command").GetString());
        Assert.True(root.GetProperty("result").GetProperty("success").GetBoolean());
        Assert.True(root.GetProperty("result").GetProperty("changed").GetBoolean());
        Assert.Equal(128, root.GetProperty("result").GetProperty("applied").GetProperty("brightness").GetInt32());
        Assert.Equal(255, root.GetProperty("result").GetProperty("applied").GetProperty("color").GetProperty("red").GetInt32());
        Assert.Equal(128, root.GetProperty("result").GetProperty("applied").GetProperty("color").GetProperty("blue").GetInt32());
        Assert.Equal(2, h.Io.Writes.Count);
        Assert.Equal("255 0 128\n", h.Io.Writes[0].Contents);
        Assert.Equal("128\n", h.Io.Writes[1].Contents);

        var (offExit, offOut, _) = h.Run("led", "set", "--off");
        Assert.Equal(CliExitCodes.Success, offExit);
        using var offDoc = JsonDocument.Parse(offOut);
        Assert.Equal(0, offDoc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("brightness").GetInt32());
        Assert.Equal("0\n", File.ReadAllText(Path.Combine(h.LedDir, "brightness")));
    }

    [Fact]
    public void LedSetTripletClampsSuspendAndApplyClearWork()
    {
        using var h = new Harness();

        var (exit, stdout, _) = h.Run("led", "set", "--on", "--brightness", "999", "--color", "300 -10 64", "--suspend-mode", "keep");

        Assert.Equal(CliExitCodes.Success, exit);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(255, doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("brightness").GetInt32());
        Assert.Equal(255, doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("color").GetProperty("red").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("color").GetProperty("green").GetInt32());
        Assert.Equal("keep", doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("suspendMode").GetString());
        Assert.Equal("255 0 64\n", File.ReadAllText(Path.Combine(h.LedDir, "multi_intensity")));
        Assert.Contains("[keep]", File.ReadAllText(Path.Combine(h.LedDir, "suspend_mode")));

        h.Io.Writes.Clear();
        var (applyExit, applyOut, _) = h.Run("led", "apply");
        Assert.Equal(CliExitCodes.Success, applyExit);
        using (var applyDoc = JsonDocument.Parse(applyOut))
            Assert.False(applyDoc.RootElement.GetProperty("result").GetProperty("changed").GetBoolean());
        Assert.Empty(h.Io.Writes);

        var (clearExit, clearOut, _) = h.Run("led", "clear");
        Assert.Equal(CliExitCodes.Success, clearExit);
        using (var clearDoc = JsonDocument.Parse(clearOut))
            Assert.Equal("led clear", clearDoc.RootElement.GetProperty("command").GetString());
        Assert.False(File.Exists(h.Store.StatePath));
    }

    [Fact]
    public void LedStatusPersistenceErrorExitsThree()
    {
        using var h = new Harness();
        Directory.CreateDirectory(Path.GetDirectoryName(h.Store.StatePath)!);
        File.WriteAllText(h.Store.StatePath, "{bad");

        var (exit, stdout, stderr) = h.Run("led", "status");

        Assert.Equal(CliExitCodes.Error, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal("ok", doc.RootElement.GetProperty("led").GetProperty("state").GetString());
        Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("persisted").GetProperty("error").ValueKind);
        Assert.Empty(h.Io.Writes);
    }

    [Fact]
    public void LedErrorsMapToExitCodes()
    {
        using var h = new Harness();
        File.Delete(Path.Combine(h.LedDir, "brightness"));
        var (exit2, out2, _) = h.Run("led", "set", "--on");
        Assert.Equal(CliExitCodes.UnsupportedDevice, exit2);
        using (var doc = JsonDocument.Parse(out2))
            Assert.Equal("interface-unavailable", doc.RootElement.GetProperty("errorCode").GetString());

        using var h2 = new Harness();
        h2.Io.ThrowOnEveryWrite = true;
        h2.Io.NextWriteException = new UnauthorizedAccessException("denied");
        var (exit3, out3, _) = h2.Run("led", "set", "--on");
        Assert.Equal(CliExitCodes.Error, exit3);
        using (var doc = JsonDocument.Parse(out3))
            Assert.Equal("permission-denied", doc.RootElement.GetProperty("errorCode").GetString());

        using var h3 = new Harness();
        var (exit2b, out2b, _) = h3.Run("led", "set", "--suspend-mode", "keep");
        h3.Fs.Write("class/leds/ayaneo:rgb:joystick_rings/suspend_mode", "[oem] off\n");
        var (exit2c, out2c, _) = h3.Run("led", "set", "--suspend-mode", "keep");
        Assert.Equal(CliExitCodes.Success, exit2b);
        Assert.Equal(CliExitCodes.UnsupportedDevice, exit2c);
        using (var doc = JsonDocument.Parse(out2c))
            Assert.Equal("mode-not-advertised", doc.RootElement.GetProperty("errorCode").GetString());
    }

    [Theory]
    [InlineData("led")]
    [InlineData("led nope")]
    [InlineData("led status extra")]
    [InlineData("led set")]
    [InlineData("led set --on --off")]
    [InlineData("led set --brightness")]
    [InlineData("led set --brightness nope")]
    [InlineData("led set --color XYZ")]
    [InlineData("led set --color 1 2")]
    [InlineData("led set --suspend-mode bogus")]
    [InlineData("led set --on --sysfs /tmp/fake")]
    [InlineData("led apply extra")]
    [InlineData("led clear extra")]
    public void LedUsageErrorsExitOneWithJson(string commandLine)
    {
        using var h = new Harness();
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
