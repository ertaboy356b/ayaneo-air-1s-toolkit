using System.Text.Json;

namespace AyaneoAir1SToolkit.Core;

public sealed class ChargeStateStore
{
    private const int SchemaVersion = 1;
    private readonly string _path;

    public string StatePath => _path;

    public ChargeStateStore() : this(DefaultStatePath())
    {
    }

    internal ChargeStateStore(string statePath)
    {
        if (string.IsNullOrWhiteSpace(statePath))
            throw new ArgumentException("state path must not be empty", nameof(statePath));
        _path = Path.GetFullPath(statePath);
    }

    public static string DefaultStatePath()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var baseDir = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseDir, "ayaneo-toolkit", "state.json");
    }

    public ChargeMode? Load()
    {
        if (Directory.Exists(_path))
            throw new IOException($"state path is a directory: {_path}");
        if (!File.Exists(_path))
            return null;

        var text = File.ReadAllText(_path);
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("state file root must be an object");
            if (!root.TryGetProperty("schemaVersion", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.Number ||
                !versionElement.TryGetInt32(out var version) ||
                version != SchemaVersion)
            {
                throw new InvalidDataException("unsupported state schemaVersion");
            }
            if (!root.TryGetProperty("desiredChargeMode", out var modeElement) ||
                modeElement.ValueKind != JsonValueKind.String ||
                !ChargeModes.TryParse(modeElement.GetString(), out var mode))
            {
                throw new InvalidDataException("invalid desiredChargeMode in state file");
            }
            return mode;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("malformed state file", ex);
        }
    }

    public void Save(ChargeMode mode)
    {
        if (Directory.Exists(_path))
            throw new IOException($"state path is a directory: {_path}");
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schemaVersion"] = SchemaVersion,
            ["desiredChargeMode"] = mode.ToSysfsToken(),
        });
        try
        {
            File.WriteAllText(temp, json + "\n");
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public void Clear()
    {
        if (Directory.Exists(_path))
            throw new IOException($"state path is a directory: {_path}");
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
