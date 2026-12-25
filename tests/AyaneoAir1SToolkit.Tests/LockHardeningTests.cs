using AyaneoAir1SToolkit.Core;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class LockHardeningTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "contrib/70-ayaneo-toolkit-tmpfiles.conf")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repo root not found");
    }

    [Fact]
    public void DefaultLockPathsUseHardenedRunDirectoryAndMissingDirectoryFailsClearly()
    {
        Assert.Equal("/run/ayaneo-toolkit/charge.lock", ChargeController.DefaultLockPath);
        Assert.Equal("/run/ayaneo-toolkit/led.lock", LedController.DefaultLockPath);
        Assert.Equal("/run/ayaneo-toolkit/daemon.lock", DaemonRunner.DefaultLockPath);

        var root = Path.Combine(Path.GetTempPath(), "ayaneo-lock-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var missingDir = Path.Combine(root, "missing");
            var lockPath = Path.Combine(missingDir, "charge.lock");
            var started = DateTime.UtcNow;
            var stream = ExclusiveFileLock.TryAcquire(lockPath, TimeSpan.FromSeconds(2), out var error);
            Assert.Null(stream);
            Assert.Contains("lock directory does not exist", error);
            Assert.False(Directory.Exists(missingDir));
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(1));

            var existingDir = Path.Combine(root, "existing");
            Directory.CreateDirectory(existingDir);
            var goodPath = Path.Combine(existingDir, "charge.lock");
            using var acquired = ExclusiveFileLock.TryAcquire(goodPath, TimeSpan.FromSeconds(1), out var goodError);
            Assert.NotNull(acquired);
            Assert.Null(goodError);
            if (OperatingSystem.IsLinux())
            {
                var mode = File.GetUnixFileMode(goodPath);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite, mode);
                Assert.Equal(UnixFileMode.None, mode & (UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute));
            }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TmpfilesTemplateCreatesHardenedSharedLockPaths()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "contrib/70-ayaneo-toolkit-tmpfiles.conf"));
        Assert.Contains("d /run/ayaneo-toolkit 0770 root wheel -", text);
        Assert.Contains("f /run/ayaneo-toolkit/charge.lock 0660 root wheel -", text);
        Assert.Contains("f /run/ayaneo-toolkit/led.lock 0660 root wheel -", text);
        Assert.Contains("f /run/ayaneo-toolkit/daemon.lock 0660 root wheel -", text);
    }
}
