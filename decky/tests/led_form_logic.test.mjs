import test from "node:test";
import assert from "node:assert/strict";
import {
  INVALID_COLOR_ERROR,
  buildSleepLedRequest,
  sleepFormAfterFailure,
  sleepFormAfterSuccess,
} from "../src/ledFormLogic.js";

test("sleep LED request uses current form values, not persisted status", () => {
  const result = buildSleepLedRequest({ ledOn: true, brightness: 190, hexInput: "#112233", checked: true });
  assert.equal(result.ok, true);
  assert.deepEqual(result.request, { on: true, brightness: 190, color: "#112233", suspendMode: "off" });
  const wake = buildSleepLedRequest({ ledOn: false, brightness: 190, hexInput: "#ffaabbcc", checked: false });
  assert.equal(wake.ok, true);
  assert.equal(wake.normalizedHexInput, "#aabbcc");
  assert.deepEqual(wake.request, { on: false, brightness: 190, color: "#aabbcc", suspendMode: "oem" });
});

test("sleep toggle rejects invalid hex without write and preserves form values", () => {
  const result = buildSleepLedRequest({ ledOn: true, brightness: 190, hexInput: "#12", checked: true });
  assert.equal(result.ok, false);
  assert.equal(result.error, INVALID_COLOR_ERROR);
  assert.equal("request" in result, false);
  const form = { ledOn: true, brightness: 190, colorHex: "#112233", hexInput: "#112233", sleepOff: false };
  assert.deepEqual(sleepFormAfterFailure(form, false), form);
  assert.deepEqual(sleepFormAfterSuccess(form, true), { ...form, sleepOff: true });
});
