using AyaneoAir1SToolkit.Core;

namespace AyaneoAir1SToolkit.Tests;

internal sealed class SimulatedChargeIo : ISysfsFileSystem
{
    private readonly string _rootPrefix;
    private readonly string _chargePath;

    public bool UpdateOnWrite { get; set; } = true;
    public bool ThrowOnEveryWrite { get; set; }
    public Exception? NextWriteException { get; set; }
    public string? OverrideStoredTextOnce { get; set; }
    public ManualResetEventSlim? EnteredFirstWrite { get; set; }
    public ManualResetEventSlim? ReleaseFirstWrite { get; set; }
    public List<(string Path, string Contents)> Writes { get; } = [];

    public SimulatedChargeIo(TempSysfs fs)
    {
        var root = Path.GetFullPath(fs.Root);
        _rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        _chargePath = Path.GetFullPath(fs.ChargeBehaviourPath);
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
            throw NextWriteException ?? new UnauthorizedAccessException("simulated write failure");
        if (NextWriteException is not null)
        {
            var exception = NextWriteException;
            NextWriteException = null;
            throw exception;
        }

        if (full != _chargePath)
            throw new InvalidOperationException($"unexpected write path: {full}");
        if (!UpdateOnWrite)
            return;

        if (!ChargeModes.TryParse(contents, out var mode))
            throw new InvalidOperationException($"invalid charge token written: '{contents}'");

        var existing = File.Exists(_chargePath) ? File.ReadAllText(_chargePath) : "[auto] inhibit-charge\n";
        var parsed = SysfsParsers.ParseChargeBehaviour(existing);
        var advertised = parsed?.Advertised ?? new[] { "auto", "inhibit-charge" };
        var current = mode.ToSysfsToken();
        var others = advertised.Where(v => v != current).ToList();
        var line = others.Count == 0 ? $"[{current}]\n" : $"[{current}] {string.Join(" ", others)}\n";
        if (OverrideStoredTextOnce is not null)
        {
            line = OverrideStoredTextOnce;
            OverrideStoredTextOnce = null;
        }
        File.WriteAllText(_chargePath, line);
    }
}
