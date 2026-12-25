using AyaneoAir1SToolkit.Core;

namespace AyaneoAir1SToolkit.Tests;

internal sealed class MultiplexedSimIo : ISysfsFileSystem
{
    public SimulatedChargeIo Charge { get; }
    public SimulatedLedIo Led { get; }

    public MultiplexedSimIo(TempSysfs fs)
    {
        Charge = new SimulatedChargeIo(fs);
        Led = new SimulatedLedIo(fs);
    }

    public void WriteAllText(string path, string contents)
    {
        if (path.Contains("/power_supply/", StringComparison.Ordinal))
            Charge.WriteAllText(path, contents);
        else if (path.Contains("/leds/", StringComparison.Ordinal))
            Led.WriteAllText(path, contents);
        else
            throw new InvalidOperationException($"unexpected sysfs write path: {path}");
    }
}

internal sealed class ToolkitHarness : IDisposable
{
    public TempSysfs Fs { get; } = new();
    public MultiplexedSimIo Io { get; }
    public ChargeStateStore ChargeStore { get; }
    public LedStateStore LedStore { get; }
    public LimitStateStore LimitStore { get; }
    public ChargeController Charge { get; }
    public LedController Led { get; }
    public LimitController Limit { get; }
    public DaemonRunner Daemon { get; }
    public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    public ToolkitHarness(TimeSpan? timeout = null, bool createAir1S = true)
    {
        if (createAir1S)
            Fs.CreateAir1S();
        Io = new MultiplexedSimIo(Fs);
        var configDir = Path.Combine(Fs.Root, "config/ayaneo-toolkit");
        var lockDir = Path.Combine(Fs.Root, "locks");
        Directory.CreateDirectory(lockDir);
        ChargeStore = new ChargeStateStore(Path.Combine(configDir, "state.json"));
        LedStore = new LedStateStore(Path.Combine(configDir, "led-state.json"));
        LimitStore = new LimitStateStore(Path.Combine(configDir, "limit-state.json"));
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(2);
        Charge = new ChargeController(
            new HardwareProbe(Fs.Root),
            Io,
            ChargeStore,
            effectiveTimeout,
            Path.Combine(lockDir, "charge.lock"),
            LimitStore);
        Led = new LedController(
            new HardwareProbe(Fs.Root),
            Io,
            LedStore,
            effectiveTimeout,
            Path.Combine(lockDir, "led.lock"));
        Limit = new LimitController(LimitStore);
        Daemon = new DaemonRunner(
            Charge,
            Led,
            LimitStore,
            () => Now,
            effectiveTimeout,
            Path.Combine(lockDir, "daemon.lock"));
    }

    public string LedDir => Path.Combine(Fs.Root, "class/leds/ayaneo:rgb:joystick_rings");
    public string DaemonLockPath => Path.Combine(Fs.Root, "locks/daemon.lock");
    public string ChargeText => File.ReadAllText(Fs.ChargeBehaviourPath);
    public string BrightnessText => File.ReadAllText(Path.Combine(LedDir, "brightness"));
    public string IntensityText => File.ReadAllText(Path.Combine(LedDir, "multi_intensity"));
    public string SuspendText => File.ReadAllText(Path.Combine(LedDir, "suspend_mode"));

    public void SetAc(bool online) => Fs.Write("class/power_supply/ACAD/online", online ? "1\n" : "0\n");

    public void SetCapacity(int? capacity)
    {
        var path = Path.Combine(Fs.Root, "class/power_supply/BAT0/capacity");
        if (capacity is null)
            File.Delete(path);
        else
            Fs.Write("class/power_supply/BAT0/capacity", capacity.Value + "\n");
    }

    public void SetCharge(string bracketed) => Fs.Write("class/power_supply/BAT0/charge_behaviour", bracketed);

    public void Dispose() => Fs.Dispose();
}
