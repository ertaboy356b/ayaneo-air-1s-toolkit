export const INVALID_COLOR_ERROR: string;
export interface LedFormSnapshot {
  ledOn: boolean;
  brightness: number;
  colorHex: string;
  hexInput: string;
  sleepOff: boolean;
}
export interface SleepLedRequest {
  on: boolean;
  brightness: number;
  color: string;
  suspendMode: "off" | "oem";
}
export function buildSleepLedRequest(input: {
  ledOn: boolean;
  brightness: number;
  hexInput: string;
  checked: boolean;
}): { ok: true; normalizedHexInput: string; request: SleepLedRequest } | { ok: false; error: string; normalizedHexInput: string };
export function sleepFormAfterSuccess(form: LedFormSnapshot, checked: boolean): LedFormSnapshot;
export function sleepFormAfterFailure(form: LedFormSnapshot, previousSleepOff: boolean): LedFormSnapshot;
