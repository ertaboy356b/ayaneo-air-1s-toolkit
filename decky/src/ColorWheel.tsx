import { useEffect, useRef, useState } from "react";
import { hexToHsv, hsvToHex, hsvToRgb } from "./colorLogic.js";
import type { Hsv } from "./colorLogic.js";

type DragMode = "hue" | "sv" | null;

interface ColorWheelProps {
  color: string;
  disabled?: boolean;
  onChange: (hex: string) => void;
  size?: number;
}

const geometry = (size: number) => {
  const center = size / 2;
  const radius = size / 2 - 2;
  return { center, radius, inner: radius * 0.70, half: radius * 0.46 };
};

const initialHsv = (color: string): Hsv => hexToHsv(color) ?? { h: 0, s: 0, v: 0 };

// Visual-only color wheel for pointer/touch and synced preview. It is intentionally
// NOT Focusable and has no tabIndex/controller handlers so Steam GamepadUI traversal
// skips the wheel; HEX TextField is the primary controller RGB control.
export const ColorWheel = ({ color, disabled = false, onChange, size = 128 }: ColorWheelProps) => {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const dragRef = useRef<DragMode>(null);
  const hsvRef = useRef<Hsv>(initialHsv(color));
  const [hsv, setHsv] = useState<Hsv>(hsvRef.current);

  useEffect(() => {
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

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const draw = () => {
      try {
        const dpr = Math.max(1, Math.min(3, window.devicePixelRatio || 1));
        const pixelSize = Math.max(1, Math.round(size * dpr));
        if (canvas.width !== pixelSize) canvas.width = pixelSize;
        if (canvas.height !== pixelSize) canvas.height = pixelSize;
        const context = canvas.getContext("2d");
        if (!context) return;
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
            } else {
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
      } catch {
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

  const apply = (next: Hsv) => {
    const clamped: Hsv = { h: ((next.h % 360) + 360) % 360, s: Math.max(0, Math.min(1, next.s)), v: Math.max(0, Math.min(1, next.v)) };
    hsvRef.current = clamped;
    setHsv(clamped);
    onChange(hsvToHex(clamped.h, clamped.s, clamped.v));
  };

  const updateFromPointer = (mode: Exclude<DragMode, null>, clientX: number, clientY: number, rect: DOMRect) => {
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
    } else {
      const angle = Math.atan2(dy, dx) * 180 / Math.PI;
      apply({ h: (angle + 360) % 360, s: current.s, v: current.v });
    }
  };

  const hitMode = (clientX: number, clientY: number, rect: DOMRect): DragMode => {
    const { center, radius, inner, half } = geometry(size);
    const dx = clientX - rect.left - center;
    const dy = clientY - rect.top - center;
    if (Math.abs(dx) <= half && Math.abs(dy) <= half) return "sv";
    const distance = Math.sqrt(dx * dx + dy * dy);
    return distance >= inner - 3 && distance <= radius + 3 ? "hue" : null;
  };

  const onPointerDown = (event: React.PointerEvent<HTMLCanvasElement>) => {
    if (disabled) return;
    const rect = event.currentTarget.getBoundingClientRect();
    const mode = hitMode(event.clientX, event.clientY, rect);
    if (!mode) return;
    dragRef.current = mode;
    event.currentTarget.setPointerCapture(event.pointerId);
    updateFromPointer(mode, event.clientX, event.clientY, rect);
    event.preventDefault();
  };

  const onPointerMove = (event: React.PointerEvent<HTMLCanvasElement>) => {
    const mode = dragRef.current;
    if (disabled || !mode) return;
    updateFromPointer(mode, event.clientX, event.clientY, event.currentTarget.getBoundingClientRect());
    event.preventDefault();
  };

  const endDrag = (event: React.PointerEvent<HTMLCanvasElement>) => {
    if (dragRef.current) {
      dragRef.current = null;
      if (event.currentTarget.hasPointerCapture(event.pointerId)) {
        event.currentTarget.releasePointerCapture(event.pointerId);
      }
    }
  };

  return (
    <div className={`aytk-wheel-wrap${disabled ? " aytk-wheel-disabled" : ""}`} aria-disabled={disabled}>
      <canvas
        ref={canvasRef}
        className="aytk-wheel"
        width={size}
        height={size}
        style={{
          display: "block",
          width: `${size}px`,
          height: `${size}px`,
          minWidth: `${size}px`,
          minHeight: `${size}px`,
          flex: "0 0 auto",
          opacity: disabled ? 0.45 : 1,
        }}
        role="img"
        aria-label={`Color wheel, current color ${color}. Pointer or touch only; use the HEX field with controller.`}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={endDrag}
        onPointerCancel={endDrag}
      />
    </div>
  );
};
