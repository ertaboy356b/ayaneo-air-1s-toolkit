namespace AyaneoAir1SToolkit.Core;

internal static class ExclusiveFileLock
{
    private const UnixFileMode LockFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite |
                                             UnixFileMode.GroupRead | UnixFileMode.GroupWrite;

    public static FileStream? TryAcquire(string lockPath, TimeSpan timeout, out string? error)
    {
        error = null;
        var directory = Path.GetDirectoryName(lockPath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            error = $"lock directory does not exist: {directory} (install contrib/70-ayaneo-toolkit-tmpfiles.conf as /etc/tmpfiles.d/70-ayaneo-toolkit.conf and run systemd-tmpfiles --create)";
            return null;
        }
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                if (new FileInfo(lockPath).LinkTarget is not null)
                {
                    error = $"refusing symlink lock path: {lockPath}";
                    return null;
                }
                var options = new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                };
                if (OperatingSystem.IsLinux())
                    options.UnixCreateMode = LockFileMode;
                var stream = new FileStream(lockPath, options);
                if (OperatingSystem.IsLinux())
                {
                    try
                    {
                        File.SetUnixFileMode(lockPath, LockFileMode);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
                return stream;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= deadline)
                {
                    error = $"timed out after {timeout.TotalMilliseconds:0} ms waiting for lock '{lockPath}': {ex.Message}";
                    return null;
                }
                Thread.Sleep(20);
            }
        }
    }
}
