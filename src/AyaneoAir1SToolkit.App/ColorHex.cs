using System.Globalization;

namespace AyaneoAir1SToolkit.App;

public static class ColorHex
{
    public static int ClampChannel(int value) => Math.Clamp(value, 0, 255);

    public static string Format(int red, int green, int blue) =>
        $"#{ClampChannel(red):X2}{ClampChannel(green):X2}{ClampChannel(blue):X2}";

    /// <summary>
    /// Accepts #RRGGBB / RRGGBB, or 8-digit #AARRGGBB / AARRGGBB with alpha ignored.
    /// </summary>
    public static bool TryParse(string? text, out int red, out int green, out int blue)
    {
        red = green = blue = 0;
        if (text is null)
            return false;
        var value = text.Trim();
        if (value.StartsWith('#'))
            value = value[1..];
        if (value.Length is not (6 or 8) || !value.All(Uri.IsHexDigit))
            return false;
        var offset = value.Length == 8 ? 2 : 0;
        red = int.Parse(value.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        green = int.Parse(value.AsSpan(offset + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        blue = int.Parse(value.AsSpan(offset + 4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return true;
    }
}

public sealed class LedColorSelection
{
    public int Red { get; private set; }
    public int Green { get; private set; }
    public int Blue { get; private set; }
    public string Hex => ColorHex.Format(Red, Green, Blue);
    public string? Error { get; private set; }

    public void SetColor(int red, int green, int blue)
    {
        Red = ColorHex.ClampChannel(red);
        Green = ColorHex.ClampChannel(green);
        Blue = ColorHex.ClampChannel(blue);
        Error = null;
    }

    public bool SetFromHex(string? text)
    {
        if (!ColorHex.TryParse(text, out var red, out var green, out var blue))
        {
            Error = "invalid-color: use #RRGGBB";
            return false;
        }
        SetColor(red, green, blue);
        return true;
    }

    public void ClearError() => Error = null;
}

internal static class ColorHsv
{
    public static (double Hue, double Saturation, double Value) FromRgb(int red, int green, int blue)
    {
        var r = ColorHex.ClampChannel(red) / 255.0;
        var g = ColorHex.ClampChannel(green) / 255.0;
        var b = ColorHex.ClampChannel(blue) / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        double hue = 0;
        if (delta > 0)
        {
            if (max == r)
                hue = 60 * (((g - b) / delta) % 6);
            else if (max == g)
                hue = 60 * (((b - r) / delta) + 2);
            else
                hue = 60 * (((r - g) / delta) + 4);
        }
        if (hue < 0)
            hue += 360;
        return (hue, max <= 0 ? 0 : delta / max, max);
    }

    public static (int Red, int Green, int Blue) ToRgb(double hue, double saturation, double value)
    {
        hue = ((hue % 360) + 360) % 360;
        saturation = Math.Clamp(saturation, 0, 1);
        value = Math.Clamp(value, 0, 1);
        var chroma = value * saturation;
        var x = chroma * (1 - Math.Abs((hue / 60 % 2) - 1));
        var m = value - chroma;
        double r, g, b;
        if (hue < 60) (r, g, b) = (chroma, x, 0);
        else if (hue < 120) (r, g, b) = (x, chroma, 0);
        else if (hue < 180) (r, g, b) = (0, chroma, x);
        else if (hue < 240) (r, g, b) = (0, x, chroma);
        else if (hue < 300) (r, g, b) = (x, 0, chroma);
        else (r, g, b) = (chroma, 0, x);
        return (
            (int)Math.Round((r + m) * 255),
            (int)Math.Round((g + m) * 255),
            (int)Math.Round((b + m) * 255));
    }
}
