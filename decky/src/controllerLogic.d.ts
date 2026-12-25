export const FOCUS_ORDER: readonly string[];
export const VISUAL_ONLY_CONTROLS: readonly string[];
export function nextFocusTarget(currentId: string, direction: string, enabledIds?: readonly string[]): string | null;
export function nextToggleValue(checked: boolean): boolean;
export function adjustSliderValue(value: number, direction: string | number, min?: number, max?: number, step?: number): number;
