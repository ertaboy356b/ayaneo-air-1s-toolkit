import { callable, definePlugin } from "@decky/api";
import { ButtonItem, PanelSection, PanelSectionRow, SliderField, staticClasses, TextField, ToggleField } from "@decky/ui";
import { useEffect, useRef, useState } from "react";
import { ColorWheel } from "./ColorWheel";
import { normalizeHex } from "./colorLogic.js";
import { batteryMetrics, emptyBatteryMetrics, shouldPollMetrics, POLL_INTERVAL_MS } from "./batteryLogic.js";
import type { BatteryInfo, BatteryMetrics } from "./batteryLogic.js";
import { limitConfirmationMessage, limitInactiveWarning, normalizeDaemonStatus, polledStatusUpdate, statusFormUpdate } from "./limitWarningLogic.js";
import type { DaemonStatus } from "./limitWarningLogic.js";
import { layoutCss } from "./layoutCss.js";
import { buildSleepLedRequest, sleepFormAfterFailure, sleepFormAfterSuccess } from "./ledFormLogic.js";

const BYPASS_CAVEAT = "Charge-behaviour token control only — true bypass/battery effect unverified (lower-SoC validation deferred)";

type CliError = { code: string; message: string; exitCode?: number | null };
type CliResult<T> = { success: boolean; data: T | null; error: CliError | null };
type DeviceInfo = { supported?: boolean };
type ChargeInfo = { current?: string | null };
type SuspendInfo = { current?: string | null; advertised?: string[] } | null;
type LedInfo = { available?: boolean; brightness?: number; maxBrightness?: number; multiIndex?: string[]; multiIntensity?: number[]; suspendMode?: SuspendInfo };
type LimitInfo = { managed?: boolean; enabled?: boolean; upperPercent?: number; lowerPercent?: number; error?: string | null };
type StatusData = { device?: DeviceInfo; battery?: BatteryInfo | null; daemon?: { running?: boolean | null; status?: string | null; error?: string | null } | null; charge?: ChargeInfo; led?: LedInfo; limit?: LimitInfo };

const getStatus = callable<[], CliResult<StatusData>>("get_status");
const applyLedApi = callable<[boolean, number | null, string, string | null], CliResult<unknown>>("apply_led");
const applyLimitApi = callable<[boolean, number, number], CliResult<unknown>>("apply_limit");
const setManualChargeApi = callable<[string], CliResult<unknown>>("set_manual_charge");

const formatError = (error: CliError | null) => error ? `${error.code}: ${error.message}` : "Unknown error";

const Content = () => {
  const [status, setStatus] = useState<StatusData | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [ledOn, setLedOn] = useState(false);
  const [brightness, setBrightness] = useState(0);
  const [colorHex, setColorHex] = useState("#000000");
  const [hexInput, setHexInput] = useState("#000000");
  const [sleepOff, setSleepOff] = useState(false);
  const [limitEnabled, setLimitEnabled] = useState(false);
  const [limitMin, setLimitMin] = useState("70");
  const [limitMax, setLimitMax] = useState("80");
  const [metrics, setMetrics] = useState<BatteryMetrics>(() => emptyBatteryMetrics());
  const [daemonStatus, setDaemonStatus] = useState<DaemonStatus>(() => normalizeDaemonStatus(null));
  const busyRef = useRef(false);
  const formRef = useRef({
    ledOn: false, brightness: 0, colorHex: "#000000", hexInput: "#000000", sleepOff: false,
    limitEnabled: false, limitMin: "70", limitMax: "80",
  });
  busyRef.current = busy;
  formRef.current = { ledOn, brightness, colorHex, hexInput, sleepOff, limitEnabled, limitMin, limitMax };

  const applyStatus = (data: StatusData, options: { syncLimitFields?: boolean; syncLedFields?: boolean } = {}) => {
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

  const load = async (
    successMessage?: string,
    preserveError = false,
    options: { syncLimitFields?: boolean; syncLedFields?: boolean } = {},
  ) => {
    const response = await getStatus();
    if (response.success && response.data) {
      applyStatus(response.data, options);
      if (!preserveError) setError(null);
      setMessage(successMessage ?? null);
    } else if (!preserveError) {
      setError(formatError(response.error));
      setMessage(null);
    } else {
      setMessage(null);
    }
  };

  // Refresh live charge/limit/daemon/metrics without touching any form fields.
  const refreshStatusPreservingForms = async (): Promise<boolean> => {
    try {
      const response = await getStatus();
      if (response.success && response.data) {
        applyStatus(response.data, { syncLimitFields: false, syncLedFields: false });
        return true;
      }
    } catch {
      // Preserve current form/status on refresh failure.
    }
    return false;
  };

  useEffect(() => {
    let cancelled = false;
    const init = async () => {
      try {
        const response = await getStatus();
        if (cancelled) return;
        if (response.success && response.data) applyStatus(response.data);
        else setError(formatError(response.error));
      } catch (exc) {
        if (!cancelled) setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
      }
    };
    void init();
    return () => { cancelled = true; };
  }, []);

  useEffect(() => {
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
      } catch {
        // Best-effort polling: keep previous metrics and do not disturb form/error/message.
      } finally {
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

  const commitHexInput = (): string | null => {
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

  const handlePickerChange = (value: string) => {
    const normalized = normalizeHex(value) ?? "#000000";
    setColorHex(normalized);
    setHexInput(normalized);
    setError(null);
    setMessage(null);
  };

  const handleHexInput = (value: string) => {
    setHexInput(value);
    const normalized = normalizeHex(value);
    if (normalized) {
      setColorHex(normalized);
      setError(null);
    } else if (value.trim() !== "") {
      setError("invalid-color: use #RRGGBB");
      setMessage(null);
    } else {
      setError(null);
    }
  };

  const handleApplyLed = async () => {
    if (busy) return;
    const normalized = commitHexInput();
    if (!normalized) return;
    setBusy(true); setMessage(null);
    try {
      const response = await applyLedApi(ledOn, brightness, normalized, null);
      if (!response.success) { setError(formatError(response.error)); return; }
      await load("LED applied", false, { syncLimitFields: false, syncLedFields: true });
    } catch (exc) {
      setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
    } finally { setBusy(false); }
  };

  const handleSleepChange = async (checked: boolean) => {
    if (busy || !suspendAvailable) return;
    const previousSleepOff = sleepOff;
    const planned = buildSleepLedRequest({ ledOn, brightness, hexInput, checked });
    if (!planned.ok) {
      setError(planned.error);
      setMessage(null);
      return;
    }
    const nextForm = sleepFormAfterSuccess(
      { ledOn, brightness, colorHex: planned.request.color, hexInput: planned.normalizedHexInput, sleepOff },
      checked,
    );
    setHexInput(nextForm.hexInput);
    setColorHex(nextForm.colorHex);
    setSleepOff(nextForm.sleepOff); setBusy(true); setError(null); setMessage(null);
    try {
      const response = await applyLedApi(
        planned.request.on,
        planned.request.brightness,
        planned.request.color,
        planned.request.suspendMode,
      );
      if (!response.success) {
        const failedForm = sleepFormAfterFailure(
          { ledOn: nextForm.ledOn, brightness: nextForm.brightness, colorHex: nextForm.colorHex, hexInput: nextForm.hexInput, sleepOff: nextForm.sleepOff },
          previousSleepOff,
        );
        setSleepOff(failedForm.sleepOff);
        setError(formatError(response.error));
        return;
      }
      // Applied using current form values so hardware/persisted state match the
      // form; do NOT reload status here, which would overwrite unsaved LED fields.
      setMessage(checked ? "Sleep LED off" : "Sleep LED default");
    } catch (exc) {
      const failedForm = sleepFormAfterFailure(
        { ledOn: nextForm.ledOn, brightness: nextForm.brightness, colorHex: nextForm.colorHex, hexInput: nextForm.hexInput, sleepOff: nextForm.sleepOff },
        previousSleepOff,
      );
      setSleepOff(failedForm.sleepOff);
      setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
    } finally { setBusy(false); }
  };

  const applyLimit = async (enabled: boolean, previousLimitEnabled = enabled) => {
    if (busy) return;
    const min = Number(limitMin);
    const max = Number(limitMax);
    if (!Number.isInteger(min) || !Number.isInteger(max) ||
        min < 1 || min > 100 || max < 1 || max > 100 || min >= max || max - min < 5) {
      setLimitEnabled(previousLimitEnabled);
      setError("invalid-thresholds: Min/Max 1..100, Min < Max, gap >= 5");
      setMessage(null);
      return;
    }
    setBusy(true); setError(null); setMessage(null);
    try {
      const response = await applyLimitApi(enabled, max, min);
      if (!response.success) {
        const refreshed = await refreshStatusPreservingForms();
        if (!refreshed) setLimitEnabled(previousLimitEnabled);
        setError(formatError(response.error));
        setMessage(null);
        return;
      }
      await load(limitConfirmationMessage(enabled, max, min), false, { syncLimitFields: true, syncLedFields: false });
    } catch (exc) {
      setLimitEnabled(previousLimitEnabled);
      setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
    } finally { setBusy(false); }
  };

  const handleLimitToggle = async (checked: boolean) => {
    if (busy) return;
    const previous = limitEnabled;
    setLimitEnabled(checked);
    await applyLimit(checked, previous);
  };

  const handleBypassChange = async (checked: boolean) => {
    if (limitEnabled || busy || !supported) return;
    setBusy(true); setError(null); setMessage(null);
    try {
      const response = await setManualChargeApi(checked ? "inhibit-charge" : "auto");
      if (!response.success) {
        await refreshStatusPreservingForms();
        setError(formatError(response.error));
        setMessage(null);
        return;
      }
      await load(undefined, false, { syncLimitFields: false, syncLedFields: false });
    } catch (exc) {
      setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
    } finally { setBusy(false); }
  };

  const refresh = async () => {
    if (busy) return;
    setBusy(true);
    try { await load(); } catch (exc) {
      setError(`backend unavailable: ${exc instanceof Error ? exc.message : String(exc)}`);
    } finally { setBusy(false); }
  };

  const limitWarning = limitInactiveWarning(limitEnabled, daemonStatus);

  return (
    <>
      <style>{layoutCss}</style>
      <PanelSection>
        <PanelSectionRow>
          <div className="aytk-card aytk-metrics-card" role="group" aria-label="Battery metrics (BMS battery power, not wall input)">
            <div className="aytk-metrics-grid">
              <div className="aytk-metric" title={metrics.batteryTooltip}>
                <span className="aytk-metric-label">Battery</span>
                <span className="aytk-metric-value">{metrics.batteryPercentText}</span>
              </div>
              <div className="aytk-metric" title={metrics.powerTooltip}>
                <span className="aytk-metric-label">BMS power</span>
                <span className="aytk-metric-value">{metrics.powerText}</span>
              </div>
              <div className="aytk-metric" title={metrics.chargeRateTooltip}>
                <span className="aytk-metric-label">Charge rate</span>
                <span className="aytk-metric-value">{metrics.chargeRateText}</span>
              </div>
            </div>
          </div>
        </PanelSectionRow>
      </PanelSection>

      <PanelSection>
        <PanelSectionRow>
          <div className="aytk-card">
            <ToggleField
              label="Charge Limit"
              checked={limitEnabled}
              disabled={busy || !supported}
              highlightOnFocus
              onChange={checked => void handleLimitToggle(checked)}
            />
            {limitWarning && <div className="aytk-limit-warning" role="status">{limitWarning}</div>}
            <TextField
              label="Min"
              value={limitMin}
              disabled={busy || !supported}
              mustBeNumeric
              rangeMin={1}
              rangeMax={100}
              onChange={e => setLimitMin(e.target.value)}
              onKeyDown={e => { if (e.key === "Enter") void applyLimit(limitEnabled); }}
            />
            <TextField
              label="Max"
              value={limitMax}
              disabled={busy || !supported}
              mustBeNumeric
              rangeMin={1}
              rangeMax={100}
              onChange={e => setLimitMax(e.target.value)}
              onKeyDown={e => { if (e.key === "Enter") void applyLimit(limitEnabled); }}
            />
            <ButtonItem layout="below" disabled={busy || !supported} onClick={() => void applyLimit(limitEnabled)}>Apply</ButtonItem>
            <ToggleField
              label={(
                <span title={limitEnabled ? `Locked by Charge Limit — ${BYPASS_CAVEAT}` : BYPASS_CAVEAT}
                  aria-label={`Bypass Charging — ${limitEnabled ? "Locked by Charge Limit — " : ""}${BYPASS_CAVEAT}`}>
                  Bypass Charging
                </span>
              )}
              tooltip={limitEnabled ? `Locked by Charge Limit — ${BYPASS_CAVEAT}` : BYPASS_CAVEAT}
              checked={chargeInhibit}
              disabled={busy || !supported || limitEnabled}
              highlightOnFocus
              onChange={checked => void handleBypassChange(checked)}
            />
          </div>
        </PanelSectionRow>
      </PanelSection>

      <PanelSection>
        <PanelSectionRow>
          <div className="aytk-card">
            <ToggleField
              label="LED"
              checked={ledOn}
              disabled={busy || !ledAvailable}
              highlightOnFocus
              onChange={setLedOn}
            />
            <div className="aytk-slider-wrap">
              <SliderField
                className="aytk-slider-field"
                label="Brightness"
                value={brightness}
                min={0}
                max={maxBrightness}
                step={1}
                showValue
                disabled={busy || !ledAvailable}
                onChange={setBrightness}
              />
            </div>
            <div className="aytk-section-caption">Color</div>
            <TextField
              label="HEX"
              value={hexInput}
              disabled={busy || !ledAvailable}
              onChange={e => handleHexInput(e.target.value)}
              onBlur={() => { commitHexInput(); }}
              onKeyDown={e => { if (e.key === "Enter") { e.preventDefault(); commitHexInput(); } }}
            />
            <div className="aytk-color-preview" style={{ background: colorHex }} aria-hidden="true" />
            <ColorWheel color={colorHex} disabled={busy || !ledAvailable} onChange={handlePickerChange} />
            <ToggleField
              label="Turn off LED in sleep mode"
              checked={sleepOff}
              disabled={busy || !suspendAvailable}
              highlightOnFocus
              onChange={checked => void handleSleepChange(checked)}
            />
            <ButtonItem layout="below" disabled={busy || !ledAvailable} onClick={() => void handleApplyLed()}>Apply LED</ButtonItem>
            <ButtonItem layout="below" disabled={busy} onClick={() => void refresh()}>Refresh</ButtonItem>
            {(error || message) && <div className="aytk-message">{error ?? message}</div>}
          </div>
        </PanelSectionRow>
      </PanelSection>
    </>
  );
};

const Icon = () => (
  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" style={{ width: "1em", height: "1em" }}>
    <rect x="5" y="3" width="14" height="18" rx="3" />
    <circle cx="10" cy="10" r="1.5" />
    <circle cx="14" cy="10" r="1.5" />
    <path d="M9 16h6" />
  </svg>
);

export default definePlugin(() => ({
  name: "Ayaneo Air 1S Toolkit",
  titleView: <div className={staticClasses.Title}>Ayaneo Air 1S Toolkit</div>,
  content: <Content />,
  icon: <Icon />,
}));
