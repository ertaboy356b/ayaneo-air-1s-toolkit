import test from "node:test";
import assert from "node:assert/strict";
import {
  LIMIT_INACTIVE_WARNING,
  limitConfirmationMessage,
  limitInactiveWarning,
  normalizeDaemonStatus,
  polledStatusUpdate,
  statusFormUpdate,
} from "../src/limitWarningLogic.js";

test("normalizes daemon running/not-running/unknown and malformed status", () => {
  assert.deepEqual(normalizeDaemonStatus({ running: true, status: "running", error: null }), { running: true, status: "running", error: null });
  assert.deepEqual(normalizeDaemonStatus({ running: false, status: "not-running" }), { running: false, status: "not-running", error: null });
  assert.deepEqual(normalizeDaemonStatus({ running: null, status: "unknown", error: "lock dir unavailable" }), { running: null, status: "unknown", error: "lock dir unavailable" });
  assert.deepEqual(normalizeDaemonStatus({ running: true }), { running: true, status: "running", error: null });
  assert.deepEqual(normalizeDaemonStatus({ running: false }), { running: false, status: "not-running", error: null });
  assert.deepEqual(normalizeDaemonStatus({ status: "bogus" }), { running: null, status: "unknown", error: null });
  assert.deepEqual(normalizeDaemonStatus(null), { running: null, status: "unknown", error: null });
});

test("limit warning shows only when limit is enabled and daemon is not running/unknown", () => {
  assert.equal(LIMIT_INACTIVE_WARNING, "Limit inactive: background service not running");
  assert.equal(limitInactiveWarning(false, { running: false, status: "not-running" }), "");
  assert.equal(limitInactiveWarning(false, null), "");
  assert.equal(limitInactiveWarning(true, { running: true, status: "running" }), "");
  assert.equal(limitInactiveWarning(true, { running: false, status: "not-running" }), LIMIT_INACTIVE_WARNING);
  assert.equal(limitInactiveWarning(true, { running: null, status: "unknown" }), LIMIT_INACTIVE_WARNING);
  assert.equal(limitInactiveWarning(true, null), LIMIT_INACTIVE_WARNING);
  assert.equal(limitInactiveWarning(true, { status: "malformed" }), LIMIT_INACTIVE_WARNING);
});

test("polling update refreshes metrics/daemon warning while preserving unsaved form fields", () => {
  const form = {
    ledOn: true, brightness: 190, colorHex: "#112233", hexInput: "#112233", sleepOff: true,
    limitEnabled: true, limitMin: "70", limitMax: "80",
  };
  const snapshot = { ...form };
  const running = polledStatusUpdate(form, {
    battery: { capacity: 81, status: "Discharging", powerNow: 5500000, energyFull: 37110000 },
    daemon: { running: true, status: "running", error: null },
  });
  assert.deepEqual(form, snapshot);
  assert.deepEqual(running.form, snapshot);
  assert.equal(running.metrics.batteryPercentText, "81%");
  assert.equal(running.metrics.chargeRateText, "-14.8%/h");
  assert.equal(running.daemon.running, true);
  assert.equal(running.warning, "");
  assert.equal(running.form.ledOn, true);
  assert.equal(running.form.brightness, 190);
  assert.equal(running.form.colorHex, "#112233");
  assert.equal(running.form.hexInput, "#112233");
  assert.equal(running.form.sleepOff, true);
  assert.equal(running.form.limitEnabled, true);
  assert.equal(running.form.limitMin, "70");
  assert.equal(running.form.limitMax, "80");

  const stopped = polledStatusUpdate(form, {
    battery: { capacity: 81, status: "Discharging", powerNow: 5500000, energyFull: 37110000 },
    daemon: { running: false, status: "not-running", error: null },
  });
  assert.deepEqual(stopped.form, snapshot);
  assert.equal(stopped.daemon.running, false);
  assert.equal(stopped.warning, LIMIT_INACTIVE_WARNING);

  const unknown = polledStatusUpdate({ ...form, limitEnabled: false }, {
    battery: { capacity: 81, status: "Charging", powerNow: 0, energyFull: 37110000 },
    daemon: null,
  });
  assert.equal(unknown.daemon.status, "unknown");
  assert.equal(unknown.warning, "");

  // Polling refreshes live limit/charge state for Bypass after daemon tick while
  // preserving unsaved custom min/max and LED form fields.
  const customForm = { ...form, limitMin: "75", limitMax: "85" };
  const liveTick = polledStatusUpdate(customForm, {
    battery: { capacity: 85, status: "Charging", powerNow: 1000000, energyFull: 37110000 },
    charge: { current: "inhibit-charge" },
    limit: { enabled: true },
    daemon: { running: true, status: "running", error: null },
  });
  assert.equal(liveTick.chargeInhibit, true);
  assert.equal(liveTick.limitEnabled, true);
  assert.equal(liveTick.warning, "");
  assert.deepEqual(liveTick.form, customForm);
  assert.equal(liveTick.form.limitMin, "75");
  assert.equal(liveTick.form.limitMax, "85");

  const liveDisabled = polledStatusUpdate(customForm, {
    battery: { capacity: 69, status: "Discharging", powerNow: 5000000, energyFull: 37110000 },
    charge: { current: "auto" },
    limit: { enabled: false },
    daemon: { running: true, status: "running", error: null },
  });
  assert.equal(liveDisabled.chargeInhibit, false);
  assert.equal(liveDisabled.limitEnabled, false);
  assert.equal(liveDisabled.warning, "");
  assert.equal(liveDisabled.form.limitMin, "75");
  assert.equal(liveDisabled.form.limitMax, "85");
});

test("limit confirmation includes saved custom thresholds and status form sync respects flags", () => {
  assert.equal(limitConfirmationMessage(true, 85, 75), "Charge Limit on: upper 85% / lower 75%");
  assert.equal(limitConfirmationMessage(false, 75, 60), "Charge Limit off: upper 75% / lower 60%");

  const form = {
    ledOn: true, brightness: 190, colorHex: "#112233", hexInput: "#112233", sleepOff: false,
    limitEnabled: false, limitMin: "70", limitMax: "80",
  };
  const status = {
    led: { brightness: 64, multiIndex: ["red", "green", "blue"], multiIntensity: [10, 20, 30], suspendMode: { current: "off" } },
    limit: { enabled: true, upperPercent: 85, lowerPercent: 75 },
  };

  const refreshed = statusFormUpdate(form, status);
  assert.deepEqual(refreshed, {
    ledOn: true, brightness: 64, colorHex: "#0a141e", hexInput: "#0a141e", sleepOff: true,
    limitEnabled: true, limitMin: "75", limitMax: "85",
  });

  // LED Apply syncs LED fields but preserves unsaved custom min/max.
  const ledOnly = statusFormUpdate({ ...form, limitMin: "85", limitMax: "75" }, status, { syncLimitFields: false, syncLedFields: true });
  assert.equal(ledOnly.brightness, 64);
  assert.equal(ledOnly.colorHex, "#0a141e");
  assert.equal(ledOnly.limitEnabled, true);
  assert.equal(ledOnly.limitMin, "85");
  assert.equal(ledOnly.limitMax, "75");

  // Successful Limit Apply syncs persisted custom thresholds but preserves unsaved LED fields.
  const limitOnly = statusFormUpdate(form, status, { syncLimitFields: true, syncLedFields: false });
  assert.equal(limitOnly.limitEnabled, true);
  assert.equal(limitOnly.limitMin, "75");
  assert.equal(limitOnly.limitMax, "85");
  assert.equal(limitOnly.ledOn, true);
  assert.equal(limitOnly.brightness, 190);
  assert.equal(limitOnly.colorHex, "#112233");
  assert.equal(limitOnly.hexInput, "#112233");
  assert.equal(limitOnly.sleepOff, false);

  // Limit error / refresh-preserving-forms keeps both LED and custom min/max untouched.
  const preserved = statusFormUpdate({ ...form, limitMin: "85", limitMax: "75" }, status, { syncLimitFields: false, syncLedFields: false });
  assert.equal(preserved.ledOn, true);
  assert.equal(preserved.brightness, 190);
  assert.equal(preserved.colorHex, "#112233");
  assert.equal(preserved.limitMin, "85");
  assert.equal(preserved.limitMax, "75");
});
