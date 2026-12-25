namespace AyaneoAir1SToolkit.Core;

public static class HardwarePaths
{
    public const string ChargeBehaviour = "/sys/class/power_supply/BAT0/charge_behaviour";
    public const string Led = "/sys/class/leds/ayaneo:rgb:joystick_rings";
    public const string SuspendMode = Led + "/suspend_mode";
}

public sealed record DeviceIdentity(string ProductName, string SysVendor, string ProductFamily, string BoardName);

public static class DeviceAllowlist
{
    public static bool IsSupported(DeviceIdentity identity) =>
        identity.SysVendor == "AYANEO" &&
        (identity.ProductName == "AIR 1S" || identity.ProductName == "AIR 1S Limited");
}

public sealed record ChargeBehaviourInfo(IReadOnlyList<string> Advertised, string Current)
{
    public bool SupportsInhibitCharge =>
        Advertised.Contains("auto") &&
        Advertised.Contains("inhibit-charge") &&
        Current is "auto" or "inhibit-charge";
}

public sealed record ChargeCapabilities(
    string Path,
    IReadOnlyList<string> Advertised,
    string Current,
    bool SupportsInhibitCharge);

public sealed record SuspendModeInfo(IReadOnlyList<string> Advertised, string Current);

public sealed record SuspendModeCapabilities(
    string Path,
    IReadOnlyList<string> Advertised,
    string Current);

public sealed record LedCapabilities(
    string Path,
    int Brightness,
    int MaxBrightness,
    IReadOnlyList<string> MultiIndex,
    IReadOnlyList<int> MultiIntensity,
    IReadOnlyList<int> MultiMaxIntensity,
    SuspendModeCapabilities? SuspendMode);

public sealed record BatteryStatus(
    int? Capacity,
    string? Status,
    bool? AcOnline,
    long? EnergyNow,
    long? EnergyFull,
    long? PowerNow,
    string? ChargeBehaviour);

public sealed record HardwareSnapshot(
    DeviceIdentity Device,
    bool IsSupportedDevice,
    string? UnsupportedReason,
    ChargeCapabilities? Charge,
    LedCapabilities? Led,
    BatteryStatus Battery);

public static class LedScale
{
    public const int MaxBrightness = 255;
    public const int Air1SMaxChannel = 192;

    public static int EffectiveChannel(
        int brightness,
        int intensity,
        int maxBrightness = MaxBrightness,
        int maxOutput = Air1SMaxChannel)
    {
        if (maxBrightness <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBrightness), "maxBrightness must be positive");
        if (maxOutput <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxOutput), "maxOutput must be positive");

        var b = Math.Clamp(brightness, 0, maxBrightness);
        var i = Math.Clamp(intensity, 0, MaxBrightness);
        var value = b * i / maxBrightness;
        var scaled = value * maxOutput / MaxBrightness;
        return scaled == 0 && value > 0 ? 1 : scaled;
    }
}
