using Avalonia.Controls;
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

        var cancelled = controller.HandleWindowClosing(WindowCloseReason.WindowClosing);

        Assert.True(cancelled);
        Assert.Equal(1, hidden);
        Assert.Equal(0, shown);
        Assert.Equal(0, quit);
        Assert.False(controller.IsQuitting);
        Assert.False(controller.IsShuttingDown);
    }

    [Fact]
    public void ClosingWindowExitsNormallyWhenTrayUnavailable()
    {
        var hidden = 0;
        var controller = new TrayWindowController(() => { }, () => hidden++, () => { });
        Assert.False(controller.TrayAvailable);

        var cancelled = controller.HandleWindowClosing(WindowCloseReason.WindowClosing);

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
        Assert.False(controller.HandleWindowClosing(WindowCloseReason.WindowClosing));
        Assert.Equal(0, hidden);
    }

    [Fact]
    public void OsShutdownCloseDoesNotHideOrCancelAndTriggersShutdownOnce()
    {
        var hidden = 0;
        var quit = 0;
        var controller = new TrayWindowController(() => { }, () => hidden++, () => quit++);
        controller.SetTrayAvailable(true);

        var cancelled = controller.HandleWindowClosing(WindowCloseReason.OSShutdown);
        Assert.False(cancelled);
        Assert.Equal(0, hidden);
        Assert.Equal(1, quit);
        Assert.True(controller.IsShuttingDown);
        Assert.True(controller.IsQuitting);

        // Repeated shutdown triggers and later user closes must not hide/cancel or quit twice.
        Assert.False(controller.HandleWindowClosing(WindowCloseReason.OSShutdown));
        Assert.False(controller.HandleWindowClosing(WindowCloseReason.ApplicationShutdown));
        Assert.False(controller.HandleWindowClosing(WindowCloseReason.WindowClosing));
        Assert.Equal(0, hidden);
        Assert.Equal(1, quit);
    }

    [Fact]
    public void ApplicationShutdownCloseDoesNotHideOrCancel()
    {
        var hidden = 0;
        var quit = 0;
        var controller = new TrayWindowController(() => { }, () => hidden++, () => quit++);
        controller.SetTrayAvailable(true);

        Assert.False(controller.HandleWindowClosing(WindowCloseReason.ApplicationShutdown));
        Assert.Equal(0, hidden);
        Assert.Equal(1, quit);
        Assert.True(controller.IsShuttingDown);
    }

    [Fact]
    public void OsShutdownCloseWithoutTrayStillTriggersShutdown()
    {
        var quit = 0;
        var controller = new TrayWindowController(() => { }, () => { }, () => quit++);

        Assert.False(controller.HandleWindowClosing(WindowCloseReason.OSShutdown));
        Assert.Equal(1, quit);
        Assert.True(controller.IsShuttingDown);
    }

    [Fact]
    public void NonUserCloseReasonsDoNotHideToTray()
    {
        var hidden = 0;
        var controller = new TrayWindowController(() => { }, () => hidden++, () => { });
        controller.SetTrayAvailable(true);

        Assert.False(controller.HandleWindowClosing(WindowCloseReason.Undefined));
        Assert.False(controller.HandleWindowClosing(WindowCloseReason.OwnerWindowClosing));
        Assert.Equal(0, hidden);
    }

    [Fact]
    public void HiddenWindowShutdownExitsAndDoesNotShowAgain()
    {
        var shown = 0;
        var hidden = 0;
        var quit = 0;
        var controller = new TrayWindowController(() => shown++, () => hidden++, () => quit++);
        controller.SetTrayAvailable(true);

        // User close hides the window first.
        Assert.True(controller.HandleWindowClosing(WindowCloseReason.WindowClosing));
        Assert.Equal(1, hidden);

        // OS shutdown while hidden must exit without another hide and without showing.
        Assert.False(controller.HandleWindowClosing(WindowCloseReason.OSShutdown));
        Assert.Equal(1, hidden);
        Assert.Equal(1, quit);
        Assert.Equal(0, shown);
        controller.ShowFromTray();
        Assert.Equal(0, shown);
    }
}
