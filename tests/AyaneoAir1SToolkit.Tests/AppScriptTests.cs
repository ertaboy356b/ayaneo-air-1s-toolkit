using System.Diagnostics;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class AppScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "contrib/install-app.sh")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repo root not found");
    }

    private static void MakeExecutable(string path)
    {
        if (OperatingSystem.IsLinux())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static (int ExitCode, string Stdout, string Stderr) RunBash(
        string script,
        IEnumerable<string> args,
        string home,
        string fakeBin,
        Dictionary<string, string>? extraEnv = null)
    {
        var psi = new ProcessStartInfo("/bin/bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(script);
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        psi.Environment["HOME"] = home;
        psi.Environment["PATH"] = fakeBin + ":" + Environment.GetEnvironmentVariable("PATH");
        psi.Environment["XDG_CONFIG_HOME"] = "";
        psi.Environment["AYANEO_TOOLKIT_XDG_CONFIG_HOME"] = "";
        psi.Environment["AYANEO_TOOLKIT_AUTOSTART_DIR"] = "";
        psi.Environment["AYANEO_TOOLKIT_NO_AUTOSTART"] = "";
        if (extraEnv is null || !extraEnv.ContainsKey("AYANEO_TOOLKIT_DMI_ROOT"))
        {
            var dmiRoot = Path.Combine(Path.GetDirectoryName(home)!, "dmi-valid");
            Directory.CreateDirectory(dmiRoot);
            File.WriteAllText(Path.Combine(dmiRoot, "sys_vendor"), "AYANEO\n");
            File.WriteAllText(Path.Combine(dmiRoot, "product_name"), "AIR 1S\n");
            psi.Environment["AYANEO_TOOLKIT_DMI_ROOT"] = dmiRoot;
        }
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
    public void AppScriptsInstallFullPublishDirsAndUninstallRemovesLaunchersAndState()
    {
        var root = Path.Combine(Path.GetTempPath(), "ayaneo-app-script-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // Include spaces and characters that catch desktop Exec quoting/escaping and sed replacement bugs.
            var home = Path.Combine(root, "home with & | % space");
            var src = Path.Combine(root, "src");
            var cliSrc = Path.Combine(src, "cli");
            var appSrc = Path.Combine(src, "app");
            var fakeBin = Path.Combine(root, "bin");
            Directory.CreateDirectory(home);
            Directory.CreateDirectory(cliSrc);
            Directory.CreateDirectory(appSrc);
            Directory.CreateDirectory(fakeBin);
            var log = Path.Combine(root, "cli.log");
            var configDir = Path.Combine(home, ".config/ayaneo-toolkit");
            Directory.CreateDirectory(configDir);
            File.WriteAllText(Path.Combine(configDir, "limit-state.json"), "{bad");
            File.WriteAllText(Path.Combine(configDir, "led-state.json"), "{bad");

            var systemctlLog = Path.Combine(root, "systemctl.log");
            var systemctl = Path.Combine(fakeBin, "systemctl");
            File.WriteAllText(systemctl, "#!/usr/bin/env bash\necho \"$*\" >> \"" + systemctlLog + "\"\nexit 0\n");
            MakeExecutable(systemctl);

            var fakeCli = Path.Combine(cliSrc, "ayaneo-toolkit");
            File.WriteAllText(fakeCli, $$"""
                #!/usr/bin/env bash
                set -euo pipefail
                self="$(readlink -f "${BASH_SOURCE[0]}")"
                self_dir="$(cd -- "$(dirname -- "$self")" && pwd)"
                [[ -f "$self_dir/ayaneo-toolkit.dll" ]] || { echo "missing CLI sibling runtime" >&2; exit 1; }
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
            MakeExecutable(fakeCli);
            File.WriteAllText(Path.Combine(cliSrc, "ayaneo-toolkit.dll"), "fake CLI runtime");
            File.WriteAllText(Path.Combine(cliSrc, "ayaneo-toolkit.runtimeconfig.json"), "{}");

            var fakeApp = Path.Combine(appSrc, "AyaneoAir1SToolkit.App");
            File.WriteAllText(fakeApp, """
                #!/usr/bin/env bash
                set -euo pipefail
                self="$(readlink -f "${BASH_SOURCE[0]}")"
                self_dir="$(cd -- "$(dirname -- "$self")" && pwd)"
                [[ -f "$self_dir/Avalonia.Base.dll" ]] || { echo "missing app sibling runtime" >&2; exit 1; }
                echo "fake app ok"
                """);
            MakeExecutable(fakeApp);
            File.WriteAllText(Path.Combine(appSrc, "Avalonia.Base.dll"), "fake Avalonia runtime");
            File.WriteAllText(Path.Combine(appSrc, "AyaneoAir1SToolkit.App.runtimeconfig.json"), "{}");

            var contrib = Path.Combine(RepoRoot(), "contrib");
            var (installExit, installOut, installErr) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin);
            Assert.Equal(0, installExit);
            Assert.Equal("", installErr);
            Assert.Contains("sudo install -m 644", installOut);
            Assert.Contains("70-ayaneo-toolkit-tmpfiles.conf", installOut);
            Assert.Contains("/etc/tmpfiles.d/70-ayaneo-toolkit.conf", installOut);
            Assert.Contains("systemd-tmpfiles --create", installOut);
            Assert.Contains("70-ayaneo-toolkit.rules", installOut);
            Assert.Contains("70-ayaneo-toolkit-led.rules", installOut);
            Assert.Contains("suspend_mode", installOut);
            Assert.Contains("permission-denied", installOut);
            Assert.Contains("Bypass Charging UI", installOut);
            Assert.Contains("Charge Limit OFF", installOut);
            Assert.Contains("lower-SoC", installOut);
            Assert.Contains("Installed CLI launcher", installOut);
            Assert.Contains("Installed app launcher", installOut);
            var cliDest = Path.Combine(home, ".local/bin/ayaneo-toolkit");
            var appDest = Path.Combine(home, ".local/bin/ayaneo-air1s-toolkit");
            var cliLibDir = Path.Combine(home, ".local/lib/ayaneo-toolkit");
            var appLibDir = Path.Combine(home, ".local/lib/ayaneo-air1s-toolkit");
            var appInstalledBinary = Path.Combine(appLibDir, "AyaneoAir1SToolkit.App");
            var desktopDest = Path.Combine(home, ".local/share/applications/ayaneo-toolkit.desktop");
            var autostartDir = Path.Combine(home, ".config/autostart");
            var autostartDest = Path.Combine(autostartDir, "ayaneo-toolkit.desktop");
            Assert.True(File.Exists(cliDest));
            Assert.True(File.Exists(appDest));
            Assert.True(File.Exists(desktopDest));
            Assert.True(Directory.Exists(cliLibDir));
            Assert.True(Directory.Exists(appLibDir));
            Assert.True(File.Exists(Path.Combine(cliLibDir, "ayaneo-toolkit")));
            Assert.True(File.Exists(Path.Combine(cliLibDir, "ayaneo-toolkit.dll")));
            Assert.True(File.Exists(Path.Combine(cliLibDir, "ayaneo-toolkit.runtimeconfig.json")));
            Assert.True(File.Exists(appInstalledBinary));
            Assert.True(File.Exists(Path.Combine(appLibDir, "Avalonia.Base.dll")));
            Assert.True(File.Exists(Path.Combine(appLibDir, "AyaneoAir1SToolkit.App.runtimeconfig.json")));
            Assert.Equal(Path.Combine(cliLibDir, "ayaneo-toolkit"), File.ResolveLinkTarget(cliDest, true)!.FullName);
            Assert.Equal(appInstalledBinary, File.ResolveLinkTarget(appDest, true)!.FullName);

            // Desktop Exec is quoted/escaped for spaces and % field codes.
            var desktop = File.ReadAllText(desktopDest);
            var expectedExec = $"Exec=\"{appInstalledBinary.Replace("%", "%%")}\"";
            Assert.Contains(expectedExec, desktop);

            // Autostart entry starts minimized in tray with quoted/escaped Exec and expected flags.
            Assert.True(File.Exists(autostartDest));
            var autostart = File.ReadAllText(autostartDest);
            Assert.Contains("Type=Application", autostart);
            Assert.Contains("Name=Ayaneo Air 1S Toolkit", autostart);
            Assert.Contains(expectedExec + " --minimized", autostart);
            Assert.Contains("Terminal=false", autostart);
            Assert.Contains("X-GNOME-Autostart-enabled=true", autostart);
            Assert.Contains("Hidden=false", autostart);
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
                    File.GetUnixFileMode(autostartDest));
            }

            // User daemon service auto-installed/enabled when systemctl --user works; unit quoted/escaped.
            var unitDest = Path.Combine(home, ".config/systemd/user/ayaneo-toolkitd.service");
            Assert.True(File.Exists(unitDest));
            var escapedUnitCli = cliDest.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("%", "%%");
            var unitText = File.ReadAllText(unitDest);
            Assert.Contains($"ExecStart=\"{escapedUnitCli}\" daemon --interval 15", unitText);
            var systemctlCalls = File.ReadAllText(systemctlLog);
            Assert.Contains("--user show-environment", systemctlCalls);
            Assert.Contains("--user daemon-reload", systemctlCalls);
            Assert.Contains("--user enable --now ayaneo-toolkitd.service", systemctlCalls);
            Assert.Contains("--user is-enabled ayaneo-toolkitd.service", systemctlCalls);
            Assert.Contains("--user is-active ayaneo-toolkitd.service", systemctlCalls);
            Assert.Contains("Background service: enabled/active (ayaneo-toolkitd.service)", installOut);
            Assert.Contains("Installation summary:", installOut);

            // Installed app launcher sitting beside sibling runtime files starts via the symlink.
            var (appExit, appOut, appErr) = RunBash(appDest, Array.Empty<string>(), home, fakeBin);
            Assert.Equal(0, appExit);
            Assert.Contains("fake app ok", appOut);
            Assert.Equal("", appErr);

            var (uninstallExit, uninstallOut, uninstallErr) = RunBash(
                Path.Combine(contrib, "uninstall-app.sh"),
                Array.Empty<string>(),
                home,
                fakeBin);
            Assert.Equal(0, uninstallExit);
            Assert.Equal("", uninstallErr);
            Assert.Contains("70-ayaneo-toolkit.conf", uninstallOut);
            Assert.Contains("70-ayaneo-toolkit-led.rules", uninstallOut);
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
            Assert.False(Directory.Exists(configDir)); // empty config dir removed non-recursively after final clears
            Assert.False(File.Exists(cliDest) || new FileInfo(cliDest).LinkTarget is not null);
            Assert.False(File.Exists(appDest) || new FileInfo(appDest).LinkTarget is not null);
            Assert.False(File.Exists(desktopDest));
            Assert.False(File.Exists(autostartDest));
            Assert.False(File.Exists(unitDest));
            Assert.False(Directory.Exists(cliLibDir));
            Assert.False(Directory.Exists(appLibDir));

            // Failure reporting: restore command fails -> uninstall exits nonzero with warning.
            var (reinstallExit, _, _) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin);
            Assert.Equal(0, reinstallExit);
            var (failExit, _, failErr) = RunBash(
                Path.Combine(contrib, "uninstall-app.sh"),
                Array.Empty<string>(),
                home,
                fakeBin,
                new Dictionary<string, string> { ["FAKE_CLI_FAIL_ON"] = "charge set auto" });
            Assert.NotEqual(0, failExit);
            Assert.Contains("warning: CLI command failed: charge set auto", failErr);
            Assert.Contains("one or more uninstall/restore steps did not complete", failErr);

            // Custom XDG_CONFIG_HOME is honored by the empty-config-dir cleanup.
            var (reinstall2Exit, _, _) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin);
            Assert.Equal(0, reinstall2Exit);
            var customXdg = Path.Combine(root, "custom-xdg");
            var customConfigDir = Path.Combine(customXdg, "ayaneo-toolkit");
            Directory.CreateDirectory(customConfigDir);
            var (customExit, _, customErr) = RunBash(
                Path.Combine(contrib, "uninstall-app.sh"),
                Array.Empty<string>(),
                home,
                fakeBin,
                new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = customXdg });
            Assert.Equal(0, customExit);
            Assert.Equal("", customErr);
            Assert.False(Directory.Exists(customConfigDir));
            Assert.True(Directory.Exists(configDir)); // HOME config untouched when XDG_CONFIG_HOME points elsewhere

            // Custom autostart directory + opt-out + failure behavior.
            var customAutostartDir = Path.Combine(root, "custom autostart");
            var customAutostartDest = Path.Combine(customAutostartDir, "ayaneo-toolkit.desktop");
            var (customInstallExit, _, customInstallErr) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin,
                new Dictionary<string, string> { ["AYANEO_TOOLKIT_AUTOSTART_DIR"] = customAutostartDir });
            Assert.Equal(0, customInstallExit);
            Assert.Equal("", customInstallErr);
            Assert.True(File.Exists(customAutostartDest));
            Assert.Contains(expectedExec + " --minimized", File.ReadAllText(customAutostartDest));

            var (optOutExit, _, optOutErr) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin,
                new Dictionary<string, string>
                {
                    ["AYANEO_TOOLKIT_AUTOSTART_DIR"] = customAutostartDir,
                    ["AYANEO_TOOLKIT_NO_AUTOSTART"] = "1",
                });
            Assert.Equal(0, optOutExit);
            Assert.Equal("", optOutErr);
            Assert.False(File.Exists(customAutostartDest)); // opt-out removes existing entry and skips creation

            var (customUninstallExit, _, customUninstallErr) = RunBash(
                Path.Combine(contrib, "uninstall-app.sh"),
                Array.Empty<string>(),
                home,
                fakeBin,
                new Dictionary<string, string> { ["AYANEO_TOOLKIT_AUTOSTART_DIR"] = customAutostartDir });
            Assert.Equal(0, customUninstallExit);
            Assert.Equal("", customUninstallErr);
            Assert.False(File.Exists(customAutostartDest));

            var blockingAutostart = Path.Combine(root, "blocking-autostart");
            File.WriteAllText(blockingAutostart, "not a directory");
            var (blockedExit, _, blockedErr) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin,
                new Dictionary<string, string> { ["AYANEO_TOOLKIT_AUTOSTART_DIR"] = blockingAutostart });
            Assert.NotEqual(0, blockedExit);
            Assert.Contains("failed to create autostart directory", blockedErr);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static (string CliSrc, string AppSrc, string FakeBin) MakeFakeInstallSources(string root)
    {
        var cliSrc = Path.Combine(root, "fake-cli-src");
        var appSrc = Path.Combine(root, "fake-app-src");
        var fakeBin = Path.Combine(root, "fake-bin");
        Directory.CreateDirectory(cliSrc);
        Directory.CreateDirectory(appSrc);
        Directory.CreateDirectory(fakeBin);
        var cli = Path.Combine(cliSrc, "ayaneo-toolkit");
        File.WriteAllText(cli, "#!/usr/bin/env bash\nexit 0\n");
        MakeExecutable(cli);
        var app = Path.Combine(appSrc, "AyaneoAir1SToolkit.App");
        File.WriteAllText(app, "#!/usr/bin/env bash\nexit 0\n");
        MakeExecutable(app);
        var systemctl = Path.Combine(fakeBin, "systemctl");
        File.WriteAllText(systemctl, "#!/usr/bin/env bash\nexit 0\n");
        MakeExecutable(systemctl);
        return (cliSrc, appSrc, fakeBin);
    }

    private static string WriteDmi(string root, string? vendor, string? product, bool productIsDirectory = false)
    {
        var dmi = Path.Combine(root, "dmi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dmi);
        if (vendor is not null)
            File.WriteAllText(Path.Combine(dmi, "sys_vendor"), vendor);
        if (productIsDirectory)
            Directory.CreateDirectory(Path.Combine(dmi, "product_name"));
        else if (product is not null)
            File.WriteAllText(Path.Combine(dmi, "product_name"), product);
        return dmi;
    }

    private static string HomeSnapshot(string home)
    {
        if (!Directory.Exists(home))
            return "";
        return string.Join("\n", Directory.EnumerateFileSystemEntries(home, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => File.Exists(p)
                ? p + "=" + Convert.ToBase64String(File.ReadAllBytes(p))
                : p + "=dir"));
    }

    [Fact]
    public void InstallAppFailsClosedOnUnsupportedOrUnreadableDmiWithoutWrites()
    {
        var root = Path.Combine(Path.GetTempPath(), "ayaneo-dmi-guard-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var home = Path.Combine(root, "home");
            Directory.CreateDirectory(home);
            var configDir = Path.Combine(home, ".config/ayaneo-toolkit");
            Directory.CreateDirectory(configDir);
            var statePath = Path.Combine(configDir, "limit-state.json");
            File.WriteAllText(statePath, "{\"keep\":true}");
            File.WriteAllText(Path.Combine(home, "keep.txt"), "keep");
            var before = HomeSnapshot(home);
            var (cliSrc, appSrc, fakeBin) = MakeFakeInstallSources(root);
            var contrib = Path.Combine(RepoRoot(), "contrib");

            var cases = new[]
            {
                ("vendor mismatch", WriteDmi(root, "OTHER\n", "OTHER\n"), "vendor='OTHER'", "product='OTHER'"),
                ("product mismatch", WriteDmi(root, "AYANEO\n", "AYANEO 3\n"), "vendor='AYANEO'", "product='AYANEO 3'"),
                ("missing files", WriteDmi(root, null, null), "cannot verify AYANEO Air 1S", "unable to read DMI"),
                ("unreadable file", WriteDmi(root, "AYANEO\n", null, productIsDirectory: true), "cannot verify AYANEO Air 1S", "unable to read DMI"),
            };
            foreach (var (name, dmiRoot, expectedA, expectedB) in cases)
            {
                var (exit, stdout, stderr) = RunBash(
                    Path.Combine(contrib, "install-app.sh"),
                    new[] { cliSrc, appSrc },
                    home,
                    fakeBin,
                    new Dictionary<string, string> { ["AYANEO_TOOLKIT_DMI_ROOT"] = dmiRoot });
                Assert.NotEqual(0, exit);
                Assert.Contains(expectedA, stderr);
                Assert.Contains(expectedB, stderr);
                Assert.Equal(before, HomeSnapshot(home));
                Assert.False(Directory.Exists(Path.Combine(home, ".local")));
                Assert.False(Directory.Exists(Path.Combine(home, ".config/systemd")));
                Assert.False(Directory.Exists(Path.Combine(home, ".config/autostart")));
                Assert.Equal("{\"keep\":true}", File.ReadAllText(statePath));
                Assert.DoesNotContain("Installed CLI launcher", stdout);
            }

            // Valid AIR 1S Limited with CR/LF trimming is accepted and installs normally.
            var limitedDmi = WriteDmi(root, "AYANEO\r\n", "AIR 1S Limited\r\n");
            var (limitedExit, limitedOut, limitedErr) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin,
                new Dictionary<string, string> { ["AYANEO_TOOLKIT_DMI_ROOT"] = limitedDmi });
            Assert.Equal(0, limitedExit);
            Assert.Equal("", limitedErr);
            Assert.Contains("Installed CLI launcher", limitedOut);
            Assert.True(File.Exists(Path.Combine(home, ".config/systemd/user/ayaneo-toolkitd.service")));
            Assert.Equal("{\"keep\":true}", File.ReadAllText(statePath));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void InstallAppPreservesStateConfigUnitAutostartOnReinstallAndWarnsWhenSystemdUnavailable()
    {
        var root = Path.Combine(Path.GetTempPath(), "ayaneo-reinstall-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var home = Path.Combine(root, "home");
            var cliSrc = Path.Combine(root, "cli-src");
            var appSrc = Path.Combine(root, "app-src");
            var fakeBin = Path.Combine(root, "fake-bin");
            Directory.CreateDirectory(home);
            Directory.CreateDirectory(cliSrc);
            Directory.CreateDirectory(appSrc);
            Directory.CreateDirectory(fakeBin);
            var cli = Path.Combine(cliSrc, "ayaneo-toolkit");
            File.WriteAllText(cli, "#!/usr/bin/env bash\nexit 0\n");
            MakeExecutable(cli);
            var app = Path.Combine(appSrc, "AyaneoAir1SToolkit.App");
            File.WriteAllText(app, "#!/usr/bin/env bash\nexit 0\n");
            MakeExecutable(app);
            var systemctlLog = Path.Combine(root, "systemctl.log");
            var systemctl = Path.Combine(fakeBin, "systemctl");
            File.WriteAllText(systemctl,
                "#!/usr/bin/env bash\necho \"$*\" >> \"" + systemctlLog + "\"\nif [[ \"${FAKE_SYSTEMCTL_FAIL:-0}\" == \"1\" ]]; then exit 1; fi\nexit 0\n");
            MakeExecutable(systemctl);
            var dmiRoot = WriteDmi(root, "AYANEO\n", "AIR 1S\n");

            var configDir = Path.Combine(home, ".config/ayaneo-toolkit");
            Directory.CreateDirectory(configDir);
            var stateFiles = new Dictionary<string, string>
            {
                ["state.json"] = "{\"schemaVersion\":1,\"desiredChargeMode\":\"auto\"}",
                ["led-state.json"] = "{\"schemaVersion\":1,\"brightness\":255}",
                ["limit-state.json"] = "{\"schemaVersion\":1,\"enabled\":true,\"upperPercent\":80,\"lowerPercent\":70}",
            };
            foreach (var (name, content) in stateFiles)
                File.WriteAllText(Path.Combine(configDir, name), content);
            var contrib = Path.Combine(RepoRoot(), "contrib");
            var env = new Dictionary<string, string> { ["AYANEO_TOOLKIT_DMI_ROOT"] = dmiRoot };

            var (firstExit, _, firstErr) = RunBash(Path.Combine(contrib, "install-app.sh"), new[] { cliSrc, appSrc }, home, fakeBin, env);
            Assert.Equal(0, firstExit);
            Assert.Equal("", firstErr);
            var unitDest = Path.Combine(home, ".config/systemd/user/ayaneo-toolkitd.service");
            var autostartDest = Path.Combine(home, ".config/autostart/ayaneo-toolkit.desktop");
            Assert.True(File.Exists(unitDest));
            Assert.True(File.Exists(autostartDest));
            var unitBefore = File.ReadAllText(unitDest);
            var autostartBefore = File.ReadAllText(autostartDest);
            var stateBefore = stateFiles.ToDictionary(kv => kv.Key, kv => File.ReadAllText(Path.Combine(configDir, kv.Key)));
            var callsBefore = File.ReadAllLines(systemctlLog).Length;

            var (secondExit, _, secondErr) = RunBash(Path.Combine(contrib, "install-app.sh"), new[] { cliSrc, appSrc }, home, fakeBin, env);
            Assert.Equal(0, secondExit);
            Assert.Equal("", secondErr);
            Assert.Equal(unitBefore, File.ReadAllText(unitDest));
            Assert.Equal(autostartBefore, File.ReadAllText(autostartDest));
            foreach (var (name, content) in stateBefore)
                Assert.Equal(content, File.ReadAllText(Path.Combine(configDir, name)));
            Assert.True(File.ReadAllLines(systemctlLog).Length > callsBefore);
            Assert.Contains("--user enable --now ayaneo-toolkitd.service", File.ReadAllText(systemctlLog));
            Assert.True(File.Exists(Path.Combine(home, ".local/bin/ayaneo-toolkit")));
            Assert.True(File.Exists(Path.Combine(home, ".local/bin/ayaneo-air1s-toolkit")));

            // systemctl --user unavailable: install still succeeds, prints exact host instruction,
            // preserves state/autostart/unit unchanged.
            var unavailableEnv = new Dictionary<string, string>
            {
                ["AYANEO_TOOLKIT_DMI_ROOT"] = dmiRoot,
                ["FAKE_SYSTEMCTL_FAIL"] = "1",
            };
            var (unavailableExit, unavailableOut, unavailableErr) = RunBash(
                Path.Combine(contrib, "install-app.sh"),
                new[] { cliSrc, appSrc },
                home,
                fakeBin,
                unavailableEnv);
            Assert.Equal(0, unavailableExit);
            Assert.Contains("warning: systemctl --user unavailable; background service not installed", unavailableErr);
            Assert.Contains("install-user-service.sh", unavailableErr);
            Assert.Contains("Background service: not installed", unavailableOut);
            Assert.Equal(unitBefore, File.ReadAllText(unitDest));
            Assert.Equal(autostartBefore, File.ReadAllText(autostartDest));
            foreach (var (name, content) in stateBefore)
                Assert.Equal(content, File.ReadAllText(Path.Combine(configDir, name)));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
