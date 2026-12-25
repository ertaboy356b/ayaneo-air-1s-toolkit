using System.Globalization;

namespace AyaneoAir1SToolkit.Core;

public static class SysfsParsers
{
    private static readonly HashSet<string> SuspendModes = new(StringComparer.Ordinal) { "oem", "keep", "off" };

    public static ChargeBehaviourInfo? ParseChargeBehaviour(string? text) =>
        TryParseBracketedList(text, out var advertised, out var current)
            ? new ChargeBehaviourInfo(advertised, current)
            : null;

    public static SuspendModeInfo? ParseSuspendMode(string? text)
    {
        if (!TryParseBracketedList(text, out var advertised, out var current))
            return null;
        if (!advertised.All(SuspendModes.Contains) || !SuspendModes.Contains(current))
            return null;
        return new SuspendModeInfo(advertised, current);
    }

    public static string[] ParseWords(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static int? ParseInt(string? text, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return null;
        return value >= min && value <= max ? value : null;
    }

    public static long? ParseLong(string? text, long min, long max)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (!long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return null;
        return value >= min && value <= max ? value : null;
    }

    public static int[]? ParseIntList(string? text, int min, int max)
    {
        var words = ParseWords(text);
        if (words.Length == 0)
            return null;
        var values = new int[words.Length];
        for (var i = 0; i < words.Length; i++)
        {
            if (!int.TryParse(words[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                return null;
            if (value < min || value > max)
                return null;
            values[i] = value;
        }
        return values;
    }

    public static bool? ParseBoolFlag(string? text) => text?.Trim() switch
    {
        "1" => true,
        "0" => false,
        _ => null,
    };

    private static bool TryParseBracketedList(string? text, out List<string> advertised, out string current)
    {
        advertised = [];
        current = "";
        var words = ParseWords(text);
        if (words.Length == 0)
            return false;

        var foundCurrent = false;
        foreach (var word in words)
        {
            if (word.StartsWith('[') || word.EndsWith(']'))
            {
                if (foundCurrent || !word.StartsWith('[') || !word.EndsWith(']') || word.Length <= 2)
                    return false;
                var value = word[1..^1];
                if (advertised.Contains(value, StringComparer.Ordinal))
                    return false;
                advertised.Add(value);
                current = value;
                foundCurrent = true;
            }
            else
            {
                if (advertised.Contains(word, StringComparer.Ordinal))
                    return false;
                advertised.Add(word);
            }
        }

        return foundCurrent;
    }
}
