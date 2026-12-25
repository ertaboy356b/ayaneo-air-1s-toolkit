using System.Text.Json;

namespace AyaneoAir1SToolkit.Core;

public sealed class LedStateStore
{
    private const int SchemaVersion = 1;
    private readonly string _path;

    public string StatePath => _path;

    public LedStateStore() : this(DefaultStatePath())
    {
    }

    internal LedStateStore(string statePath)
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
        return Path.Combine(baseDir, "ayaneo-toolkit", "led-state.json");
    }

    public LedDesiredState? Load()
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
            if (!root.TryGetProperty("brightness", out var brightnessElement) ||
                brightnessElement.ValueKind != JsonValueKind.Number ||
                !brightnessElement.TryGetInt32(out var brightness) ||
                brightness is < 0 or > 255)
            {
                throw new InvalidDataException("invalid brightness in state file");
            }
            if (!root.TryGetProperty("color", out var colorElement) || colorElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("invalid color in state file");
            var red = ReadChannel(colorElement, "red");
            var green = ReadChannel(colorElement, "green");
            var blue = ReadChannel(colorElement, "blue");

            string? suspendMode = null;
            if (root.TryGetProperty("suspendMode", out var suspendElement) && suspendElement.ValueKind != JsonValueKind.Null)
            {
                if (suspendElement.ValueKind != JsonValueKind.String ||
                    !LedSuspendModes.TryParse(suspendElement.GetString(), out var parsedSuspend))
                {
                    throw new InvalidDataException("invalid suspendMode in state file");
                }
                suspendMode = parsedSuspend;
            }
            return new LedDesiredState(brightness, new LedColor(red, green, blue), suspendMode);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("malformed state file", ex);
        }
    }

    public void Save(LedDesiredState state)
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
            ["brightness"] = state.Brightness,
            ["color"] = new Dictionary<string, object?>
            {
                ["red"] = state.Color.Red,
                ["green"] = state.Color.Green,
                ["blue"] = state.Color.Blue,
            },
            ["suspendMode"] = state.SuspendMode,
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

    private static int ReadChannel(JsonElement color, string name)
    {
        if (!color.TryGetProperty(name, out var element) ||
            element.ValueKind != JsonValueKind.Number ||
            !element.TryGetInt32(out var value) ||
            value is < 0 or > 255)
        {
            throw new InvalidDataException($"invalid color.{name} in state file");
        }
        return value;
    }
}
