using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class DaemonProbeTests
{
    private static string TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "ayaneo-daemon-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void MissingDirectoryIsUnknownNotRunning()
    {
        var root = TempDir();
        try
        {
            var missing = Path.Combine(root, "missing", "daemon.lock");
            var status = new DaemonProbe(missing).Detect();

            Assert.Equal(DaemonRunningState.Unknown, status.State);
            Assert.Null(status.Running);
            Assert.Equal("unknown", status.Status);
            Assert.Contains("lock directory unavailable", status.Error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FreeOrMissingLockFileIsNotRunning()
    {
        var root = TempDir();
        try
        {
            var lockPath = Path.Combine(root, "daemon.lock");
            var probe = new DaemonProbe(lockPath);

            var missingFile = probe.Detect();
            Assert.Equal(DaemonRunningState.NotRunning, missingFile.State);
            Assert.False(missingFile.Running);
            Assert.Equal("not-running", missingFile.Status);
            Assert.Null(missingFile.Error);

            File.WriteAllText(lockPath, "");
            var freeFile = probe.Detect();
            Assert.Equal(DaemonRunningState.NotRunning, freeFile.State);
            Assert.False(freeFile.Running);
            Assert.Null(freeFile.Error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void HeldExclusiveLockIsRunningAndReleasedLockIsNotRunning()
    {
        var root = TempDir();
        try
        {
            var lockPath = Path.Combine(root, "daemon.lock");
            var probe = new DaemonProbe(lockPath);
            using (var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var running = probe.Detect();
                Assert.Equal(DaemonRunningState.Running, running.State);
                Assert.True(running.Running);
                Assert.Equal("running", running.Status);
                Assert.Null(running.Error);
            }

            var released = probe.Detect();
            Assert.Equal(DaemonRunningState.NotRunning, released.State);
            Assert.False(released.Running);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SymlinkOrDirectoryLockPathIsUnknownMalformed()
    {
        var root = TempDir();
        try
        {
            var target = Path.Combine(root, "target");
            File.WriteAllText(target, "");
            var link = Path.Combine(root, "daemon.lock");
            File.CreateSymbolicLink(link, target);
            var symlinkStatus = new DaemonProbe(link).Detect();
            Assert.Equal(DaemonRunningState.Unknown, symlinkStatus.State);
            Assert.Null(symlinkStatus.Running);
            Assert.Contains("symlink", symlinkStatus.Error);

            var dirLock = Path.Combine(root, "dir-lock");
            Directory.CreateDirectory(dirLock);
            var dirStatus = new DaemonProbe(dirLock).Detect();
            Assert.Equal(DaemonRunningState.Unknown, dirStatus.State);
            Assert.Null(dirStatus.Running);
            Assert.Contains("not a regular file", dirStatus.Error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
