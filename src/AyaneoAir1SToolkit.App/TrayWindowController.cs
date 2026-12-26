using Avalonia.Controls;

namespace AyaneoAir1SToolkit.App;

/// <summary>
/// Testable window-lifecycle policy for the tray icon: a genuine user close hides
/// to tray when available, Show restores/activates the window, Quit exits explicitly,
/// and OS/application shutdown requests never hide or cancel the close.
/// </summary>
public sealed class TrayWindowController
{
    private readonly Action _showAndActivate;
    private readonly Action _hide;
    private readonly Action _quit;

    public TrayWindowController(Action showAndActivate, Action hide, Action quit)
    {
        _showAndActivate = showAndActivate ?? throw new ArgumentNullException(nameof(showAndActivate));
        _hide = hide ?? throw new ArgumentNullException(nameof(hide));
        _quit = quit ?? throw new ArgumentNullException(nameof(quit));
    }

    public bool TrayAvailable { get; private set; }
    public bool IsQuitting { get; private set; }
    public bool IsShuttingDown { get; private set; }

    public void SetTrayAvailable(bool available) => TrayAvailable = available;

    /// <summary>
    /// Returns true only when a genuine user window close should be cancelled
    /// (hidden to tray). OS/application shutdown closes are never cancelled or hidden.
    /// </summary>
    public bool HandleWindowClosing(WindowCloseReason closeReason)
    {
        if (IsQuitting || IsShuttingDown)
            return false;

        if (closeReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown)
        {
            BeginShutdown();
            return false;
        }

        if (!TrayAvailable || closeReason != WindowCloseReason.WindowClosing)
            return false;

        _hide();
        return true;
    }

    /// <summary>Compatibility overload treating the close as a genuine user close.</summary>
    public bool HandleWindowClosing() => HandleWindowClosing(WindowCloseReason.WindowClosing);

    public void ShowFromTray()
    {
        if (!IsQuitting && !IsShuttingDown)
            _showAndActivate();
    }

    /// <summary>Explicit tray Quit: exits once; idempotent.</summary>
    public void Quit()
    {
        if (IsQuitting || IsShuttingDown)
            return;
        IsQuitting = true;
        _quit();
    }

    /// <summary>
    /// OS/session shutdown path: marks shutdown state, exits once and prevents further
    /// hide/show actions. Idempotent and safe to call from multiple shutdown triggers.
    /// </summary>
    public void BeginShutdown()
    {
        if (IsShuttingDown || IsQuitting)
            return;
        IsShuttingDown = true;
        IsQuitting = true;
        _quit();
    }
}
