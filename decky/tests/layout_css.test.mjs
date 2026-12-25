import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { layoutCss } from "../src/layoutCss.js";

const indexSource = readFileSync(new URL("../src/index.tsx", import.meta.url), "utf8");

test("slider layout CSS constrains native QAM min-widths and keeps full-width stacked cards", () => {
  assert.match(layoutCss, /\.aytk-card > \*\s*\{[^}]*width:\s*100%/s);
  assert.match(layoutCss, /\.aytk-card > \*\s*\{[^}]*min-width:\s*0/s);
  // Override the native QAM fixed minimums that pushed SliderField past the card edge.
  assert.match(layoutCss, /\.aytk-card \.kwxrGJQL5-4-\s*\{[^}]*min-width:\s*0/s);
  assert.match(layoutCss, /\.aytk-card \.kwxrGJQL5-4-\._85iACv78fHc- \.d9idqOcUtlU-[\s\S]*?min-width:\s*0 !important/);
  assert.match(layoutCss, /\.aytk-card \.kwxrGJQL5-4-\._85iACv78fHc- \.BS96L19566Q-[\s\S]*?min-width:\s*0 !important/);
  assert.match(layoutCss, /\.aytk-slider-field[\s\S]*?--gamepad-field-control-min-width:\s*0px/);
  assert.match(layoutCss, /\.aytk-slider-field[\s\S]*?--slider-min-width:\s*0px/);
});

test("slider track/handle stay inside card without clipping focus outlines", () => {
  assert.match(layoutCss, /\.aytk-slider-wrap\s*\{[^}]*padding:\s*0 2px/s);
  assert.match(layoutCss, /\.aytk-slider-field\s*\{[^}]*max-width:\s*100%/s);
  assert.match(layoutCss, /\.aytk-card \.SliderControlPanelGroup,[\s\S]*?\.aytk-card \.SliderControl[\s\S]*?max-width:\s*100%/);
  assert.match(layoutCss, /\.aytk-card \.SliderTrack\s*\{[^}]*width:\s*100%/s);
  // Never clip focus indicators via overflow:hidden on cards/wrappers.
  assert.doesNotMatch(layoutCss, /\.aytk-card(?:\s*>\s*\*)?\s*\{[^}]*overflow:\s*hidden/s);
  assert.doesNotMatch(layoutCss, /\.aytk-slider-wrap\s*\{[^}]*overflow:\s*hidden/s);
});

test("layout CSS keeps existing card/focus/color/wheel styles and no external imports", () => {
  assert.match(layoutCss, /\.aytk-card :focus-visible\s*\{[^}]*outline:\s*2px solid #4cc9f0/s);
  assert.match(layoutCss, /\.aytk-color-preview\s*\{[^}]*width:\s*100%/s);
  assert.match(layoutCss, /\.aytk-wheel-wrap\s*\{[^}]*justify-content:\s*center/s);
  assert.doesNotMatch(layoutCss, /@import|https?:\/\//);
});

test("metrics header CSS is a compact 3-column static grid with no overflow", () => {
  assert.match(layoutCss, /\.aytk-metrics-card\s*\{[^}]*padding:\s*4px 10px/s);
  assert.match(layoutCss, /\.aytk-metrics-grid\s*\{[^}]*display:\s*grid/s);
  assert.match(layoutCss, /\.aytk-metrics-grid\s*\{[^}]*grid-template-columns:\s*repeat\(3, minmax\(0, 1fr\)\)/s);
  assert.match(layoutCss, /\.aytk-metrics-grid\s*\{[^}]*width:\s*100%/s);
  assert.match(layoutCss, /\.aytk-metric\s*\{[^}]*min-width:\s*0/s);
  assert.match(layoutCss, /\.aytk-metric-value\s*\{[^}]*font-variant-numeric:\s*tabular-nums/s);
  assert.match(layoutCss, /\.aytk-metric-label\s*\{[^}]*text-overflow:\s*ellipsis/s);
  assert.match(layoutCss, /\.aytk-metric-value\s*\{[^}]*text-overflow:\s*ellipsis/s);
});

test("metrics header is non-focusable static markup at the top above Charge Limit", () => {
  const headerStart = indexSource.indexOf('aytk-card aytk-metrics-card');
  const chargeStart = indexSource.indexOf('label="Charge Limit"');
  assert.ok(headerStart >= 0 && chargeStart > headerStart);
  const headerBlock = indexSource.slice(headerStart, indexSource.indexOf('</PanelSection>', headerStart));
  for (const forbidden of ['Focusable', 'tabIndex', 'ToggleField', 'SliderField', 'TextField', 'ButtonItem', 'onClick']) {
    assert.equal(headerBlock.includes(forbidden), false, `metrics header should not contain ${forbidden}`);
  }
  assert.match(headerBlock, /role="group"/);
  assert.match(headerBlock, /aytk-metrics-grid/);
  assert.match(headerBlock, /metrics\.batteryPercentText/);
  assert.match(headerBlock, /metrics\.powerText/);
  assert.match(headerBlock, /metrics\.chargeRateText/);
  assert.match(indexSource, /shouldPollMetrics/);
  assert.match(indexSource, /polledStatusUpdate/);
  assert.match(indexSource, /window\.clearInterval\(timer\)/);
});

test("limit daemon warning CSS is compact non-focusable static text near Charge Limit", () => {
  assert.match(layoutCss, /\.aytk-limit-warning\s*\{[^}]*font-size:\s*11px/s);
  assert.match(layoutCss, /\.aytk-limit-warning\s*\{[^}]*overflow-wrap:\s*anywhere/s);
  const warningIdx = indexSource.indexOf('aytk-limit-warning');
  const chargeIdx = indexSource.indexOf('label="Charge Limit"');
  const minIdx = indexSource.indexOf('label="Min"');
  assert.ok(warningIdx > chargeIdx && warningIdx < minIdx);
  const lineStart = indexSource.lastIndexOf('\n', warningIdx) + 1;
  const lineEnd = indexSource.indexOf('\n', warningIdx);
  const block = indexSource.slice(lineStart, lineEnd).trim();
  assert.match(block, /\{limitWarning && <div className="aytk-limit-warning" role="status">\{limitWarning\}<\/div>\}/);
  for (const forbidden of ['Focusable', 'tabIndex', 'ToggleField', 'SliderField', 'TextField', 'ButtonItem', 'onClick']) {
    assert.equal(block.includes(forbidden), false, `limit warning should not contain ${forbidden}`);
  }
  assert.match(indexSource, /polledStatusUpdate/);
  assert.match(indexSource, /limitInactiveWarning\(limitEnabled, daemonStatus\)/);
});

test("QAM limit apply preserves unsaved min/max/LED fields and confirms saved thresholds", () => {
  assert.match(indexSource, /limitConfirmationMessage\(enabled, max, min\)/);
  assert.match(indexSource, /statusFormUpdate\(formRef\.current, data, options\)/);
  assert.match(indexSource, /syncLimitFields: false/);
  assert.match(indexSource, /syncLedFields: false/);
  assert.match(indexSource, /refreshStatusPreservingForms/);
  assert.match(indexSource, /polledStatusUpdate\(formRef\.current, response\.data\)/);
  assert.match(indexSource, /const chargeInhibit = status\?\.charge\?\.current/);
});
