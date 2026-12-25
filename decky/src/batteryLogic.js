// Pure read-only battery metrics formatting/shared policy for the QAM header.
// Power is BMS battery power (power_now), not wall input. Charge rate is derived
// from BMS power/energy and the kernel status sign (can mislead if adapter is weak).

export const BATTERY_POWER_TOOLTIP = "BMS battery power (power_now), not wall input.";
export const CHARGE_RATE_TOOLTIP = "Derived from BMS power_now / energy_full and kernel status; not wall input/true bypass. Sign follows kernel status (can be misleading if adapter underpowered).";
export const BATTERY_CAPACITY_TOOLTIP = "Battery capacity report from the kernel.";
export const POLL_INTERVAL_MS = 7000;
export const EMPTY_TEXT = "—";

const isFiniteNumber = (value) => typeof value === "number" && Number.isFinite(value);

const roundOneDecimal = (value) => {
  const rounded = Math.sign(value) * Math.round((Math.abs(value) + Number.EPSILON) * 10) / 10;
  return rounded === 0 ? 0 : rounded;
};

const formatOneDecimal = (value) => roundOneDecimal(value).toFixed(1);

export const batteryMetrics = (battery) => {
  const capacity = isFiniteNumber(battery?.capacity) ? battery.capacity : null;
  const status = typeof battery?.status === "string" && battery.status.trim() ? battery.status.trim() : null;
  const powerNow = isFiniteNumber(battery?.powerNow) ? battery.powerNow : null;
  const energyFull = isFiniteNumber(battery?.energyFull) ? battery.energyFull : null;

  const powerWatts = powerNow === null ? null : powerNow / 1e6;
  let chargeRate = null;
  const normalizedStatus = status ? status.toLowerCase() : "";
  if (powerNow !== null && energyFull !== null && energyFull > 0 && normalizedStatus) {
    const magnitude = Math.abs((powerNow / energyFull) * 100);
    if (normalizedStatus === "charging") chargeRate = magnitude;
    else if (normalizedStatus === "discharging") chargeRate = -magnitude;
    else if (normalizedStatus === "full" || normalizedStatus === "not charging" || normalizedStatus === "not-charging") chargeRate = 0;
  }

  const batteryPercentText = capacity === null ? EMPTY_TEXT : `${capacity}%`;
  const powerText = powerWatts === null ? EMPTY_TEXT : `${formatOneDecimal(powerWatts)} W`;
  let chargeRateText = EMPTY_TEXT;
  if (chargeRate !== null) {
    const rounded = roundOneDecimal(chargeRate);
    chargeRateText = rounded === 0 ? "0.0%/h" : `${rounded > 0 ? "+" : ""}${rounded.toFixed(1)}%/h`;
  }

  return {
    capacityPercent: capacity,
    powerWatts,
    chargeRatePercentPerHour: chargeRate,
    kernelStatus: status,
    batteryPercentText,
    powerText,
    chargeRateText,
    batteryTooltip: BATTERY_CAPACITY_TOOLTIP,
    powerTooltip: BATTERY_POWER_TOOLTIP,
    chargeRateTooltip: CHARGE_RATE_TOOLTIP,
  };
};

export const emptyBatteryMetrics = () => batteryMetrics(null);

export const shouldPollMetrics = ({ busy = false, inFlight = false, cancelled = false } = {}) =>
  !busy && !inFlight && !cancelled;

// Polling updater: returns fresh metrics but never mutates/resets form fields.
export const polledMetricsUpdate = (form, status) => ({
  metrics: batteryMetrics(status?.battery),
  form: { ...form },
});
