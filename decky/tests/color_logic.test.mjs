import test from "node:test";
import assert from "node:assert/strict";
import {
  clampChannel,
  hexToHsv,
  hexToRgb,
  hsvToHex,
  hsvToRgb,
  normalizeHex,
  rgbToHex,
  rgbToHsv,
} from "../src/colorLogic.js";

test("normalizeHex accepts #RRGGBB/RRGGBB and strips alpha from #AARRGGBB", () => {
  assert.equal(normalizeHex("#112233"), "#112233");
  assert.equal(normalizeHex("AABBCC"), "#aabbcc");
  assert.equal(normalizeHex("  #FF112233  "), "#112233");
  assert.equal(normalizeHex("ff112233"), "#112233");
  assert.equal(normalizeHex("  #0a141e "), "#0a141e");
});

test("normalizeHex rejects invalid lengths, characters, and non-strings", () => {
  for (const invalid of [null, undefined, 123, "", "#", "#12", "#12345", "#1234567", "#GGGGGG", "#12345678Z", "red", "#11223344extra"]) {
    assert.equal(normalizeHex(invalid), null);
  }
});

test("rgb/hex conversion clamps channels and round-trips", () => {
  assert.equal(clampChannel(300), 255);
  assert.equal(clampChannel(-5), 0);
  assert.equal(rgbToHex(17, 34, 51), "#112233");
  assert.equal(rgbToHex(300, -5, 128), "#ff0080");
  assert.deepEqual(hexToRgb("#112233"), { r: 17, g: 34, b: 51 });
  assert.equal(hexToRgb("#12"), null);
});

test("HSV conversion matches color wheel logic", () => {
  assert.deepEqual(rgbToHsv(255, 0, 0), { h: 0, s: 1, v: 1 });
  assert.deepEqual(rgbToHsv(0, 255, 0), { h: 120, s: 1, v: 1 });
  assert.deepEqual(rgbToHsv(0, 0, 255), { h: 240, s: 1, v: 1 });
  assert.deepEqual(rgbToHsv(0, 0, 0), { h: 0, s: 0, v: 0 });
  assert.deepEqual(hsvToRgb(0, 0, 0), { r: 0, g: 0, b: 0 });
  assert.deepEqual(hsvToRgb(0, 0, 1), { r: 255, g: 255, b: 255 });
  const teal = rgbToHsv(154, 66, 74);
  assert.deepEqual(hsvToRgb(teal.h, teal.s, teal.v), { r: 154, g: 66, b: 74 });
  assert.equal(hexToHsv("#112233").h, 210);
  assert.equal(hexToHsv("#808080", 210).h, 210);
});

test("color picker and hex textbox sync logic", () => {
  // Valid hex -> HSV/color state -> normalized hex + preview swatch color.
  const entered = normalizeHex("#ff112233");
  assert.equal(entered, "#112233");
  const hsv = hexToHsv(entered);
  assert.equal(hsv.h, 210);
  assert.ok(Math.abs(hsv.s - 2 / 3) < 1e-12);
  assert.equal(hsv.v, 0.2);
  assert.equal(hsvToHex(hsv.h, hsv.s, hsv.v), "#112233");

  // Picker drag (hue 0, saturation .5, value .5) -> hex -> RGB/preview.
  assert.equal(hsvToHex(0, 0.5, 0.5), "#804040");
  assert.deepEqual(hexToRgb(hsvToHex(0, 0.5, 0.5)), { r: 128, g: 64, b: 64 });

  // Invalid hex returns null so the UI can show a concise error and avoid writes.
  assert.equal(normalizeHex("#12"), null);
});
