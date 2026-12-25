import test from "node:test";
import assert from "node:assert/strict";
import {
  BATTERY_CAPACITY_TOOLTIP,
  BATTERY_POWER_TOOLTIP,
  CHARGE_RATE_TOOLTIP,
  EMPTY_TEXT,
  POLL_INTERVAL_MS,
  batteryMetrics,
  emptyBatteryMetrics,
  polledMetricsUpdate,
  shouldPollMetrics,
} from "../src/batteryLogic.js";

test("charging metrics format percentage, BMS power and positive status-derived charge rate", () => {
  const metrics = batteryMetrics({ capacity: 97, status: "Charging", powerNow: 11300000, energyFull: 37110000 });
  assert.equal(metrics.capacityPercent, 97);
  assert.equal(metrics.batteryPercentText, "97%");
  assert.equal(metrics.powerWatts, 11.3);
  assert.equal(metrics.powerText, "11.3 W");
  assert.ok(metrics.chargeRatePercentPerHour > 0);
  assert.equal(metrics.chargeRateText, "+30.5%/h");
  assert.equal(metrics.kernelStatus, "Charging");
  assert.equal(metrics.batteryTooltip, BATTERY_CAPACITY_TOOLTIP);
  assert.equal(metrics.powerTooltip, BATTERY_POWER_TOOLTIP);
  assert.equal(metrics.chargeRateTooltip, CHARGE_RATE_TOOLTIP);
  assert.match(metrics.powerTooltip, /BMS battery power \(power_now\), not wall input/);
  assert.match(metrics.chargeRateTooltip, /not wall input\/true bypass/);
  assert.match(metrics.chargeRateTooltip, /kernel status/);
  assert.match(metrics.chargeRateTooltip, /adapter underpowered/);
});

test("discharging rate is negative and Full/Not charging rates are zero", () => {
  const discharging = batteryMetrics({ capacity: 76, status: "Discharging", powerNow: 5500000, energyFull: 37110000 });
  assert.equal(discharging.batteryPercentText, "76%");
  assert.equal(discharging.powerText, "5.5 W");
  assert.ok(discharging.chargeRatePercentPerHour < 0);
  assert.equal(discharging.chargeRateText, "-14.8%/h");

  for (const status of ["Full", "Not charging", "not charging", "not-charging"]) {
    const zero = batteryMetrics({ capacity: 100, status, powerNow: 11300000, energyFull: 37110000 });
    assert.equal(zero.chargeRatePercentPerHour, 0);
    assert.equal(zero.chargeRateText, "0.0%/h");
  }
});

test("missing data and zero power use placeholders and avoid negative zero", () => {
  const empty = batteryMetrics({});
  assert.equal(empty.batteryPercentText, EMPTY_TEXT);
  assert.equal(empty.powerText, EMPTY_TEXT);
  assert.equal(empty.chargeRateText, EMPTY_TEXT);
  assert.deepEqual(emptyBatteryMetrics(), batteryMetrics(null));

  const zeroCharging = batteryMetrics({ capacity: 50, status: "Charging", powerNow: 0, energyFull: 37110000 });
  assert.equal(zeroCharging.powerText, "0.0 W");
  assert.equal(zeroCharging.chargeRatePercentPerHour, 0);
  assert.equal(zeroCharging.chargeRateText, "0.0%/h");

  const zeroDischarging = batteryMetrics({ capacity: 50, status: "Discharging", powerNow: 0, energyFull: 37110000 });
  assert.equal(zeroDischarging.chargeRateText, "0.0%/h");

  assert.equal(batteryMetrics({ capacity: 50, status: "Charging", powerNow: 11300000, energyFull: 0 }).chargeRateText, EMPTY_TEXT);
  assert.equal(batteryMetrics({ capacity: 50, status: "Charging", powerNow: null, energyFull: 37110000 }).powerText, EMPTY_TEXT);
  assert.equal(batteryMetrics({ capacity: 50, status: null, powerNow: 11300000, energyFull: 37110000 }).chargeRateText, EMPTY_TEXT);
  assert.equal(batteryMetrics({ capacity: 50, status: "Unknown", powerNow: 11300000, energyFull: 37110000 }).chargeRateText, EMPTY_TEXT);
});

test("polling guard skips busy/in-flight/cancelled and merge preserves unsaved form fields", () => {
  assert.equal(shouldPollMetrics({ busy: false, inFlight: false, cancelled: false }), true);
  assert.equal(shouldPollMetrics({ busy: true, inFlight: false, cancelled: false }), false);
  assert.equal(shouldPollMetrics({ busy: false, inFlight: true, cancelled: false }), false);
  assert.equal(shouldPollMetrics({ busy: false, inFlight: false, cancelled: true }), false);
  assert.ok(POLL_INTERVAL_MS >= 5000 && POLL_INTERVAL_MS <= 10000);

  const form = {
    ledOn: true, brightness: 190, colorHex: "#112233", hexInput: "#112233", sleepOff: true,
    limitEnabled: false, limitMin: "70", limitMax: "80",
  };
  const snapshot = { ...form };
  const update = polledMetricsUpdate(form, {
    battery: { capacity: 82, status: "Discharging", powerNow: 5500000, energyFull: 37110000 },
  });
  assert.deepEqual(form, snapshot);
  assert.deepEqual(update.form, snapshot);
  assert.equal(update.metrics.batteryPercentText, "82%");
  assert.equal(update.metrics.powerText, "5.5 W");
  assert.equal(update.metrics.chargeRateText, "-14.8%/h");
  assert.equal(update.form.ledOn, true);
  assert.equal(update.form.brightness, 190);
  assert.equal(update.form.colorHex, "#112233");
  assert.equal(update.form.hexInput, "#112233");
  assert.equal(update.form.sleepOff, true);
  assert.equal(update.form.limitEnabled, false);
  assert.equal(update.form.limitMin, "70");
  assert.equal(update.form.limitMax, "80");
});
