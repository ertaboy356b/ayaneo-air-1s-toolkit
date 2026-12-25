using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class BatteryMetricsTests
{
    private static BatteryStatus Battery(
        int? capacity, string? status, long? powerNow, long? energyFull) =>
        new(capacity, status, true, null, energyFull, powerNow, "auto");

    [Fact]
    public void ChargingFormatsPercentagePowerAndPositiveChargeRate()
    {
        var metrics = BatteryMetrics.From(Battery(97, "Charging", 11_300_000, 37_110_000));

        Assert.Equal(97, metrics.CapacityPercent);
        Assert.Equal("97%", metrics.BatteryPercentText);
        Assert.NotNull(metrics.PowerWatts);
        Assert.Equal(11.3, metrics.PowerWatts!.Value, 6);
        Assert.Equal("11.3 W", metrics.PowerText);
        Assert.NotNull(metrics.ChargeRatePercentPerHour);
        Assert.True(metrics.ChargeRatePercentPerHour > 0);
        Assert.Equal("+30.5%/h", metrics.ChargeRateText);
        Assert.Equal("Charging", metrics.KernelStatus);
        Assert.Contains("BMS battery power (power_now)", BatteryMetrics.PowerTooltip);
        Assert.Contains("not wall input", BatteryMetrics.PowerTooltip);
        Assert.Contains("not wall input/true bypass", BatteryMetrics.ChargeRateTooltip);
        Assert.Contains("kernel status", BatteryMetrics.ChargeRateTooltip);
        Assert.Contains("adapter underpowered", BatteryMetrics.ChargeRateTooltip);
    }

    [Fact]
    public void DischargingUsesNegativeKernelStatusSign()
    {
        var metrics = BatteryMetrics.From(Battery(76, "Discharging", 5_500_000, 37_110_000));

        Assert.Equal("76%", metrics.BatteryPercentText);
        Assert.Equal("5.5 W", metrics.PowerText);
        Assert.NotNull(metrics.ChargeRatePercentPerHour);
        Assert.True(metrics.ChargeRatePercentPerHour < 0);
        Assert.Equal("-14.8%/h", metrics.ChargeRateText);
    }

    [Theory]
    [InlineData("Full")]
    [InlineData("Not charging")]
    [InlineData("  Not charging  ")]
    [InlineData("not-charging")]
    [InlineData("NOT CHARGING")]
    public void FullAndNotChargingReportZeroRateEvenWithPowerNow(string status)
    {
        var metrics = BatteryMetrics.From(Battery(100, status, 11_300_000, 37_110_000));

        Assert.Equal(0.0, metrics.ChargeRatePercentPerHour);
        Assert.Equal("0.0%/h", metrics.ChargeRateText);
    }

    [Fact]
    public void MissingDataAndZeroPowerAreHandledConsistently()
    {
        var empty = BatteryMetrics.From(new BatteryStatus(null, null, null, null, null, null, null));
        Assert.Null(empty.CapacityPercent);
        Assert.Null(empty.PowerWatts);
        Assert.Null(empty.ChargeRatePercentPerHour);
        Assert.Equal("—", empty.BatteryPercentText);
        Assert.Equal("—", empty.PowerText);
        Assert.Equal("—", empty.ChargeRateText);
        Assert.Equal(BatteryMetrics.Empty.BatteryPercentText, empty.BatteryPercentText);

        var zeroPower = BatteryMetrics.From(Battery(50, "Charging", 0, 37_110_000));
        Assert.Equal("50%", zeroPower.BatteryPercentText);
        Assert.Equal("0.0 W", zeroPower.PowerText);
        Assert.Equal(0.0, zeroPower.ChargeRatePercentPerHour);
        Assert.Equal("0.0%/h", zeroPower.ChargeRateText);

        var zeroDischarging = BatteryMetrics.From(Battery(50, "Discharging", 0, 37_110_000));
        Assert.Equal("0.0%/h", zeroDischarging.ChargeRateText);

        var zeroEnergy = BatteryMetrics.From(Battery(50, "Charging", 11_300_000, 0));
        Assert.Equal("11.3 W", zeroEnergy.PowerText);
        Assert.Null(zeroEnergy.ChargeRatePercentPerHour);
        Assert.Equal("—", zeroEnergy.ChargeRateText);

        var missingPower = BatteryMetrics.From(Battery(50, "Charging", null, 37_110_000));
        Assert.Equal("—", missingPower.PowerText);
        Assert.Equal("—", missingPower.ChargeRateText);

        var missingStatus = BatteryMetrics.From(Battery(50, null, 11_300_000, 37_110_000));
        Assert.Equal("11.3 W", missingStatus.PowerText);
        Assert.Equal("—", missingStatus.ChargeRateText);

        var unknownStatus = BatteryMetrics.From(Battery(50, "Unknown", 11_300_000, 37_110_000));
        Assert.Equal("—", unknownStatus.ChargeRateText);
    }
}
