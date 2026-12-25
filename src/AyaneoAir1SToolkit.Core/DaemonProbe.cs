namespace AyaneoAir1SToolkit.Core;

public enum DaemonRunningState
{
    Running,
    NotRunning,
    Unknown,
}

/// <summary>
/// Read-only daemon presence probe using the same exclusive lock the background
/// daemon holds for its lifetime (/run/ayaneo-toolkit/daemon.lock). Never creates
/// or modifies files.
/// </summary>
public sealed record DaemonStatus(DaemonRunningState State, string? Error = null)
{
    public bool? Running => State switch
    {
        DaemonRunningState.Running => true,
        DaemonRunningState.NotRunning => false,
        _ => null,
    };

    public string Status => State switch
    {
        DaemonRunningState.Running => "running",
        DaemonRunningState.NotRunning => "not-running",
        _ => "unknown",
    };

    public static DaemonStatus RunningStatus { get; } = new(DaemonRunningState.Running);
    public static DaemonStatus NotRunningStatus { get; } = new(DaemonRunningState.NotRunning);
    public static DaemonStatus Unknown(string? error = null) => new(DaemonRunningState.Unknown, error);
}

public sealed class DaemonProbe
{
    public const string DefaultLockPath = "/run/ayaneo-toolkit/daemon.lock";
    internal string LockPath { get; }

    public DaemonProbe() : this(DefaultLockPath)
    {
    }

    internal DaemonProbe(string lockPath)
    {
        if (string.IsNullOrWhiteSpace(lockPath))
            throw new ArgumentException("lock path must not be empty", nameof(lockPath));
        LockPath = Path.GetFullPath(lockPath);
    }

    public DaemonStatus Detect()
    {
        var directory = Path.GetDirectoryName(LockPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            return DaemonStatus.Unknown($"lock directory unavailable: {directory}");

        try
        {
            if (Directory.Exists(LockPath))
                return DaemonStatus.Unknown($"lock path is not a regular file: {LockPath}");
            if (File.Exists(LockPath) && new FileInfo(LockPath).LinkTarget is not null)
                return DaemonStatus.Unknown($"refusing symlink lock path: {LockPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return DaemonStatus.Unknown($"failed to inspect daemon lock: {ex.Message}");
        }

        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
            };
            using var probeStream = new FileStream(LockPath, options);
            return DaemonStatus.NotRunningStatus;
        }
        catch (FileNotFoundException)
        {
            // Lock directory exists but no lock file: no daemon has created/held it.
            return DaemonStatus.NotRunningStatus;
        }
        catch (DirectoryNotFoundException ex)
        {
            return DaemonStatus.Unknown($"lock directory unavailable: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            return DaemonStatus.Unknown($"daemon lock permission unavailable: {ex.Message}");
        }
        catch (IOException ex)
        {
            if (IsLockHeld(ex))
                return DaemonStatus.RunningStatus;
            return DaemonStatus.Unknown($"failed to probe daemon lock: {ex.Message}");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return DaemonStatus.Unknown($"failed to probe daemon lock: {ex.Message}");
        }
    }

    private static bool IsLockHeld(IOException ex)
    {
        var low = ex.HResult & 0xFFFF;
        if (low is 11 or 32 or 35)
            return true;
        return ex.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("resource temporarily unavailable", StringComparison.OrdinalIgnoreCase);
    }
}
