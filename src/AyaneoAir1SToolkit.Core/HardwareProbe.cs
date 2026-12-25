namespace AyaneoAir1SToolkit.Core;

public sealed class HardwareProbe
{
    public const string DefaultSysfsRoot = "/sys";
    internal string SysfsRoot { get; }

    public HardwareProbe() : this(DefaultSysfsRoot)
    {
    }

    internal HardwareProbe(string sysfsRoot)
    {
        if (string.IsNullOrWhiteSpace(sysfsRoot))
            throw new ArgumentException("sysfs root must not be empty", nameof(sysfsRoot));
        SysfsRoot = Path.GetFullPath(sysfsRoot);
    }

    public HardwareSnapshot Detect()
    {
        var identity = ReadIdentity();
        if (!DeviceAllowlist.IsSupported(identity))
        {
            var reason = string.IsNullOrEmpty(identity.SysVendor) && string.IsNullOrEmpty(identity.ProductName)
                ? "DMI identity unavailable"
                : $"unsupported device: vendor='{identity.SysVendor}', product='{identity.ProductName}'";
            return new HardwareSnapshot(identity, false, reason, null, null, new BatteryStatus(null, null, null, null, null, null, null));
        }

        var charge = ReadChargeBehaviour();
        var led = ReadLed();
        var battery = ReadBattery(charge?.Current);
        return new HardwareSnapshot(identity, true, null, charge, led, battery);
    }

    internal string PathFor(string sysfsPath)
    {
        const string prefix = DefaultSysfsRoot + "/";
        var relative = sysfsPath.StartsWith(prefix, StringComparison.Ordinal)
            ? sysfsPath[prefix.Length..]
            : sysfsPath.TrimStart('/');
        return Path.Combine(SysfsRoot, relative);
    }

    private DeviceIdentity ReadIdentity() => new(
        ReadText("/sys/class/dmi/id/product_name") ?? "",
        ReadText("/sys/class/dmi/id/sys_vendor") ?? "",
        ReadText("/sys/class/dmi/id/product_family") ?? "",
        ReadText("/sys/class/dmi/id/board_name") ?? "");

    private ChargeCapabilities? ReadChargeBehaviour()
    {
        var parsed = SysfsParsers.ParseChargeBehaviour(ReadText(HardwarePaths.ChargeBehaviour));
        if (parsed is null)
            return null;
        return new ChargeCapabilities(
            HardwarePaths.ChargeBehaviour,
            parsed.Advertised,
            parsed.Current,
            parsed.SupportsInhibitCharge);
    }

    private LedCapabilities? ReadLed()
    {
        const string led = HardwarePaths.Led;
        var maxBrightness = SysfsParsers.ParseInt(ReadText(led + "/max_brightness"), 1, int.MaxValue);
        var brightnessText = ReadText(led + "/brightness");
        var brightness = SysfsParsers.ParseInt(brightnessText, 0, int.MaxValue);
        var multiIndex = SysfsParsers.ParseWords(ReadText(led + "/multi_index"));
        var multiIntensity = SysfsParsers.ParseIntList(ReadText(led + "/multi_intensity"), 0, 255);
        var multiMax = SysfsParsers.ParseIntList(ReadText(led + "/multi_max_intensity"), 0, 255);

        if (maxBrightness is null || brightness is null || brightness > maxBrightness ||
            multiIndex.Length == 0 || multiIndex.Distinct(StringComparer.Ordinal).Count() != multiIndex.Length ||
            multiIntensity is null || multiMax is null ||
            multiIntensity.Length != multiIndex.Length || multiMax.Length != multiIndex.Length)
        {
            return null;
        }

        for (var i = 0; i < multiIntensity.Length; i++)
        {
            if (multiIntensity[i] > multiMax[i])
                return null;
        }

        SuspendModeCapabilities? suspend = null;
        var suspendText = ReadText(HardwarePaths.SuspendMode);
        if (suspendText is not null)
        {
            var parsedSuspend = SysfsParsers.ParseSuspendMode(suspendText);
            if (parsedSuspend is not null)
                suspend = new SuspendModeCapabilities(HardwarePaths.SuspendMode, parsedSuspend.Advertised, parsedSuspend.Current);
        }

        return new LedCapabilities(
            led,
            brightness.Value,
            maxBrightness.Value,
            multiIndex,
            multiIntensity,
            multiMax,
            suspend);
    }

    private BatteryStatus ReadBattery(string? chargeBehaviour)
    {
        var capacity = SysfsParsers.ParseInt(ReadText("/sys/class/power_supply/BAT0/capacity"), 0, 100);
        var status = ReadText("/sys/class/power_supply/BAT0/status");
        var acOnline = SysfsParsers.ParseBoolFlag(ReadText("/sys/class/power_supply/ACAD/online"));
        var energyNow = SysfsParsers.ParseLong(ReadText("/sys/class/power_supply/BAT0/energy_now"), 0, long.MaxValue);
        var energyFull = SysfsParsers.ParseLong(ReadText("/sys/class/power_supply/BAT0/energy_full"), 0, long.MaxValue);
        var powerNow = SysfsParsers.ParseLong(ReadText("/sys/class/power_supply/BAT0/power_now"), 0, long.MaxValue);
        return new BatteryStatus(capacity, status, acOnline, energyNow, energyFull, powerNow, chargeBehaviour);
    }

    internal string? ReadText(string sysfsPath)
    {
        try
        {
            var path = PathFor(sysfsPath);
            if (!File.Exists(path))
                return null;
            return File.ReadAllText(path).Trim();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
