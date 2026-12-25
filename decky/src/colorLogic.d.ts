export interface Rgb { r: number; g: number; b: number }
export interface Hsv { h: number; s: number; v: number }
export function clampChannel(value: number): number;
export function normalizeHex(value: unknown): string | null;
export function hexToRgb(value: unknown): Rgb | null;
export function rgbToHex(red: number, green: number, blue: number): string;
export function rgbToHsv(red: number, green: number, blue: number): Hsv;
export function hsvToRgb(hue: number, saturation: number, value: number): Rgb;
export function hexToHsv(value: unknown, fallbackHue?: number): Hsv | null;
export function hsvToHex(hue: number, saturation: number, value: number): string;
