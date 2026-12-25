// Pure policy/ordering helpers for the QAM form. Native @decky/ui components and
// Steam GamepadUI own actual focus traversal/activation/OSK; ColorWheel is visual only.
export const FOCUS_ORDER = Object.freeze([
  "chargeLimit",
  "limitMin",
  "limitMax",
  "applyLimit",
  "bypassCharging",
  "ledOn",
  "brightness",
  "hexColor",
  "sleepOff",
  "applyLed",
  "refresh",
]);

export const VISUAL_ONLY_CONTROLS = Object.freeze(["colorWheel", "colorPreview"]);

export const nextFocusTarget = (currentId, direction, enabledIds = FOCUS_ORDER) => {
  const enabled = FOCUS_ORDER.filter((id) => !enabledIds || enabledIds.includes(id));
  const index = enabled.indexOf(currentId);
  if (index < 0) return null;
  const backwards = direction === "previous" || direction === "up" || direction === "left";
  const nextIndex = index + (backwards ? -1 : 1);
  return nextIndex >= 0 && nextIndex < enabled.length ? enabled[nextIndex] : null;
};

export const nextToggleValue = (checked) => !checked;

export const adjustSliderValue = (value, direction, min = 0, max = 255, step = 1) => {
  const delta = (direction === "down" || direction === "left" || direction === -1 ? -1 : 1) * step;
  return Math.min(max, Math.max(min, value + delta));
};
