export const BATTERY_POWER_TOOLTIP: string;
export const CHARGE_RATE_TOOLTIP: string;
export const BATTERY_CAPACITY_TOOLTIP: string;
export const POLL_INTERVAL_MS: number;
export const EMPTY_TEXT: string;
export interface BatteryInfo {
  capacity?: number | null;
  status?: string | null;
  acOnline?: boolean | null;
  energyNow?: number | null;
  energyFull?: number | null;
  powerNow?: number | null;
  chargeBehaviour?: string | null;
}
export interface BatteryMetrics {
  capacityPercent: number | null;
  powerWatts: number | null;
  chargeRatePercentPerHour: number | null;
  kernelStatus: string | null;
  batteryPercentText: string;
  powerText: string;
  chargeRateText: string;
  batteryTooltip: string;
  powerTooltip: string;
  chargeRateTooltip: string;
}
export interface QamFormSnapshot {
  ledOn: boolean;
  brightness: number;
  colorHex: string;
  hexInput: string;
  sleepOff: boolean;
  limitEnabled: boolean;
  limitMin: string;
  limitMax: string;
}
export function batteryMetrics(battery?: BatteryInfo | null): BatteryMetrics;
export function emptyBatteryMetrics(): BatteryMetrics;
export function shouldPollMetrics(input?: { busy?: boolean; inFlight?: boolean; cancelled?: boolean }): boolean;
export function polledMetricsUpdate(form: QamFormSnapshot, status?: { battery?: BatteryInfo | null } | null): { metrics: BatteryMetrics; form: QamFormSnapshot };
