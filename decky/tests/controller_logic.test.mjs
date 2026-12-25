import test from "node:test";
import assert from "node:assert/strict";
import * as controllerLogic from "../src/controllerLogic.js";
import {
  FOCUS_ORDER,
  VISUAL_ONLY_CONTROLS,
  adjustSliderValue,
  nextFocusTarget,
  nextToggleValue,
} from "../src/controllerLogic.js";
import { hexToHsv, hsvToHex, normalizeHex } from "../src/colorLogic.js";

test("focus order includes all form controls in logical order and skips visual-only wheel", () => {
  assert.deepEqual([...FOCUS_ORDER], [
    "chargeLimit", "limitMin", "limitMax", "applyLimit", "bypassCharging",
    "ledOn", "brightness", "hexColor", "sleepOff", "applyLed", "refresh",
  ]);
  assert.ok(!FOCUS_ORDER.includes("colorWheel"));
  assert.ok(!FOCUS_ORDER.includes("colorPreview"));
  assert.equal(nextFocusTarget("chargeLimit", "next"), "limitMin");
  assert.equal(nextFocusTarget("limitMin", "next"), "limitMax");
  assert.equal(nextFocusTarget("limitMax", "next"), "applyLimit");
  assert.equal(nextFocusTarget("brightness", "next"), "hexColor");
  assert.equal(nextFocusTarget("hexColor", "next"), "sleepOff");
  assert.equal(nextFocusTarget("refresh", "previous"), "applyLed");
  assert.equal(nextFocusTarget("chargeLimit", "previous"), null);
  assert.equal(nextFocusTarget("refresh", "next"), null);
  // Disabled Bypass Charging is skipped when limit is ON.
  const enabled = FOCUS_ORDER.filter((id) => id !== "bypassCharging");
  assert.equal(nextFocusTarget("applyLimit", "next", enabled), "ledOn");
  assert.equal(nextFocusTarget("ledOn", "previous", enabled), "applyLimit");
});

test("color wheel is visual-only (skipped, non-focusable) and obsolete controller wheel handlers are gone", () => {
  assert.ok(VISUAL_ONLY_CONTROLS.includes("colorWheel"));
  assert.ok(!FOCUS_ORDER.includes("colorWheel"));
  assert.equal(nextFocusTarget("brightness", "previous"), "ledOn");
  assert.equal(nextFocusTarget("brightness", "next"), "hexColor");
  assert.equal("gamepadWheelInput" in controllerLogic, false);
  assert.equal("keyboardWheelInput" in controllerLogic, false);
  assert.equal("adjustWheelHsv" in controllerLogic, false);
  assert.equal("nextWheelRegion" in controllerLogic, false);
  assert.equal("WHEEL_REGIONS" in controllerLogic, false);
});

test("toggle activation flips state and slider activation clamps/steps (pure policy helpers)", () => {
  assert.equal(nextToggleValue(false), true);
  assert.equal(nextToggleValue(true), false);
  assert.equal(adjustSliderValue(0, "right", 0, 255, 1), 1);
  assert.equal(adjustSliderValue(255, "right", 0, 255, 1), 255);
  assert.equal(adjustSliderValue(0, "left", 0, 255, 1), 0);
  assert.equal(adjustSliderValue(128, "left", 0, 255, 16), 112);
});

test("hex-first color control keeps hex/preview validation and sync semantics", () => {
  // HEX TextField is before sleep/apply/refresh and wheel is skipped in focus order.
  assert.ok(FOCUS_ORDER.indexOf("hexColor") < FOCUS_ORDER.indexOf("sleepOff"));
  assert.ok(!FOCUS_ORDER.includes("colorWheel"));

  const valid = normalizeHex("#9a424a");
  assert.equal(valid, "#9a424a");
  const hsv = hexToHsv(valid);
  assert.equal(hsvToHex(hsv.h, hsv.s, hsv.v), "#9a424a");
  assert.equal(normalizeHex("#ab"), null);
  assert.equal(normalizeHex("##9a424a"), null);
});
