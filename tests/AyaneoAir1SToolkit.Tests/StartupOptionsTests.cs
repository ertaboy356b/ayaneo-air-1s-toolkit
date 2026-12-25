using AyaneoAir1SToolkit.App;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class StartupOptionsTests
{
    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--minimized" }, true)]
    [InlineData(new[] { "--tray" }, true)]
    [InlineData(new[] { "--MINIMIZED" }, true)]
    [InlineData(new[] { "--other", "--tray", "extra" }, true)]
    [InlineData(new[] { "--other" }, false)]
    public void ParseRecognizesMinimizedAndTrayAliases(string[] args, bool expected)
    {
        Assert.Equal(expected, StartupOptions.Parse(args).StartMinimized);
    }

    [Fact]
    public void NormalLaunchShowsWindowAndMinimizedFallsBackWhenTrayUnavailable()
    {
        var normal = StartupOptions.Parse(Array.Empty<string>());
        Assert.True(normal.ShouldShowMainWindow(trayAvailable: true));
        Assert.True(normal.ShouldShowMainWindow(trayAvailable: false));

        var minimized = StartupOptions.Parse(new[] { "--minimized" });
        Assert.False(minimized.ShouldShowMainWindow(trayAvailable: true));
        Assert.True(minimized.ShouldShowMainWindow(trayAvailable: false));
    }
}
