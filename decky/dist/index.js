const manifest = {"name":"Ayaneo Air 1S Toolkit"};
const API_VERSION = 3;
const internalAPIConnection = window.__DECKY_SECRET_INTERNALS_DO_NOT_USE_OR_YOU_WILL_BE_FIRED_deckyLoaderAPIInit;
if (!internalAPIConnection) {
    throw new Error('[@decky/api]: Failed to connect to the loader as as the loader API was not initialized. This is likely a bug in Decky Loader.');
}
let api;
try {
    api = internalAPIConnection.connect(API_VERSION, manifest.name);
}
catch {
    api = internalAPIConnection.connect(1, manifest.name);
    console.warn(`[@decky/api] Requested API version ${API_VERSION} but the running loader only supports version 1. Some features may not work.`);
}
if (api._version != API_VERSION) {
    console.warn(`[@decky/api] Requested API version ${API_VERSION} but the running loader only supports version ${api._version}. Some features may not work.`);
}
const callable = api.callable;
const definePlugin = (fn) => {
    return (...args) => {
        return fn(...args);
    };
};

const clampChannel = (value) => Math.max(0, Math.min(255, Math.round(Number.isFinite(value) ? value : 0)));

const normalizeHex = (value) => {
  if (typeof value !== "string") return null;
  let hex = value.trim();
  if (hex.startsWith("#")) hex = hex.slice(1);
  if (hex.length === 8) hex = hex.slice(2); // #AARRGGBB: ignore alpha
  return /^[0-9a-fA-F]{6}$/.test(hex) ? `#${hex.toLowerCase()}` : null;
};

const hexToRgb = (value) => {
  const normalized = normalizeHex(value);
  if (!normalized) return null;
  return {
    r: parseInt(normalized.slice(1, 3), 16),
    g: parseInt(normalized.slice(3, 5), 16),
    b: parseInt(normalized.slice(5, 7), 16),
  };
};

const rgbToHex = (red, green, blue) => {
  const channel = (value) => clampChannel(value).toString(16).padStart(2, "0");
  return `#${channel(red)}${channel(green)}${channel(blue)}`;
};

const rgbToHsv = (red, green, blue) => {
  const r = clampChannel(red) / 255;
  const g = clampChannel(green) / 255;
  const b = clampChannel(blue) / 255;
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  const delta = max - min;
  let h = 0;
  if (delta > 0) {
    if (max === r) h = 60 * (((g - b) / delta) % 6);
    else if (max === g) h = 60 * (((b - r) / delta) + 2);
    else h = 60 * (((r - g) / delta) + 4);
  }
  if (h < 0) h += 360;
  return { h, s: max <= 0 ? 0 : delta / max, v: max };
};

const hsvToRgb = (hue, saturation, value) => {
  const h = ((hue % 360) + 360) % 360;
  const s = Math.max(0, Math.min(1, saturation));
  const v = Math.max(0, Math.min(1, value));
  const chroma = v * s;
  const x = chroma * (1 - Math.abs(((h / 60) % 2) - 1));
  const m = v - chroma;
  let r = 0;
  let g = 0;
  let b = 0;
  if (h < 60) [r, g, b] = [chroma, x, 0];
  else if (h < 120) [r, g, b] = [x, chroma, 0];
  else if (h < 180) [r, g, b] = [0, chroma, x];
  else if (h < 240) [r, g, b] = [0, x, chroma];
  else if (h < 300) [r, g, b] = [x, 0, chroma];
  else [r, g, b] = [chroma, 0, x];
  return {
    r: Math.round((r + m) * 255),
    g: Math.round((g + m) * 255),
    b: Math.round((b + m) * 255),
  };
};

const hexToHsv = (value, fallbackHue = 0) => {
  const rgb = hexToRgb(value);
  if (!rgb) return null;
  const hsv = rgbToHsv(rgb.r, rgb.g, rgb.b);
  if (hsv.s === 0) hsv.h = ((fallbackHue % 360) + 360) % 360;
  return hsv;
};

const hsvToHex = (hue, saturation, value) => {
  const rgb = hsvToRgb(hue, saturation, value);
  return rgbToHex(rgb.r, rgb.g, rgb.b);
};

const geometry = (size) => {
    const center = size / 2;
    const radius = size / 2 - 2;
    return { center, radius, inner: radius * 0.70, half: radius * 0.46 };
};
const initialHsv = (color) => hexToHsv(color) ?? { h: 0, s: 0, v: 0 };
// Visual-only color wheel for pointer/touch and synced preview. It is intentionally
// NOT Focusable and has no tabIndex/controller handlers so Steam GamepadUI traversal
// skips the wheel; HEX TextField is the primary controller RGB control.
const ColorWheel = ({ color, disabled = false, onChange, size = 128 }) => {
    const canvasRef = SP_REACT.useRef(null);
    const dragRef = SP_REACT.useRef(null);
    const hsvRef = SP_REACT.useRef(initialHsv(color));
    const [hsv, setHsv] = SP_REACT.useState(hsvRef.current);
    SP_REACT.useEffect(() => {
        const normalized = hsvToHex(hsvRef.current.h, hsvRef.current.s, hsvRef.current.v);
        if (normalized !== color) {
            const next = hexToHsv(color, hsvRef.current.h);
            if (next) {
                const changed = next.h !== hsvRef.current.h || next.s !== hsvRef.current.s || next.v !== hsvRef.current.v;
                if (changed) {
                    hsvRef.current = next;
                    setHsv(next);
                }
            }
        }
    }, [color]);
    SP_REACT.useEffect(() => {
        const canvas = canvasRef.current;
        if (!canvas)
            return;
        const draw = () => {
            try {
                const dpr = Math.max(1, Math.min(3, window.devicePixelRatio || 1));
                const pixelSize = Math.max(1, Math.round(size * dpr));
                if (canvas.width !== pixelSize)
                    canvas.width = pixelSize;
                if (canvas.height !== pixelSize)
                    canvas.height = pixelSize;
                const context = canvas.getContext("2d");
                if (!context)
                    return;
                const { center, radius, inner, half } = geometry(size);
                context.setTransform(1, 0, 0, 1, 0, 0);
                context.clearRect(0, 0, pixelSize, pixelSize);
                const image = context.createImageData(pixelSize, pixelSize);
                const data = image.data;
                for (let y = 0; y < pixelSize; y++) {
                    for (let x = 0; x < pixelSize; x++) {
                        const dx = (x + 0.5) / dpr - center;
                        const dy = (y + 0.5) / dpr - center;
                        let red = 0;
                        let green = 0;
                        let blue = 0;
                        let alpha = 0;
                        if (Math.abs(dx) <= half && Math.abs(dy) <= half) {
                            const saturation = (dx + half) / (2 * half);
                            const value = 1 - (dy + half) / (2 * half);
                            const rgb = hsvToRgb(hsv.h, saturation, value);
                            red = rgb.r;
                            green = rgb.g;
                            blue = rgb.b;
                            alpha = 255;
                        }
                        else {
                            const distance = Math.sqrt(dx * dx + dy * dy);
                            if (distance >= inner && distance <= radius) {
                                const hue = (Math.atan2(dy, dx) * 180 / Math.PI + 360) % 360;
                                const rgb = hsvToRgb(hue, 1, 1);
                                red = rgb.r;
                                green = rgb.g;
                                blue = rgb.b;
                                alpha = 255;
                            }
                        }
                        const index = (y * pixelSize + x) * 4;
                        data[index] = red;
                        data[index + 1] = green;
                        data[index + 2] = blue;
                        data[index + 3] = alpha;
                    }
                }
                context.putImageData(image, 0, 0);
                context.setTransform(dpr, 0, 0, dpr, 0, 0);
                const svPoint = {
                    x: center + (2 * hsv.s - 1) * half,
                    y: center + (2 * (1 - hsv.v) - 1) * half,
                };
                context.beginPath();
                context.arc(svPoint.x, svPoint.y, 4.5, 0, Math.PI * 2);
                context.lineWidth = 2;
                context.strokeStyle = "#000";
                context.stroke();
                context.beginPath();
                context.arc(svPoint.x, svPoint.y, 4.5, 0, Math.PI * 2);
                context.lineWidth = 1.5;
                context.strokeStyle = "#fff";
                context.stroke();
                const angle = hsv.h * Math.PI / 180;
                const ringRadius = (radius + inner) / 2;
                const huePoint = { x: center + Math.cos(angle) * ringRadius, y: center + Math.sin(angle) * ringRadius };
                context.beginPath();
                context.arc(huePoint.x, huePoint.y, 5, 0, Math.PI * 2);
                context.lineWidth = 2.5;
                context.strokeStyle = "#000";
                context.stroke();
                context.beginPath();
                context.arc(huePoint.x, huePoint.y, 5, 0, Math.PI * 2);
                context.lineWidth = 1.5;
                context.strokeStyle = "#fff";
                context.stroke();
            }
            catch {
                // Keep the visual fallback background if canvas drawing is unavailable.
            }
        };
        draw();
        const frame = typeof window !== "undefined" && window.requestAnimationFrame
            ? window.requestAnimationFrame(draw)
            : null;
        return () => {
            if (frame !== null && typeof window !== "undefined" && window.cancelAnimationFrame) {
                window.cancelAnimationFrame(frame);
            }
        };
    }, [hsv.h, hsv.s, hsv.v, size]);
    const apply = (next) => {
        const clamped = { h: ((next.h % 360) + 360) % 360, s: Math.max(0, Math.min(1, next.s)), v: Math.max(0, Math.min(1, next.v)) };
        hsvRef.current = clamped;
        setHsv(clamped);
        onChange(hsvToHex(clamped.h, clamped.s, clamped.v));
    };
    const updateFromPointer = (mode, clientX, clientY, rect) => {
        const current = hsvRef.current;
        const x = clientX - rect.left;
        const y = clientY - rect.top;
        const { center, half } = geometry(size);
        const dx = x - center;
        const dy = y - center;
        if (mode === "sv") {
            apply({
                h: current.h,
                s: (dx + half) / (2 * half),
                v: 1 - (dy + half) / (2 * half),
            });
        }
        else {
            const angle = Math.atan2(dy, dx) * 180 / Math.PI;
            apply({ h: (angle + 360) % 360, s: current.s, v: current.v });
        }
    };
    const hitMode = (clientX, clientY, rect) => {
        const { center, radius, inner, half } = geometry(size);
        const dx = clientX - rect.left - center;
        const dy = clientY - rect.top - center;
        if (Math.abs(dx) <= half && Math.abs(dy) <= half)
            return "sv";
        const distance = Math.sqrt(dx * dx + dy * dy);
        return distance >= inner - 3 && distance <= radius + 3 ? "hue" : null;
    };
    const onPointerDown = (event) => {
        if (disabled)
            return;
        const rect = event.currentTarget.getBoundingClientRect();
        const mode = hitMode(event.clientX, event.clientY, rect);
        if (!mode)
            return;
        dragRef.current = mode;
        event.currentTarget.setPointerCapture(event.pointerId);
        updateFromPointer(mode, event.clientX, event.clientY, rect);
        event.preventDefault();
    };
    const onPointerMove = (event) => {
        const mode = dragRef.current;
        if (disabled || !mode)
            return;
        updateFromPointer(mode, event.clientX, event.clientY, event.currentTarget.getBoundingClientRect());
        event.preventDefault();
    };
    const endDrag = (event) => {
        if (dragRef.current) {
            dragRef.current = null;
            if (event.currentTarget.hasPointerCapture(event.pointerId)) {
                event.currentTarget.releasePointerCapture(event.pointerId);
            }
        }
    };
    return (SP_JSX.jsx("div", { className: `aytk-wheel-wrap${disabled ? " aytk-wheel-disabled" : ""}`, "aria-disabled": disabled, children: SP_JSX.jsx("canvas", { ref: canvasRef, className: "aytk-wheel", width: size, height: size, style: {
                display: "block",
                width: `${size}px`,
                height: `${size}px`,
                minWidth: `${size}px`,
                minHeight: `${size}px`,
                flex: "0 0 auto",
                opacity: disabled ? 0.45 : 1,
            }, role: "img", "aria-label": `Color wheel, current color ${color}. Pointer or touch only; use the HEX field with controller.`, onPointerDown: onPointerDown, onPointerMove: onPointerMove, onPointerUp: endDrag, onPointerCancel: endDrag }) }));
};

// Pure read-only battery metrics formatting/shared policy for the QAM header.
// Power is BMS battery power (power_now), not wall input. Charge rate is derived
// from BMS power/energy and the kernel status sign (can mislead if adapter is weak).

const BATTERY_POWER_TOOLTIP = "BMS battery power (power_now), not wall input.";
const CHARGE_RATE_TOOLTIP = "Derived from BMS power_now / energy_full and kernel status; not wall input/true bypass. Sign follows kernel status (can be misleading if adapter underpowered).";
const BATTERY_CAPACITY_TOOLTIP = "Battery capacity report from the kernel.";
const POLL_INTERVAL_MS = 7000;
const EMPTY_TEXT = "—";

const isFiniteNumber = (value) => typeof value === "number" && Number.isFinite(value);

const roundOneDecimal = (value) => {
  const rounded = Math.sign(value) * Math.round((Math.abs(value) + Number.EPSILON) * 10) / 10;
  return rounded === 0 ? 0 : rounded;
};

const formatOneDecimal = (value) => roundOneDecimal(value).toFixed(1);

const batteryMetrics = (battery) => {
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

const emptyBatteryMetrics = () => batteryMetrics(null);

const shouldPollMetrics = ({ busy = false, inFlight = false, cancelled = false } = {}) =>
  !busy && !inFlight && !cancelled;

const LIMIT_INACTIVE_WARNING = "Limit inactive: background service not running";

const normalizeDaemonStatus = (daemon) => {
  const raw = daemon && typeof daemon === "object" ? daemon : {};
  let running = typeof raw.running === "boolean" ? raw.running : null;
  let status = typeof raw.status === "string" ? raw.status.trim().toLowerCase() : "";
  if (status !== "running" && status !== "not-running" && status !== "unknown") {
    status = running === true ? "running" : running === false ? "not-running" : "unknown";
  }
  if (running === null) {
    if (status === "running") running = true;
    else if (status === "not-running") running = false;
  }
  return {
    running,
    status,
    error: typeof raw.error === "string" ? raw.error : null,
  };
};

const limitInactiveWarning = (limitEnabled, daemon) => {
  if (!limitEnabled) return "";
  return normalizeDaemonStatus(daemon).status === "running" ? "" : LIMIT_INACTIVE_WARNING;
};

// Polling/merge helper: refreshes battery metrics, daemon status/warning, and live
// charge/limit state (for Bypass checkbox after daemon tick) while returning form
// values unchanged so unsaved LED/limit fields are never overwritten.
const polledStatusUpdate = (form, status) => {
  const daemon = normalizeDaemonStatus(status?.daemon);
  const persistedLimitEnabled = typeof status?.limit?.enabled === "boolean"
    ? status.limit.enabled
    : Boolean(form?.limitEnabled);
  const chargeInhibit = typeof status?.charge?.current === "string"
    ? status.charge.current === "inhibit-charge"
    : null;
  return {
    metrics: batteryMetrics(status?.battery),
    daemon,
    limitEnabled: persistedLimitEnabled,
    chargeInhibit,
    warning: limitInactiveWarning(persistedLimitEnabled, daemon),
    form: { ...form },
  };
};


const ledRgbFromStatus = (led) => {
  const intensities = led?.multiIntensity ?? [0, 0, 0];
  const index = led?.multiIndex ?? ["red", "green", "blue"];
  const byName = {};
  index.forEach((name, i) => { byName[name] = intensities[i] ?? 0; });
  return [byName.red ?? 0, byName.green ?? 0, byName.blue ?? 0];
};

const limitConfirmationMessage = (enabled, upper, lower) =>
  `Charge Limit ${enabled ? "on" : "off"}: upper ${upper}% / lower ${lower}%`;

// Pure status->form merge with explicit preservation flags:
// - syncLimitFields only after initial/explicit Refresh or successful Limit Apply
// - syncLedFields on Refresh/LED Apply/Sleep (not Limit Apply/errors/polling)
const statusFormUpdate = (form, status, options = {}) => {
  const { syncLimitFields = true, syncLedFields = true } = options;
  const source = form ?? {};
  const [r, g, b] = ledRgbFromStatus(status?.led);
  const hex = rgbToHex(r, g, b);
  return {
    ledOn: syncLedFields ? ((status?.led?.brightness ?? 0) > 0) : Boolean(source.ledOn),
    brightness: syncLedFields ? (status?.led?.brightness ?? 0) : (source.brightness ?? 0),
    colorHex: syncLedFields ? hex : (source.colorHex ?? "#000000"),
    hexInput: syncLedFields ? hex : (source.hexInput ?? "#000000"),
    sleepOff: syncLedFields ? (status?.led?.suspendMode?.current === "off") : Boolean(source.sleepOff),
    limitEnabled: Boolean(status?.limit?.enabled),
    limitMin: syncLimitFields ? String(status?.limit?.lowerPercent ?? 70) : String(source.limitMin ?? "70"),
    limitMax: syncLimitFields ? String(status?.limit?.upperPercent ?? 80) : String(source.limitMax ?? "80"),
  };
};

const layoutCss = `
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

const INVALID_COLOR_ERROR = "invalid-color: use #RRGGBB";

// Build the LED request for the sleep-mode toggle from the CURRENT form values
// (ledOn/brightness/hexInput), never from stale persisted status. This keeps
// hardware/persisted state aligned with what the user sees and avoids resetting
// unsaved LED form fields via a status reload.
const buildSleepLedRequest = ({ ledOn, brightness, hexInput, checked }) => {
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

const sleepFormAfterSuccess = (form, checked) => ({
  ...form,
  sleepOff: checked,
});

const sleepFormAfterFailure = (form, previousSleepOff) => ({
  ...form,
  sleepOff: previousSleepOff,
});

const BYPASS_CAVEAT = "Charge-behaviour token control only — true bypass/battery effect unverified (lower-SoC validation deferred)";
const getStatus = callable("get_status");
const applyLedApi = callable("apply_led");
const applyLimitApi = callable("apply_limit");
const setManualChargeApi = callable("set_manual_charge");
const formatError = (error) => error ? `${error.code}: ${error.message}` : "Unknown error";
const Content = () => {
    const [status, setStatus] = SP_REACT.useState(null);
    const [busy, setBusy] = SP_REACT.useState(false);
    const [error, setError] = SP_REACT.useState(null);
    const [message, setMessage] = SP_REACT.useState(null);
    const [ledOn, setLedOn] = SP_REACT.useState(false);
    const [brightness, setBrightness] = SP_REACT.useState(0);
    const [colorHex, setColorHex] = SP_REACT.useState("#000000");
    const [hexInput, setHexInput] = SP_REACT.useState("#000000");
    const [sleepOff, setSleepOff] = SP_REACT.useState(false);
    const [limitEnabled, setLimitEnabled] = SP_REACT.useState(false);
    const [limitMin, setLimitMin] = SP_REACT.useState("70");
    const [limitMax, setLimitMax] = SP_REACT.useState("80");
    const [metrics, setMetrics] = SP_REACT.useState(() => emptyBatteryMetrics());
    const [daemonStatus, setDaemonStatus] = SP_REACT.useState(() => normalizeDaemonStatus(null));
    const busyRef = SP_REACT.useRef(false);
    const formRef = SP_REACT.useRef({
        ledOn: false, brightness: 0, colorHex: "#000000", hexInput: "#000000", sleepOff: false,
        limitEnabled: false, limitMin: "70", limitMax: "80",
    });
    busyRef.current = busy;
    formRef.current = { ledOn, brightness, colorHex, hexInput, sleepOff, limitEnabled, limitMin, limitMax };
    const applyStatus = (data, options = {}) => {
        setStatus(data);
        setMetrics(batteryMetrics(data.battery));
        setDaemonStatus(normalizeDaemonStatus(data.daemon));
        const form = statusFormUpdate(formRef.current, data, options);
        setLedOn(form.ledOn);
        setBrightness(form.brightness);
        setColorHex(form.colorHex);
        setHexInput(form.hexInput);
        setSleepOff(form.sleepOff);
        setLimitEnabled(form.limitEnabled);
        setLimitMin(form.limitMin);
        setLimitMax(form.limitMax);
    };
    const load = async (successMessage, preserveError = false, options = {}) => {
        const response = await getStatus();
        if (response.success && response.data) {
            applyStatus(response.data, options);
            if (!preserveError)
                setError(null);
            setMessage(successMessage ?? null);
        }
        else if (!preserveError) {
            setError(formatError(response.error));
            setMessage(null);
        }
        else {
            setMessage(null);
        }
    };
    // Refresh live charge/limit/daemon/metrics without touching any form fields.
    const refreshStatusPreservingForms = async () => {
        try {
            const response = await getStatus();
            if (response.success && response.data) {
                applyStatus(response.data, { syncLimitFields: false, syncLedFields: false });
                return true;
            }
        }
        catch {
            // Preserve current form/status on refresh failure.
        }
        return false;
    };
    SP_REACT.useEffect(() => {
        let cancelled = false;
        const init = async () => {
            try {
                const response = await getStatus();
                if (cancelled)
                    return;
                if (response.success && response.data)
                    applyStatus(response.data);
                else
                    setError(formatError(response.error));
            }
            catch (exc) {
                if (!cancelled)
                    setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
            }
        };
        void init();
        return () => { cancelled = true; };
    }, []);
    SP_REACT.useEffect(() => {
        let cancelled = false;
        let inFlight = false;
        const pollMetrics = async () => {
            if (!shouldPollMetrics({ busy: busyRef.current, inFlight, cancelled }))
                return;
            inFlight = true;
            try {
                const response = await getStatus();
                if (!cancelled && !busyRef.current && response.success && response.data) {
                    // Refresh metrics, daemon warning, and live charge/limit state (for Bypass
                    // after daemon tick) without touching unsaved LED/limit form fields.
                    const update = polledStatusUpdate(formRef.current, response.data);
                    setStatus(response.data);
                    setMetrics(update.metrics);
                    setDaemonStatus(update.daemon);
                    if (typeof update.limitEnabled === "boolean" && update.limitEnabled !== formRef.current.limitEnabled)
                        setLimitEnabled(update.limitEnabled);
                }
            }
            catch {
                // Best-effort polling: keep previous metrics and do not disturb form/error/message.
            }
            finally {
                inFlight = false;
            }
        };
        const timer = window.setInterval(() => { void pollMetrics(); }, POLL_INTERVAL_MS);
        return () => {
            cancelled = true;
            window.clearInterval(timer);
        };
    }, []);
    const supported = Boolean(status?.device?.supported);
    const ledAvailable = supported && Boolean(status?.led?.available);
    const maxBrightness = Math.max(1, status?.led?.maxBrightness ?? 255);
    const suspendModes = status?.led?.suspendMode?.advertised ?? [];
    const suspendAvailable = ledAvailable && suspendModes.includes("oem") && suspendModes.includes("off");
    const chargeInhibit = status?.charge?.current === "inhibit-charge";
    const commitHexInput = () => {
        const normalized = normalizeHex(hexInput);
        if (!normalized) {
            setError("invalid-color: use #RRGGBB");
            setMessage(null);
            return null;
        }
        setHexInput(normalized);
        setColorHex(normalized);
        setError(null);
        return normalized;
    };
    const handlePickerChange = (value) => {
        const normalized = normalizeHex(value) ?? "#000000";
        setColorHex(normalized);
        setHexInput(normalized);
        setError(null);
        setMessage(null);
    };
    const handleHexInput = (value) => {
        setHexInput(value);
        const normalized = normalizeHex(value);
        if (normalized) {
            setColorHex(normalized);
            setError(null);
        }
        else if (value.trim() !== "") {
            setError("invalid-color: use #RRGGBB");
            setMessage(null);
        }
        else {
            setError(null);
        }
    };
    const handleApplyLed = async () => {
        if (busy)
            return;
        const normalized = commitHexInput();
        if (!normalized)
            return;
        setBusy(true);
        setMessage(null);
        try {
            const response = await applyLedApi(ledOn, brightness, normalized, null);
            if (!response.success) {
                setError(formatError(response.error));
                return;
            }
            await load("LED applied", false, { syncLimitFields: false, syncLedFields: true });
        }
        catch (exc) {
            setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
        }
        finally {
            setBusy(false);
        }
    };
    const handleSleepChange = async (checked) => {
        if (busy || !suspendAvailable)
            return;
        const previousSleepOff = sleepOff;
        const planned = buildSleepLedRequest({ ledOn, brightness, hexInput, checked });
        if (!planned.ok) {
            setError(planned.error);
            setMessage(null);
            return;
        }
        const nextForm = sleepFormAfterSuccess({ ledOn, brightness, colorHex: planned.request.color, hexInput: planned.normalizedHexInput, sleepOff }, checked);
        setHexInput(nextForm.hexInput);
        setColorHex(nextForm.colorHex);
        setSleepOff(nextForm.sleepOff);
        setBusy(true);
        setError(null);
        setMessage(null);
        try {
            const response = await applyLedApi(planned.request.on, planned.request.brightness, planned.request.color, planned.request.suspendMode);
            if (!response.success) {
                const failedForm = sleepFormAfterFailure({ ledOn: nextForm.ledOn, brightness: nextForm.brightness, colorHex: nextForm.colorHex, hexInput: nextForm.hexInput, sleepOff: nextForm.sleepOff }, previousSleepOff);
                setSleepOff(failedForm.sleepOff);
                setError(formatError(response.error));
                return;
            }
            // Applied using current form values so hardware/persisted state match the
            // form; do NOT reload status here, which would overwrite unsaved LED fields.
            setMessage(checked ? "Sleep LED off" : "Sleep LED default");
        }
        catch (exc) {
            const failedForm = sleepFormAfterFailure({ ledOn: nextForm.ledOn, brightness: nextForm.brightness, colorHex: nextForm.colorHex, hexInput: nextForm.hexInput, sleepOff: nextForm.sleepOff }, previousSleepOff);
            setSleepOff(failedForm.sleepOff);
            setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
        }
        finally {
            setBusy(false);
        }
    };
    const applyLimit = async (enabled, previousLimitEnabled = enabled) => {
        if (busy)
            return;
        const min = Number(limitMin);
        const max = Number(limitMax);
        if (!Number.isInteger(min) || !Number.isInteger(max) ||
            min < 1 || min > 100 || max < 1 || max > 100 || min >= max || max - min < 5) {
            setLimitEnabled(previousLimitEnabled);
            setError("invalid-thresholds: Min/Max 1..100, Min < Max, gap >= 5");
            setMessage(null);
            return;
        }
        setBusy(true);
        setError(null);
        setMessage(null);
        try {
            const response = await applyLimitApi(enabled, max, min);
            if (!response.success) {
                const refreshed = await refreshStatusPreservingForms();
                if (!refreshed)
                    setLimitEnabled(previousLimitEnabled);
                setError(formatError(response.error));
                setMessage(null);
                return;
            }
            await load(limitConfirmationMessage(enabled, max, min), false, { syncLimitFields: true, syncLedFields: false });
        }
        catch (exc) {
            setLimitEnabled(previousLimitEnabled);
            setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
        }
        finally {
            setBusy(false);
        }
    };
    const handleLimitToggle = async (checked) => {
        if (busy)
            return;
        const previous = limitEnabled;
        setLimitEnabled(checked);
        await applyLimit(checked, previous);
    };
    const handleBypassChange = async (checked) => {
        if (limitEnabled || busy || !supported)
            return;
        setBusy(true);
        setError(null);
        setMessage(null);
        try {
            const response = await setManualChargeApi(checked ? "inhibit-charge" : "auto");
            if (!response.success) {
                await refreshStatusPreservingForms();
                setError(formatError(response.error));
                setMessage(null);
                return;
            }
            await load(undefined, false, { syncLimitFields: false, syncLedFields: false });
        }
        catch (exc) {
            setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
        }
        finally {
            setBusy(false);
        }
    };
    const refresh = async () => {
        if (busy)
            return;
        setBusy(true);
        try {
            await load();
        }
        catch (exc) {
            setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
        }
        finally {
            setBusy(false);
        }
    };
    const limitWarning = limitInactiveWarning(limitEnabled, daemonStatus);
    return (SP_JSX.jsxs(SP_JSX.Fragment, { children: [SP_JSX.jsx("style", { children: layoutCss }), SP_JSX.jsx(DFL.PanelSection, { children: SP_JSX.jsx(DFL.PanelSectionRow, { children: SP_JSX.jsx("div", { className: "aytk-card aytk-metrics-card", role: "group", "aria-label": "Battery metrics (BMS battery power, not wall input)", children: SP_JSX.jsxs("div", { className: "aytk-metrics-grid", children: [SP_JSX.jsxs("div", { className: "aytk-metric", title: metrics.batteryTooltip, children: [SP_JSX.jsx("span", { className: "aytk-metric-label", children: "Battery" }), SP_JSX.jsx("span", { className: "aytk-metric-value", children: metrics.batteryPercentText })] }), SP_JSX.jsxs("div", { className: "aytk-metric", title: metrics.powerTooltip, children: [SP_JSX.jsx("span", { className: "aytk-metric-label", children: "BMS power" }), SP_JSX.jsx("span", { className: "aytk-metric-value", children: metrics.powerText })] }), SP_JSX.jsxs("div", { className: "aytk-metric", title: metrics.chargeRateTooltip, children: [SP_JSX.jsx("span", { className: "aytk-metric-label", children: "Charge rate" }), SP_JSX.jsx("span", { className: "aytk-metric-value", children: metrics.chargeRateText })] })] }) }) }) }), SP_JSX.jsx(DFL.PanelSection, { children: SP_JSX.jsx(DFL.PanelSectionRow, { children: SP_JSX.jsxs("div", { className: "aytk-card", children: [SP_JSX.jsx(DFL.ToggleField, { label: "Charge Limit", checked: limitEnabled, disabled: busy || !supported, highlightOnFocus: true, onChange: checked => void handleLimitToggle(checked) }), limitWarning && SP_JSX.jsx("div", { className: "aytk-limit-warning", role: "status", children: limitWarning }), SP_JSX.jsx(DFL.TextField, { label: "Min", value: limitMin, disabled: busy || !supported, mustBeNumeric: true, rangeMin: 1, rangeMax: 100, onChange: e => setLimitMin(e.target.value), onKeyDown: e => { if (e.key === "Enter")
                                    void applyLimit(limitEnabled); } }), SP_JSX.jsx(DFL.TextField, { label: "Max", value: limitMax, disabled: busy || !supported, mustBeNumeric: true, rangeMin: 1, rangeMax: 100, onChange: e => setLimitMax(e.target.value), onKeyDown: e => { if (e.key === "Enter")
                                    void applyLimit(limitEnabled); } }), SP_JSX.jsx(DFL.ButtonItem, { layout: "below", disabled: busy || !supported, onClick: () => void applyLimit(limitEnabled), children: "Apply" }), SP_JSX.jsx(DFL.ToggleField, { label: (SP_JSX.jsx("span", { title: limitEnabled ? `Locked by Charge Limit — ${BYPASS_CAVEAT}` : BYPASS_CAVEAT, "aria-label": `Bypass Charging — ${limitEnabled ? "Locked by Charge Limit — " : ""}${BYPASS_CAVEAT}`, children: "Bypass Charging" })), tooltip: limitEnabled ? `Locked by Charge Limit — ${BYPASS_CAVEAT}` : BYPASS_CAVEAT, checked: chargeInhibit, disabled: busy || !supported || limitEnabled, highlightOnFocus: true, onChange: checked => void handleBypassChange(checked) })] }) }) }), SP_JSX.jsx(DFL.PanelSection, { children: SP_JSX.jsx(DFL.PanelSectionRow, { children: SP_JSX.jsxs("div", { className: "aytk-card", children: [SP_JSX.jsx(DFL.ToggleField, { label: "LED", checked: ledOn, disabled: busy || !ledAvailable, highlightOnFocus: true, onChange: setLedOn }), SP_JSX.jsx("div", { className: "aytk-slider-wrap", children: SP_JSX.jsx(DFL.SliderField, { className: "aytk-slider-field", label: "Brightness", value: brightness, min: 0, max: maxBrightness, step: 1, showValue: true, disabled: busy || !ledAvailable, onChange: setBrightness }) }), SP_JSX.jsx("div", { className: "aytk-section-caption", children: "Color" }), SP_JSX.jsx(DFL.TextField, { label: "HEX", value: hexInput, disabled: busy || !ledAvailable, onChange: e => handleHexInput(e.target.value), onBlur: () => { commitHexInput(); }, onKeyDown: e => { if (e.key === "Enter") {
                                    e.preventDefault();
                                    commitHexInput();
                                } } }), SP_JSX.jsx("div", { className: "aytk-color-preview", style: { background: colorHex }, "aria-hidden": "true" }), SP_JSX.jsx(ColorWheel, { color: colorHex, disabled: busy || !ledAvailable, onChange: handlePickerChange }), SP_JSX.jsx(DFL.ToggleField, { label: "Turn off LED in sleep mode", checked: sleepOff, disabled: busy || !suspendAvailable, highlightOnFocus: true, onChange: checked => void handleSleepChange(checked) }), SP_JSX.jsx(DFL.ButtonItem, { layout: "below", disabled: busy || !ledAvailable, onClick: () => void handleApplyLed(), children: "Apply LED" }), SP_JSX.jsx(DFL.ButtonItem, { layout: "below", disabled: busy, onClick: () => void refresh(), children: "Refresh" }), (error || message) && SP_JSX.jsx("div", { className: "aytk-message", children: error ?? message })] }) }) })] }));
};
const Icon = () => (SP_JSX.jsxs("svg", { viewBox: "0 0 24 24", fill: "none", stroke: "currentColor", strokeWidth: "1.8", style: { width: "1em", height: "1em" }, children: [SP_JSX.jsx("rect", { x: "5", y: "3", width: "14", height: "18", rx: "3" }), SP_JSX.jsx("circle", { cx: "10", cy: "10", r: "1.5" }), SP_JSX.jsx("circle", { cx: "14", cy: "10", r: "1.5" }), SP_JSX.jsx("path", { d: "M9 16h6" })] }));
var index = definePlugin(() => ({
    name: "Ayaneo Air 1S Toolkit",
    titleView: SP_JSX.jsx("div", { className: DFL.staticClasses.Title, children: "Ayaneo Air 1S Toolkit" }),
    content: SP_JSX.jsx(Content, {}),
    icon: SP_JSX.jsx(Icon, {}),
}));

export { index as default };
//# sourceMappingURL=index.js.map
