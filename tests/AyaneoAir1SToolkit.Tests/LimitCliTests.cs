using System.Text.Json;
using AyaneoAir1SToolkit.Cli;
using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class LimitCliTests
{
    private sealed class Harness : IDisposable
    {
        public ToolkitHarness Toolkit { get; } = new();

        public (int Exit, string Stdout, string Stderr) Run(params string[] args)
        {
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exit = CliRunner.Run(
                args,
                stdout,
                stderr,
                new HardwareProbe(Toolkit.Fs.Root),
                Toolkit.Charge,
                Toolkit.Led,
                Toolkit.Limit,
                Toolkit.Daemon);
            return (exit, stdout.ToString(), stderr.ToString());
        }

        public void Dispose() => Toolkit.Dispose();
    }

    [Fact]
    public void LimitStatusAndEnableSetDisableClearThroughCli()
    {
        using var h = new Harness();

        var (statusExit, statusOut, _) = h.Run("limit", "status");
        Assert.Equal(CliExitCodes.Success, statusExit);
        using (var doc = JsonDocument.Parse(statusOut))
        {
            var root = doc.RootElement;
            Assert.Equal("limit status", root.GetProperty("command").GetString());
            Assert.False(root.GetProperty("limit").GetProperty("enabled").GetBoolean());
            Assert.Equal(80, root.GetProperty("limit").GetProperty("upperPercent").GetInt32());
            Assert.Equal(70, root.GetProperty("limit").GetProperty("lowerPercent").GetInt32());
            Assert.Equal(10, root.GetProperty("limit").GetProperty("gapPercent").GetInt32());
            Assert.False(root.GetProperty("persisted").GetProperty("present").GetBoolean());
        }
        Assert.Empty(h.Toolkit.Io.Charge.Writes);

        var (enableExit, enableOut, _) = h.Run("limit", "enable", "--upper", "85", "--lower", "75");
        Assert.Equal(CliExitCodes.Success, enableExit);
        using (var doc = JsonDocument.Parse(enableOut))
        {
            Assert.True(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("result").GetProperty("changed").GetBoolean());
            Assert.Equal(85, doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("upperPercent").GetInt32());
            Assert.Equal(75, doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("lowerPercent").GetInt32());
            Assert.True(doc.RootElement.GetProperty("limit").GetProperty("enabled").GetBoolean());
        }

        var (setExit, setOut, _) = h.Run("limit", "set", "--upper", "82", "--lower", "70");
        Assert.Equal(CliExitCodes.Success, setExit);
        using (var doc = JsonDocument.Parse(setOut))
            Assert.Equal(82, doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("upperPercent").GetInt32());

        Assert.Equal(new ChargingLimitState(true, 82, 70), h.Toolkit.LimitStore.Load());
        var (afterSetStatusExit, afterSetStatus, _) = h.Run("limit", "status");
        Assert.Equal(CliExitCodes.Success, afterSetStatusExit);
        using (var doc = JsonDocument.Parse(afterSetStatus))
        {
            Assert.Equal(82, doc.RootElement.GetProperty("limit").GetProperty("upperPercent").GetInt32());
            Assert.Equal(70, doc.RootElement.GetProperty("limit").GetProperty("lowerPercent").GetInt32());
            Assert.True(doc.RootElement.GetProperty("limit").GetProperty("enabled").GetBoolean());
        }

        var (disableExit, disableOut, _) = h.Run("limit", "disable");
        Assert.Equal(CliExitCodes.Success, disableExit);
        using (var doc = JsonDocument.Parse(disableOut))
            Assert.False(doc.RootElement.GetProperty("result").GetProperty("applied").GetProperty("enabled").GetBoolean());
        Assert.True(File.Exists(h.Toolkit.LimitStore.StatePath));

        var (clearExit, clearOut, _) = h.Run("limit", "clear");
        Assert.Equal(CliExitCodes.Success, clearExit);
        using (var doc = JsonDocument.Parse(clearOut))
            Assert.Equal("limit clear", doc.RootElement.GetProperty("command").GetString());
        Assert.False(File.Exists(h.Toolkit.LimitStore.StatePath));
        Assert.Empty(h.Toolkit.Io.Charge.Writes);
    }

    [Fact]
    public void LimitInvalidThresholdsExitTwoAndUsageErrorsExitOne()
    {
        using var h = new Harness();

        var (gapExit, gapOut, _) = h.Run("limit", "enable", "--upper", "80", "--lower", "77");
        Assert.Equal(CliExitCodes.UnsupportedDevice, gapExit);
        using (var doc = JsonDocument.Parse(gapOut))
            Assert.Equal("invalid-thresholds", doc.RootElement.GetProperty("errorCode").GetString());
        Assert.False(File.Exists(h.Toolkit.LimitStore.StatePath));

        var (boundsExit, boundsOut, _) = h.Run("limit", "set", "--upper", "101", "--lower", "70");
        Assert.Equal(CliExitCodes.UnsupportedDevice, boundsExit);
        using (var doc = JsonDocument.Parse(boundsOut))
            Assert.Equal("invalid-thresholds", doc.RootElement.GetProperty("errorCode").GetString());

        foreach (var line in new[]
                 {
                     "limit",
                     "limit nope",
                     "limit status extra",
                     "limit set --upper 80",
                     "limit enable --upper nope",
                     "limit enable --bogus 1",
                     "limit disable extra",
                     "limit clear extra",
                 })
        {
            var (exit, outText, stderr) = h.Run(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(CliExitCodes.Usage, exit);
            Assert.NotEqual("", stderr);
            using var doc = JsonDocument.Parse(outText);
            Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("error").ValueKind);
        }
    }

    [Fact]
    public void LimitStatusPersistenceErrorExitsThree()
    {
        using var h = new Harness();
        Directory.CreateDirectory(Path.GetDirectoryName(h.Toolkit.LimitStore.StatePath)!);
        File.WriteAllText(h.Toolkit.LimitStore.StatePath, "{bad");

        var (exit, stdout, stderr) = h.Run("limit", "status");

        Assert.Equal(CliExitCodes.Error, exit);
        Assert.NotEqual("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("persisted").GetProperty("error").ValueKind);
    }

    [Fact]
    public void ChargeManualControlsRefusedWhileLimitEnabledAndStatusExposesManaged()
    {
        using var h = new Harness();
        h.Toolkit.SetAc(true);
        h.Toolkit.SetCapacity(80);
        Assert.True(h.Toolkit.Limit.Enable().Success);

        var (setExit, setOut, stderr) = h.Run("charge", "set", "inhibit-charge");
        Assert.Equal(CliExitCodes.UnsupportedDevice, setExit);
        Assert.NotEqual("", stderr);
        using (var doc = JsonDocument.Parse(setOut))
        {
            Assert.Equal("managed-by-charging-limit", doc.RootElement.GetProperty("errorCode").GetString());
            Assert.True(doc.RootElement.GetProperty("limitManaged").GetBoolean());
        }
        var (toggleExit, toggleOut, _) = h.Run("charge", "toggle");
        Assert.Equal(CliExitCodes.UnsupportedDevice, toggleExit);
        using (var doc = JsonDocument.Parse(toggleOut))
            Assert.Equal("managed-by-charging-limit", doc.RootElement.GetProperty("errorCode").GetString());
        Assert.Empty(h.Toolkit.Io.Charge.Writes);

        var (chargeStatusExit, chargeStatusOut, _) = h.Run("charge", "status");
        Assert.Equal(CliExitCodes.Success, chargeStatusExit);
        using (var doc = JsonDocument.Parse(chargeStatusOut))
            Assert.True(doc.RootElement.GetProperty("limitManaged").GetBoolean());

        var (statusExit, statusOut, _) = h.Run("status");
        Assert.Equal(CliExitCodes.Success, statusExit);
        using (var doc = JsonDocument.Parse(statusOut))
        {
            Assert.True(doc.RootElement.GetProperty("limit").GetProperty("managed").GetBoolean());
            Assert.True(doc.RootElement.GetProperty("limit").GetProperty("enabled").GetBoolean());
            Assert.Equal(80, doc.RootElement.GetProperty("limit").GetProperty("upperPercent").GetInt32());
        }

        Assert.True(h.Toolkit.Limit.Disable().Success);
        var (afterExit, afterOut, _) = h.Run("charge", "set", "inhibit-charge");
        Assert.Equal(CliExitCodes.Success, afterExit);
        using (var doc = JsonDocument.Parse(afterOut))
            Assert.True(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean());
        Assert.Contains("[inhibit-charge]", h.Toolkit.ChargeText);
    }

    [Fact]
    public void ChargeClearRemovesPersistedManualState()
    {
        using var h = new Harness();
        h.Toolkit.ChargeStore.Save(ChargeMode.InhibitCharge);

        var (exit, stdout, _) = h.Run("charge", "clear");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Null(h.Toolkit.ChargeStore.Load());
        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal("charge clear", doc.RootElement.GetProperty("command").GetString());
        Assert.Empty(h.Toolkit.Io.Charge.Writes);
    }

    [Fact]
    public void ChargeAndStatusExposeMalformedLimitStateAsExitThree()
    {
        using var h = new Harness();
        h.Toolkit.SetAc(true);
        h.Toolkit.SetCapacity(80);
        Directory.CreateDirectory(Path.GetDirectoryName(h.Toolkit.LimitStore.StatePath)!);
        File.WriteAllText(h.Toolkit.LimitStore.StatePath, "{bad");

        var (chargeExit, chargeOut, chargeErr) = h.Run("charge", "status");
        Assert.Equal(CliExitCodes.Error, chargeExit);
        Assert.NotEqual("", chargeErr);
        using (var doc = JsonDocument.Parse(chargeOut))
        {
            Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("limitError").ValueKind);
            Assert.True(doc.RootElement.GetProperty("limitManaged").GetBoolean() == false);
        }

        var (statusExit, statusOut, statusErr) = h.Run("status");
        Assert.Equal(CliExitCodes.Error, statusExit);
        Assert.NotEqual("", statusErr);
        using (var doc = JsonDocument.Parse(statusOut))
            Assert.NotEqual(JsonValueKind.Null, doc.RootElement.GetProperty("limit").GetProperty("error").ValueKind);

        var (limitExit, _, _) = h.Run("limit", "clear");
        Assert.Equal(CliExitCodes.Success, limitExit);
        var (afterExit, _, _) = h.Run("charge", "status");
        Assert.Equal(CliExitCodes.Success, afterExit);
    }

    [Fact]
    public void LedApplyReportsSuspendWarningButExitZeroWhenColorApplied()
    {
        using var h = new Harness();
        h.Toolkit.LedStore.Save(new LedDesiredState(50, new LedColor(3, 4, 5), "keep"));
        h.Toolkit.Io.Led.FailWritesByPathSuffix["/suspend_mode"] = new UnauthorizedAccessException("denied");

        var (exit, stdout, stderr) = h.Run("led", "apply");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        using var doc = JsonDocument.Parse(stdout);
        Assert.True(doc.RootElement.GetProperty("result").GetProperty("success").GetBoolean());
        Assert.Equal("permission-denied", doc.RootElement.GetProperty("warningCode").GetString());
        Assert.Equal("3 4 5\n", h.Toolkit.IntensityText);
        Assert.Equal("50\n", h.Toolkit.BrightnessText);
    }

    [Fact]
    public void ChargeUnknownSubcommandMentionsClearAndDaemonZeroIntervalRequiresMaxTicks()
    {
        using var h = new Harness();

        var (unknownExit, _, unknownErr) = h.Run("charge", "nope");
        Assert.Equal(CliExitCodes.Usage, unknownExit);
        Assert.Contains("clear", unknownErr);

        var (daemonExit, daemonOut, daemonErr) = h.Run("daemon", "--interval", "0");
        Assert.Equal(CliExitCodes.Usage, daemonExit);
        Assert.NotEqual("", daemonErr);
        using var doc = JsonDocument.Parse(daemonOut);
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());

        var (okExit, _, okErr) = h.Run("daemon", "--interval", "0", "--max-ticks", "0");
        Assert.Equal(CliExitCodes.Success, okExit);
        Assert.Equal("", okErr);
    }

    [Fact]
    public void DaemonCliLogsJsonLinesAndHandlesUsageErrors()
    {
        using var h = new Harness();
        h.Toolkit.SetAc(true);
        h.Toolkit.SetCapacity(80);

        var (exit, stdout, stderr) = h.Run("daemon", "--interval", "0", "--max-ticks", "1");

        Assert.Equal(CliExitCodes.Success, exit);
        Assert.Equal("", stderr);
        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length >= 3);
        Assert.Contains("\"type\":\"startup\"", stdout);
        Assert.Contains("\"type\":\"tick\"", stdout);
        Assert.Contains("\"type\":\"shutdown\"", stdout);

        foreach (var line in new[]
                 {
                     "daemon --interval",
                     "daemon --interval -1",
                     "daemon --max-ticks -1",
                     "daemon --max-ticks nope",
                     "daemon --bogus",
                 })
        {
            var (usageExit, usageOut, usageErr) = h.Run(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(CliExitCodes.Usage, usageExit);
            Assert.NotEqual("", usageErr);
            using var doc = JsonDocument.Parse(usageOut);
            Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        }
    }
}
