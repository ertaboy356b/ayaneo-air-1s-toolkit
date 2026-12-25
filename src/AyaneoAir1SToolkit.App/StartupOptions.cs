namespace AyaneoAir1SToolkit.App;

/// <summary>
/// Command-line startup options for the Avalonia app. `--minimized` / `--tray`
/// starts in the tray without showing the main window when a tray is available.
/// </summary>
public sealed record StartupOptions(bool StartMinimized)
{
    public static StartupOptions Parse(IReadOnlyList<string>? args)
    {
        if (args is null)
            return new StartupOptions(false);
        var startMinimized = args.Any(arg =>
            string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase));
        return new StartupOptions(startMinimized);
    }

    /// <summary>
    /// Normal launch shows the window; `--minimized` hides it only when a tray is
    /// available, otherwise falls back to showing the main window.
    /// </summary>
    public bool ShouldShowMainWindow(bool trayAvailable) => !StartMinimized || !trayAvailable;
}
