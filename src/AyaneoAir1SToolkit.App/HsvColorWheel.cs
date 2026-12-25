using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AyaneoAir1SToolkit.App;

/// <summary>
/// Compact color wheel: outer hue ring + inner saturation/value square.
/// </summary>
public sealed class HsvColorWheel : Control
{
    private enum DragMode { None, Hue, SaturationValue }

    private double _hue;
    private double _saturation;
    private double _value;
    private double _renderedHue = double.NaN;
    private int _renderedSize;
    private WriteableBitmap? _bitmap;
    private DragMode _drag;

    public event EventHandler<Color>? ColorChanged;

    public HsvColorWheel()
    {
        Width = 128;
        Height = 128;
        ToolTip.SetTip(this, "Click the hue ring and the inner square to pick a color");
    }

    public void SetColor(Color color)
    {
        var (hue, saturation, value) = ColorHsv.FromRgb(color.R, color.G, color.B);
        _hue = hue;
        _saturation = saturation;
        _value = value;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = (int)Math.Round(Math.Min(Bounds.Width, Bounds.Height));
        if (size <= 2)
            return;
        var bitmap = EnsureBitmap(size);
        context.DrawImage(bitmap, new Rect(0, 0, size, size), new Rect(Bounds.Size));

        var (center, radius, inner, half) = Geometry(size);
        var svPoint = new Point(
            center.X + (2 * _saturation - 1) * half,
            center.Y + (2 * (1 - _value) - 1) * half);
        context.DrawEllipse(null, new Pen(Brushes.Black, 2), svPoint, 4.5, 4.5);
        context.DrawEllipse(null, new Pen(Brushes.White, 1.5), svPoint, 4.5, 4.5);

        var angle = _hue * Math.PI / 180;
        var ringRadius = (radius + inner) / 2;
        var huePoint = new Point(center.X + Math.Cos(angle) * ringRadius, center.Y + Math.Sin(angle) * ringRadius);
        context.DrawEllipse(null, new Pen(Brushes.Black, 2.5), huePoint, 5, 5);
        context.DrawEllipse(null, new Pen(Brushes.White, 1.5), huePoint, 5, 5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var (center, radius, inner, half) = Geometry(CurrentSize());
        var point = e.GetPosition(this);
        var dx = point.X - center.X;
        var dy = point.Y - center.Y;
        if (Math.Abs(dx) <= half && Math.Abs(dy) <= half)
        {
            _drag = DragMode.SaturationValue;
            UpdateSaturationValue(point, center, half);
        }
        else
        {
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < inner - 2 || distance > radius + 2)
                return;
            _drag = DragMode.Hue;
            UpdateHue(point, center);
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == DragMode.None)
            return;
        var (center, _, _, half) = Geometry(CurrentSize());
        var point = e.GetPosition(this);
        if (_drag == DragMode.SaturationValue)
            UpdateSaturationValue(point, center, half);
        else
            UpdateHue(point, center);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag != DragMode.None)
        {
            _drag = DragMode.None;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private int CurrentSize() => (int)Math.Round(Math.Min(Bounds.Width, Bounds.Height));

    private static (Point Center, double Radius, double Inner, double Half) Geometry(int size)
    {
        var center = new Point(size / 2.0, size / 2.0);
        var radius = size / 2.0 - 2;
        var inner = radius * 0.70;
        var half = radius * 0.46;
        return (center, radius, inner, half);
    }

    private void UpdateHue(Point point, Point center)
    {
        var angle = Math.Atan2(point.Y - center.Y, point.X - center.X) * 180 / Math.PI;
        _hue = (angle + 360) % 360;
        InvalidateVisual();
        RaiseColorChanged();
    }

    private void UpdateSaturationValue(Point point, Point center, double half)
    {
        _saturation = Math.Clamp((point.X - center.X + half) / (2 * half), 0, 1);
        _value = Math.Clamp(1 - (point.Y - center.Y + half) / (2 * half), 0, 1);
        InvalidateVisual();
        RaiseColorChanged();
    }

    private void RaiseColorChanged()
    {
        var (red, green, blue) = ColorHsv.ToRgb(_hue, _saturation, _value);
        ColorChanged?.Invoke(this, Color.FromRgb((byte)red, (byte)green, (byte)blue));
    }

    private WriteableBitmap EnsureBitmap(int size)
    {
        if (_bitmap is not null && _renderedSize == size && Math.Abs(_renderedHue - _hue) < 0.01)
            return _bitmap;
        _bitmap?.Dispose();
        _bitmap = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        _renderedSize = size;
        _renderedHue = _hue;
        var (center, radius, inner, half) = Geometry(size);
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = x + 0.5 - center.X;
                var dy = y + 0.5 - center.Y;
                byte alpha = 0, red = 0, green = 0, blue = 0;
                if (Math.Abs(dx) <= half && Math.Abs(dy) <= half)
                {
                    var saturation = (dx + half) / (2 * half);
                    var value = 1 - (dy + half) / (2 * half);
                    var (r, g, b) = ColorHsv.ToRgb(_hue, saturation, value);
                    (red, green, blue, alpha) = ((byte)r, (byte)g, (byte)b, (byte)255);
                }
                else
                {
                    var distance = Math.Sqrt(dx * dx + dy * dy);
                    if (distance >= inner && distance <= radius)
                    {
                        var hue = (Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360;
                        var (r, g, b) = ColorHsv.ToRgb(hue, 1, 1);
                        (red, green, blue, alpha) = ((byte)r, (byte)g, (byte)b, (byte)255);
                    }
                }
                var index = (y * size + x) * 4;
                pixels[index] = blue;
                pixels[index + 1] = green;
                pixels[index + 2] = red;
                pixels[index + 3] = alpha;
            }
        }
        using var framebuffer = _bitmap.Lock();
        Marshal.Copy(pixels, 0, framebuffer.Address, pixels.Length);
        return _bitmap;
    }
}
