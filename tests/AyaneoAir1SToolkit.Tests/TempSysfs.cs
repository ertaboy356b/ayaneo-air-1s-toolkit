namespace AyaneoAir1SToolkit.Tests;

internal sealed class TempSysfs : IDisposable
{
    public string Root { get; }

    public string ChargeBehaviourPath => Path.Combine(Root, "class/power_supply/BAT0/charge_behaviour");

    public TempSysfs()
    {
        Root = Path.Combine(Path.GetTempPath(), "ayaneo-toolkit-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public void Write(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(Root, relativePath.TrimStart('/')));
        var prefix = Root.EndsWith(Path.DirectorySeparatorChar) ? Root : Root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidOperationException($"refusing to write outside temp root: {path}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void CreateAir1S()
    {
        Write("class/dmi/id/product_name", "AIR 1S\n");
        Write("class/dmi/id/sys_vendor", "AYANEO\n");
        Write("class/dmi/id/product_family", "AYANEO\n");
        Write("class/dmi/id/board_name", "AIR 1S\n");
        Write("class/power_supply/BAT0/charge_behaviour", "[auto] inhibit-charge\n");
        Write("class/power_supply/BAT0/capacity", "97\n");
        Write("class/power_supply/BAT0/status", "Charging\n");
        Write("class/power_supply/BAT0/energy_now", "35989000\n");
        Write("class/power_supply/BAT0/energy_full", "37110000\n");
        Write("class/power_supply/BAT0/power_now", "0\n");
        Write("class/power_supply/ACAD/online", "1\n");
        Write("class/leds/ayaneo:rgb:joystick_rings/brightness", "0\n");
        Write("class/leds/ayaneo:rgb:joystick_rings/max_brightness", "255\n");
        Write("class/leds/ayaneo:rgb:joystick_rings/multi_index", "red green blue\n");
        Write("class/leds/ayaneo:rgb:joystick_rings/multi_intensity", "0 0 0\n");
        Write("class/leds/ayaneo:rgb:joystick_rings/multi_max_intensity", "255 255 255\n");
        Write("class/leds/ayaneo:rgb:joystick_rings/suspend_mode", "[oem] keep off\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }
}
