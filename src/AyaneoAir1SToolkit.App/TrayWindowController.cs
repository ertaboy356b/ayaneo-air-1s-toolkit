namespace AyaneoAir1SToolkit.App;

/// <summary>
/// Testable window-lifecycle policy for the tray icon: close hides to tray when
/// available, Show restores/activates the window, and Quit exits explicitly.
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

    public void SetTrayAvailable(bool available) => TrayAvailable = available;

    /// <summary>Returns true when the close should be cancelled (hidden to tray).</summary>
    public bool HandleWindowClosing()
    {
        if (!TrayAvailable || IsQuitting)
            return false;
        _hide();
        return true;
    }

    public void ShowFromTray()
    {
        if (!IsQuitting)
            _showAndActivate();
    }

    public void Quit()
    {
        if (IsQuitting)
            return;
        IsQuitting = true;
        _quit();
    }
}
