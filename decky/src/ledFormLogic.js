import { normalizeHex } from "./colorLogic.js";

export const INVALID_COLOR_ERROR = "invalid-color: use #RRGGBB";

// Build the LED request for the sleep-mode toggle from the CURRENT form values
// (ledOn/brightness/hexInput), never from stale persisted status. This keeps
// hardware/persisted state aligned with what the user sees and avoids resetting
// unsaved LED form fields via a status reload.
export const buildSleepLedRequest = ({ ledOn, brightness, hexInput, checked }) => {
  const color = normalizeHex(hexInput);
  if (!color) {
    return { ok: false, error: INVALID_COLOR_ERROR, normalizedHexInput: hexInput };
  }
  return {
    ok: true,
    normalizedHexInput: color,
    request: {
      on: Boolean(ledOn),
      brightness,
      color,
      suspendMode: checked ? "off" : "oem",
    },
  };
};

export const sleepFormAfterSuccess = (form, checked) => ({
  ...form,
  sleepOff: checked,
});

export const sleepFormAfterFailure = (form, previousSleepOff) => ({
  ...form,
  sleepOff: previousSleepOff,
});
