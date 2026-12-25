using AyaneoAir1SToolkit.App;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class TrayWindowControllerTests
{
    [Fact]
    public void ClosingWindowHidesToTrayWhenAvailable()
    {
        var shown = 0;
        var hidden = 0;
        var quit = 0;
        var controller = new TrayWindowController(() => shown++, () => hidden++, () => quit++);
        controller.SetTrayAvailable(true);

        var cancelled = controller.HandleWindowClosing();

        Assert.True(cancelled);
        Assert.Equal(1, hidden);
        Assert.Equal(0, shown);
        Assert.Equal(0, quit);
        Assert.False(controller.IsQuitting);
    }

    [Fact]
    public void ClosingWindowExitsNormallyWhenTrayUnavailable()
    {
        var hidden = 0;
        var controller = new TrayWindowController(() => { }, () => hidden++, () => { });
        Assert.False(controller.TrayAvailable);

        var cancelled = controller.HandleWindowClosing();

        Assert.False(cancelled);
        Assert.Equal(0, hidden);
    }

    [Fact]
    public void TrayClickShowsAndActivatesWindowAndQuitIsIdempotent()
    {
        var shown = 0;
        var hidden = 0;
        var quit = 0;
        var controller = new TrayWindowController(() => shown++, () => hidden++, () => quit++);
        controller.SetTrayAvailable(true);

        controller.ShowFromTray();
        controller.ShowFromTray();
        Assert.Equal(2, shown);

        controller.Quit();
        controller.Quit();

        Assert.True(controller.IsQuitting);
        Assert.Equal(1, quit);
        controller.ShowFromTray();
        Assert.Equal(2, shown);
        Assert.False(controller.HandleWindowClosing());
        Assert.Equal(0, hidden);
    }
}
