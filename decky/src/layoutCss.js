export const layoutCss = `
.aytk-card {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 6px 10px;
  border-radius: 8px;
  background: rgba(0, 0, 0, 0.24);
  border: 1px solid rgba(255, 255, 255, 0.08);
  box-sizing: border-box;
  width: 100%;
  min-width: 0;
}
.aytk-card > * {
  width: 100%;
  max-width: 100%;
  min-width: 0;
  box-sizing: border-box;
}
.aytk-card :focus-visible {
  outline: 2px solid #4cc9f0;
  outline-offset: 1px;
}
/* Native @decky/ui Field/SliderField rows use fixed min-widths in QAM
   (270px label container, 250px control container, 100px slider control) and
   the slider track/handle are wider than the card content in narrow QAM
   panels. Scope min-width overrides to our cards; do NOT use overflow:hidden
   so the focus outline is never clipped. */
.aytk-card .kwxrGJQL5-4- {
  min-width: 0;
  max-width: 100%;
  box-sizing: border-box;
}
.aytk-card .kwxrGJQL5-4-._85iACv78fHc- .d9idqOcUtlU-,
.aytk-card .kwxrGJQL5-4-._85iACv78fHc- .BS96L19566Q- {
  min-width: 0 !important;
  max-width: 100%;
  box-sizing: border-box;
}
.aytk-slider-wrap {
  width: 100%;
  max-width: 100%;
  min-width: 0;
  box-sizing: border-box;
  padding: 0 2px;
}
.aytk-slider-field {
  width: 100%;
  max-width: 100%;
  min-width: 0;
  box-sizing: border-box;
  --gamepad-field-control-min-width: 0px;
  --slider-min-width: 0px;
}
.aytk-card .SliderControlPanelGroup,
.aytk-card .SliderControl,
.aytk-card .SliderTrack,
.aytk-card .SliderHandleContainer {
  min-width: 0;
  max-width: 100%;
  box-sizing: border-box;
}
.aytk-card .SliderControlPanelGroup,
.aytk-card .SliderControl {
  width: 100%;
}
.aytk-card .SliderTrack {
  width: 100%;
}
.aytk-limit-warning {
  font-size: 11px;
  line-height: 1.3;
  color: #ffd166;
  overflow-wrap: anywhere;
  padding: 1px 0 2px;
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}
.aytk-section-caption {
  font-size: 12px;
  line-height: 1.25;
  opacity: 0.78;
  padding: 2px 0 0;
}
.aytk-color-preview {
  height: 24px;
  width: 100%;
  border-radius: 4px;
  border: 1px solid rgba(255, 255, 255, 0.18);
  box-sizing: border-box;
}
.aytk-wheel-wrap {
  display: flex;
  justify-content: center;
  align-items: center;
  width: 100%;
  min-width: 0;
  padding: 4px 0 2px;
  box-sizing: border-box;
}
.aytk-wheel-wrap.aytk-wheel-disabled {
  opacity: 0.65;
  pointer-events: none;
}
.aytk-wheel {
  display: block;
  flex: 0 0 auto;
  border-radius: 50%;
  touch-action: none;
  cursor: crosshair;
  outline: none;
}
.aytk-metrics-card {
  padding: 4px 10px;
  gap: 0;
}
.aytk-metrics-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 4px;
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}
.aytk-metric {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  min-width: 0;
  text-align: center;
}
.aytk-metric-label {
  font-size: 10px;
  line-height: 1.2;
  opacity: 0.78;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  max-width: 100%;
}
.aytk-metric-value {
  font-size: 13px;
  line-height: 1.25;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  max-width: 100%;
}
.aytk-message {
  font-size: 12px;
  line-height: 1.35;
  opacity: 0.92;
  overflow-wrap: anywhere;
  padding-top: 2px;
}
`;
