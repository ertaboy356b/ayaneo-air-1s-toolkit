using System.Text.Json;

namespace AyaneoAir1SToolkit.Core;

public class LimitStateStore
{
    private const int SchemaVersion = 1;
    private readonly string _path;

    public string StatePath => _path;

    public LimitStateStore() : this(DefaultStatePath())
    {
    }

    internal LimitStateStore(string statePath)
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
        return Path.Combine(baseDir, "ayaneo-toolkit", "limit-state.json");
    }

    public virtual ChargingLimitState? Load()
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
            if (!root.TryGetProperty("enabled", out var enabledElement) ||
                enabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new InvalidDataException("invalid enabled flag in state file");
            }
            if (!root.TryGetProperty("upperPercent", out var upperElement) ||
                upperElement.ValueKind != JsonValueKind.Number ||
                !upperElement.TryGetInt32(out var upper) ||
                !root.TryGetProperty("lowerPercent", out var lowerElement) ||
                lowerElement.ValueKind != JsonValueKind.Number ||
                !lowerElement.TryGetInt32(out var lower))
            {
                throw new InvalidDataException("invalid thresholds in state file");
            }
            var state = new ChargingLimitState(enabledElement.GetBoolean(), upper, lower);
            if (!ChargingLimitRules.Validate(state, out var validationError))
                throw new InvalidDataException(validationError);
            return state;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("malformed state file", ex);
        }
    }

    public virtual void Save(ChargingLimitState state)
    {
        if (!ChargingLimitRules.Validate(state, out var validationError))
            throw new InvalidDataException(validationError);
        if (Directory.Exists(_path))
            throw new IOException($"state path is a directory: {_path}");
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["schemaVersion"] = SchemaVersion,
            ["enabled"] = state.Enabled,
            ["upperPercent"] = state.UpperPercent,
            ["lowerPercent"] = state.LowerPercent,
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

    public virtual void Clear()
    {
        if (Directory.Exists(_path))
            throw new IOException($"state path is a directory: {_path}");
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
