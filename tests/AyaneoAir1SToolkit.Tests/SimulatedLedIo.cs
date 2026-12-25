using AyaneoAir1SToolkit.Core;

namespace AyaneoAir1SToolkit.Tests;

internal sealed class SimulatedLedIo : ISysfsFileSystem
{
    private readonly string _rootPrefix;
    private readonly string _brightnessPath;
    private readonly string _intensityPath;
    private readonly string _suspendPath;

    public bool UpdateOnWrite { get; set; } = true;
    public bool ThrowOnEveryWrite { get; set; }
    public Exception? NextWriteException { get; set; }
    public string? OverrideStoredTextOnce { get; set; }
    public ManualResetEventSlim? EnteredFirstWrite { get; set; }
    public ManualResetEventSlim? ReleaseFirstWrite { get; set; }
    public Dictionary<string, Exception> FailWritesByPathSuffix { get; } = new(StringComparer.Ordinal);
    public List<(string Path, string Contents)> Writes { get; } = [];

    public SimulatedLedIo(TempSysfs fs)
    {
        var root = Path.GetFullPath(fs.Root);
        _rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var ledDir = Path.Combine(root, "class/leds/ayaneo:rgb:joystick_rings");
        _brightnessPath = Path.Combine(ledDir, "brightness");
        _intensityPath = Path.Combine(ledDir, "multi_intensity");
        _suspendPath = Path.Combine(ledDir, "suspend_mode");
    }

    public void WriteAllText(string path, string contents)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(_rootPrefix, StringComparison.Ordinal))
            throw new InvalidOperationException($"refusing to write outside temp root: {full}");

        var writeIndex = Writes.Count;
        Writes.Add((full, contents));
        if (writeIndex == 0)
        {
            EnteredFirstWrite?.Set();
            ReleaseFirstWrite?.Wait(TimeSpan.FromSeconds(5));
        }

        if (ThrowOnEveryWrite)
            throw NextWriteException ?? new UnauthorizedAccessException("simulated LED write failure");
        if (NextWriteException is not null)
        {
            var exception = NextWriteException;
            NextWriteException = null;
            throw exception;
        }
        foreach (var pair in FailWritesByPathSuffix)
        {
            if (full.EndsWith(pair.Key, StringComparison.Ordinal))
                throw pair.Value;
        }

        if (!UpdateOnWrite)
            return;

        string stored;
        if (full == _brightnessPath)
        {
            if (!int.TryParse(contents.Trim(), out var brightness) || brightness < 0)
                throw new InvalidOperationException($"invalid brightness written: '{contents}'");
            var maxText = File.ReadAllText(Path.Combine(Path.GetDirectoryName(_brightnessPath)!, "max_brightness"));
            var max = int.Parse(maxText.Trim());
            if (brightness > max)
                throw new InvalidOperationException($"brightness {brightness} exceeds max {max}");
            stored = brightness + "\n";
        }
        else if (full == _intensityPath)
        {
            var words = contents.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length != 3 || words.Any(word => !int.TryParse(word, out var value) || value is < 0 or > 255))
                throw new InvalidOperationException($"invalid multi_intensity written: '{contents}'");
            stored = string.Join(" ", words) + "\n";
        }
        else if (full == _suspendPath)
        {
            if (!LedSuspendModes.TryParse(contents, out var token))
                throw new InvalidOperationException($"invalid suspend_mode written: '{contents}'");
            var existing = SysfsParsers.ParseSuspendMode(File.ReadAllText(_suspendPath));
            var advertised = existing?.Advertised ?? new[] { "oem", "keep", "off" };
            if (!advertised.Contains(token, StringComparer.Ordinal))
                throw new IOException("invalid argument", 22);
            var others = advertised.Where(value => value != token).ToList();
            stored = others.Count == 0 ? $"[{token}]\n" : $"[{token}] {string.Join(" ", others)}\n";
        }
        else
        {
            throw new InvalidOperationException($"unexpected LED write path: {full}");
        }

        if (OverrideStoredTextOnce is not null)
        {
            stored = OverrideStoredTextOnce;
            OverrideStoredTextOnce = null;
        }
        File.WriteAllText(full, stored);
    }
}
