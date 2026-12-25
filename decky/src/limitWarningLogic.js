import { batteryMetrics } from "./batteryLogic.js";
import { rgbToHex } from "./colorLogic.js";

export const LIMIT_INACTIVE_WARNING = "Limit inactive: background service not running";

export const normalizeDaemonStatus = (daemon) => {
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

export const limitInactiveWarning = (limitEnabled, daemon) => {
  if (!limitEnabled) return "";
  return normalizeDaemonStatus(daemon).status === "running" ? "" : LIMIT_INACTIVE_WARNING;
};

// Polling/merge helper: refreshes battery metrics, daemon status/warning, and live
// charge/limit state (for Bypass checkbox after daemon tick) while returning form
// values unchanged so unsaved LED/limit fields are never overwritten.
export const polledStatusUpdate = (form, status) => {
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

export const limitConfirmationMessage = (enabled, upper, lower) =>
  `Charge Limit ${enabled ? "on" : "off"}: upper ${upper}% / lower ${lower}%`;

// Pure status->form merge with explicit preservation flags:
// - syncLimitFields only after initial/explicit Refresh or successful Limit Apply
// - syncLedFields on Refresh/LED Apply/Sleep (not Limit Apply/errors/polling)
export const statusFormUpdate = (form, status, options = {}) => {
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
