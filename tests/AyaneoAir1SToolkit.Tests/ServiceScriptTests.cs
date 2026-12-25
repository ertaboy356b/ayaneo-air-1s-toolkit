using System.Diagnostics;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class ServiceScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "contrib/uninstall-user-service.sh")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repo root with contrib/uninstall-user-service.sh not found");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunUninstall(
        string home,
        string cli,
        string? failOn = null,
        Dictionary<string, string>? extraEnv = null)
    {
        var script = Path.Combine(RepoRoot(), "contrib/uninstall-user-service.sh");
        var fakeBin = Path.Combine(home, "bin");
        Directory.CreateDirectory(fakeBin);
        var systemctl = Path.Combine(fakeBin, "systemctl");
        File.WriteAllText(systemctl, "#!/usr/bin/env bash\nexit 0\n");
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(systemctl, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var psi = new ProcessStartInfo("/bin/bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(script);
        psi.Environment["HOME"] = home;
        psi.Environment["AYANEO_TOOLKIT_CLI"] = cli;
        psi.Environment["PATH"] = fakeBin + ":" + Environment.GetEnvironmentVariable("PATH");
        psi.Environment["XDG_CONFIG_HOME"] = "";
        psi.Environment["AYANEO_TOOLKIT_XDG_CONFIG_HOME"] = "";
        psi.Environment["AYANEO_TOOLKIT_AUTOSTART_DIR"] = "";
        psi.Environment["AYANEO_TOOLKIT_NO_AUTOSTART"] = "";
        if (failOn is not null)
            psi.Environment["FAKE_CLI_FAIL_ON"] = failOn;
        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv)
                psi.Environment[key] = value;
        }

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout, stderr);
    }

    [Fact]
    public void UninstallScriptClearsMalformedStateBeforeRestoringHardwareAndReportsFailures()
    {
        var root = Path.Combine(Path.GetTempPath(), "ayaneo-script-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var configDir = Path.Combine(root, ".config/ayaneo-toolkit");
            Directory.CreateDirectory(configDir);
            File.WriteAllText(Path.Combine(configDir, "limit-state.json"), "{bad");
            File.WriteAllText(Path.Combine(configDir, "led-state.json"), "{bad");
            var log = Path.Combine(root, "cli.log");
            var cli = Path.Combine(root, "fake-cli");
            File.WriteAllText(cli, $$"""
                #!/usr/bin/env bash
                set -euo pipefail
                echo "$*" >> "{{log}}"
                if [[ -n "${FAKE_CLI_FAIL_ON:-}" && "$*" == "$FAKE_CLI_FAIL_ON" ]]; then
                  echo "simulated failure" >&2
                  exit 1
                fi
                cfg="$HOME/.config/ayaneo-toolkit"
                case "$*" in
                  "limit clear") rm -f "$cfg/limit-state.json" ;;
                  "led clear") rm -f "$cfg/led-state.json" ;;
                  "charge clear") rm -f "$cfg/state.json" ;;
                  "charge set auto")
                    if [[ -f "$cfg/limit-state.json" ]]; then
                      echo "managed-by-charging-limit" >&2
                      exit 2
                    fi
                    mkdir -p "$cfg"
                    printf '{"schemaVersion":1,"desiredChargeMode":"auto"}\n' > "$cfg/state.json"
                    ;;
                  "led set --off"|"led set --color 0 0 0")
                    if [[ -f "$cfg/led-state.json" && "$(cat "$cfg/led-state.json")" == "{bad"* ]]; then
                      echo "persistence-failed" >&2
                      exit 1
                    fi
                    mkdir -p "$cfg"
                    printf '{"schemaVersion":1,"brightness":0,"color":{"red":0,"green":0,"blue":0},"suspendMode":null}\n' > "$cfg/led-state.json"
                    ;;
                esac
                exit 0
                """);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var autostartDir = Path.Combine(root, ".config/autostart");
            Directory.CreateDirectory(autostartDir);
            var autostartDest = Path.Combine(autostartDir, "ayaneo-toolkit.desktop");
            File.WriteAllText(autostartDest, "[Desktop Entry]\nName=test\n");

            var (exit, _, stderr) = RunUninstall(root, cli);

            Assert.Equal(0, exit);
            Assert.Equal("", stderr);
            Assert.True(File.Exists(autostartDest)); // service-only uninstall leaves app autostart for uninstall-app.sh
            var calls = File.ReadAllLines(log);
            Assert.Equal(new[]
            {
                "limit disable",
                "limit clear",
                "led clear",
                "charge clear",
                "charge set auto",
                "led set --off",
                "led set --color 0 0 0",
                "charge clear",
                "led clear",
            }, calls);
            Assert.False(File.Exists(Path.Combine(configDir, "state.json")));
            Assert.False(File.Exists(Path.Combine(configDir, "led-state.json")));
            Assert.False(File.Exists(Path.Combine(configDir, "limit-state.json")));
            Assert.False(Directory.Exists(configDir)); // empty config dir removed

            var failLog = Path.Combine(root, "fail.log");
            var failingCli = Path.Combine(root, "failing-cli");
            File.WriteAllText(failingCli, $$"""
                #!/usr/bin/env bash
                echo "$*" >> "{{failLog}}"
                if [[ "$*" == "charge set auto" ]]; then
                  echo "simulated failure" >&2
                  exit 1
                fi
                exit 0
                """);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(failingCli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var (failExit, _, failStderr) = RunUninstall(root, failingCli, failOn: "charge set auto");

            Assert.NotEqual(0, failExit);
            Assert.Contains("warning: CLI command failed: charge set auto", failStderr);
            Assert.Contains("did not complete", failStderr);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
    [Fact]
    public void UninstallRemovesOnlyEmptyConfigDirAndHonorsXdgOverrides()
    {
        var root = Path.Combine(Path.GetTempPath(), "ayaneo-configdir-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var home = Path.Combine(root, "home");
            Directory.CreateDirectory(home);
            var fakeBin = Path.Combine(home, "bin");
            Directory.CreateDirectory(fakeBin);
            var systemctl = Path.Combine(fakeBin, "systemctl");
            File.WriteAllText(systemctl, "#!/usr/bin/env bash\nexit 0\n");
            var cli = Path.Combine(home, "fake-cli");
            File.WriteAllText(cli, "#!/usr/bin/env bash\nexit 0\n");
            if (OperatingSystem.IsLinux())
            {
                foreach (var path in new[] { systemctl, cli })
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            // Non-empty default config dir must be preserved (only rm dir if empty).
            var defaultConfigDir = Path.Combine(home, ".config/ayaneo-toolkit");
            Directory.CreateDirectory(defaultConfigDir);
            var keep = Path.Combine(defaultConfigDir, "keep.txt");
            File.WriteAllText(keep, "keep");
            var (keepExit, _, keepErr) = RunUninstall(home, cli);
            Assert.Equal(0, keepExit);
            Assert.Equal("", keepErr);
            Assert.True(Directory.Exists(defaultConfigDir));
            Assert.True(File.Exists(keep));

            // Custom XDG_CONFIG_HOME empty dir is removed only when empty.
            var xdg = Path.Combine(root, "custom-xdg");
            var xdgConfigDir = Path.Combine(xdg, "ayaneo-toolkit");
            Directory.CreateDirectory(xdgConfigDir);
            var (xdgExit, _, _) = RunUninstall(home, cli, extraEnv: new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = xdg });
            Assert.Equal(0, xdgExit);
            Assert.False(Directory.Exists(xdgConfigDir));
            Assert.True(Directory.Exists(defaultConfigDir)); // non-empty HOME dir untouched

            // AYANEO_TOOLKIT_XDG_CONFIG_HOME override takes precedence over XDG_CONFIG_HOME.
            var deckyXdg = Path.Combine(root, "decky-xdg");
            var deckyConfigDir = Path.Combine(deckyXdg, "ayaneo-toolkit");
            var otherXdg = Path.Combine(root, "other-xdg");
            var otherConfigDir = Path.Combine(otherXdg, "ayaneo-toolkit");
            Directory.CreateDirectory(deckyConfigDir);
            Directory.CreateDirectory(otherConfigDir);
            var (overrideExit, _, _) = RunUninstall(home, cli, extraEnv: new Dictionary<string, string>
            {
                ["XDG_CONFIG_HOME"] = otherXdg,
                ["AYANEO_TOOLKIT_XDG_CONFIG_HOME"] = deckyXdg,
            });
            Assert.Equal(0, overrideExit);
            Assert.False(Directory.Exists(deckyConfigDir));
            Assert.True(Directory.Exists(otherConfigDir));

            // Non-empty custom XDG dir is also preserved.
            File.WriteAllText(Path.Combine(otherConfigDir, "keep.txt"), "keep");
            var (preserveExit, _, _) = RunUninstall(home, cli, extraEnv: new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = otherXdg });
            Assert.Equal(0, preserveExit);
            Assert.True(Directory.Exists(otherConfigDir));
            Assert.True(File.Exists(Path.Combine(otherConfigDir, "keep.txt")));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void InstallUserServiceDirectInvocationFailsClosedOnMismatchedDmiWithoutWrites()
    {
        var root = Path.Combine(Path.GetTempPath(), "ayaneo-service-dmi-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var home = Path.Combine(root, "home");
            var fakeBin = Path.Combine(root, "bin");
            var dmiRoot = Path.Combine(root, "dmi");
            Directory.CreateDirectory(home);
            Directory.CreateDirectory(fakeBin);
            Directory.CreateDirectory(dmiRoot);
            File.WriteAllText(Path.Combine(dmiRoot, "sys_vendor"), "OTHER\n");
            File.WriteAllText(Path.Combine(dmiRoot, "product_name"), "OTHER\n");
            var systemctlLog = Path.Combine(root, "systemctl.log");
            var systemctl = Path.Combine(fakeBin, "systemctl");
            File.WriteAllText(systemctl, "#!/usr/bin/env bash\necho \"$*\" >> \"" + systemctlLog + "\"\nexit 0\n");
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(systemctl, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var cli = Path.Combine(home, "fake-cli");
            File.WriteAllText(cli, "#!/usr/bin/env bash\nexit 0\n");
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var psi = new ProcessStartInfo("/bin/bash")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(Path.Combine(RepoRoot(), "contrib/install-user-service.sh"));
            psi.Environment["HOME"] = home;
            psi.Environment["AYANEO_TOOLKIT_CLI"] = cli;
            psi.Environment["AYANEO_TOOLKIT_DMI_ROOT"] = dmiRoot;
            psi.Environment["PATH"] = fakeBin + ":" + Environment.GetEnvironmentVariable("PATH");
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            Assert.NotEqual(0, process.ExitCode);
            Assert.Contains("vendor='OTHER'", stderr);
            Assert.Contains("product='OTHER'", stderr);
            Assert.Equal("", stdout);
            Assert.False(Directory.Exists(Path.Combine(home, ".config/systemd")));
            Assert.False(File.Exists(systemctlLog));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
