using System.Globalization;

namespace AyaneoAir1SToolkit.Core;

/// <summary>
/// Read-only battery metrics derived from the kernel power_supply attributes.
/// Power is BMS battery power (power_now), not wall input. Charge rate is derived
/// from BMS power/energy and the kernel status sign (which may be misleading if
/// the adapter is underpowered).
/// </summary>
public sealed record BatteryMetrics(
    int? CapacityPercent,
    double? PowerWatts,
    double? ChargeRatePercentPerHour,
    string? KernelStatus)
{
    public const string UnavailableText = "—";
    public const string PowerTooltip = "BMS battery power (power_now), not wall input.";
    public const string ChargeRateTooltip =
        "Derived from BMS power_now / energy_full and kernel status; not wall input/true bypass. Sign follows kernel status (can be misleading if adapter underpowered).";
    public const string BatteryTooltip = "Battery capacity report from the kernel.";

    public static BatteryMetrics Empty { get; } = new(null, null, null, null);

    public static BatteryMetrics From(BatteryStatus battery)
    {
        ArgumentNullException.ThrowIfNull(battery);
        var status = string.IsNullOrWhiteSpace(battery.Status) ? null : battery.Status.Trim();
        double? powerWatts = battery.PowerNow is null
            ? null
            : battery.PowerNow.Value / 1_000_000.0;

        double? chargeRate = null;
        if (battery.PowerNow is not null && battery.EnergyFull is > 0 && status is not null)
        {
            var magnitude = Math.Abs(battery.PowerNow.Value / (double)battery.EnergyFull.Value * 100.0);
            chargeRate = status.ToLowerInvariant() switch
            {
                "charging" => magnitude,
                "discharging" => -magnitude,
                "full" or "not charging" or "not-charging" => 0.0,
                _ => null,
            };
        }

        return new BatteryMetrics(battery.Capacity, powerWatts, chargeRate, status);
    }

    public string BatteryPercentText => CapacityPercent is null
        ? UnavailableText
        : $"{CapacityPercent.Value.ToString(CultureInfo.InvariantCulture)}%";

    public string PowerText => PowerWatts is null
        ? UnavailableText
        : $"{FormatOneDecimal(PowerWatts.Value)} W";

    public string ChargeRateText
    {
        get
        {
            if (ChargeRatePercentPerHour is null)
                return UnavailableText;
            var rounded = RoundOneDecimal(ChargeRatePercentPerHour.Value);
            if (rounded == 0)
                return "0.0%/h";
            var text = rounded.ToString("0.0", CultureInfo.InvariantCulture);
            return rounded > 0 ? $"+{text}%/h" : $"{text}%/h";
        }
    }

    private static string FormatOneDecimal(double value) =>
        RoundOneDecimal(value).ToString("0.0", CultureInfo.InvariantCulture);

    private static double RoundOneDecimal(double value)
    {
        var rounded = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        return rounded == 0 ? 0 : rounded;
    }
}
