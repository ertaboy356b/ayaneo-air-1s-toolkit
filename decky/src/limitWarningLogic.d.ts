import type { BatteryInfo, BatteryMetrics, QamFormSnapshot } from "./batteryLogic.js";
export const LIMIT_INACTIVE_WARNING: string;
export interface DaemonStatus {
  running: boolean | null;
  status: "running" | "not-running" | "unknown";
  error: string | null;
}
export interface StatusFormUpdateOptions {
  syncLimitFields?: boolean;
  syncLedFields?: boolean;
}
export function normalizeDaemonStatus(daemon?: { running?: boolean | null; status?: string | null; error?: string | null } | null): DaemonStatus;
export function limitInactiveWarning(limitEnabled: boolean, daemon?: { running?: boolean | null; status?: string | null; error?: string | null } | null): string;
export function limitConfirmationMessage(enabled: boolean, upper: number, lower: number): string;
export function statusFormUpdate(form: QamFormSnapshot, status?: {
  led?: { brightness?: number | null; multiIndex?: string[] | null; multiIntensity?: number[] | null; suspendMode?: { current?: string | null } | null } | null;
  limit?: { enabled?: boolean | null; upperPercent?: number | null; lowerPercent?: number | null } | null;
} | null, options?: StatusFormUpdateOptions): QamFormSnapshot;
export function polledStatusUpdate(form: QamFormSnapshot, status?: {
  battery?: BatteryInfo | null;
  charge?: { current?: string | null } | null;
  limit?: { enabled?: boolean | null } | null;
  daemon?: { running?: boolean | null; status?: string | null; error?: string | null } | null;
} | null): {
  metrics: BatteryMetrics;
  daemon: DaemonStatus;
  limitEnabled: boolean;
  chargeInhibit: boolean | null;
  warning: string;
  form: QamFormSnapshot;
};
