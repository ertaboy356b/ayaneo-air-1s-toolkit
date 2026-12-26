namespace AyaneoAir1SToolkit.App;

/// <summary>
/// Thread-safe one-shot shutdown state used by the desktop app and its shutdown tests.
/// Triggers shutdown at most once, runs cleanup (stop polling/dispose tray) at most once,
/// and records whether the Exit handler has run (idempotent exit cleanup).
/// </summary>
public sealed class AppShutdownState
{
    private int _shutdownRequested;
    private int _cleanupRan;
    private int _exitHandled;

    public bool IsShutdownRequested => Volatile.Read(ref _shutdownRequested) != 0;
    public bool IsCleanupComplete => Volatile.Read(ref _cleanupRan) != 0;
    public bool IsExitHandled => Volatile.Read(ref _exitHandled) != 0;

    /// <summary>Returns true only for the first shutdown request.</summary>
    public bool RequestShutdown() => Interlocked.Exchange(ref _shutdownRequested, 1) == 0;

    /// <summary>Runs cleanup exactly once; returns true when this call performed it.</summary>
    public bool TryCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        if (Interlocked.Exchange(ref _cleanupRan, 1) != 0)
            return false;
        cleanup();
        return true;
    }

    /// <summary>Marks the Exit handler as run exactly once; returns true for the first call.</summary>
    public bool MarkExitHandled() => Interlocked.Exchange(ref _exitHandled, 1) == 0;
}
