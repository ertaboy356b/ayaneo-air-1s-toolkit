using AyaneoAir1SToolkit.App;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class AppShutdownStateTests
{
    [Fact]
    public void ShutdownRequestIsOneShot()
    {
        var state = new AppShutdownState();

        Assert.False(state.IsShutdownRequested);
        Assert.True(state.RequestShutdown());
        Assert.True(state.IsShutdownRequested);
        Assert.False(state.RequestShutdown());
        Assert.False(state.RequestShutdown());
    }

    [Fact]
    public void CleanupRunsOnceSoTrayDisposeIsIdempotent()
    {
        var state = new AppShutdownState();
        var trayDisposals = 0;
        var pollingStops = 0;

        bool Cleanup()
        {
            trayDisposals++;
            pollingStops++;
            return true;
        }

        Assert.True(state.TryCleanup(() => Cleanup()));
        Assert.True(state.IsCleanupComplete);
        Assert.False(state.TryCleanup(() => Cleanup()));
        Assert.Equal(1, trayDisposals);
        Assert.Equal(1, pollingStops);
    }

    [Fact]
    public void ExitHandlerIsMarkedOnceEvenIfExitRaisedMoreThanOnce()
    {
        var state = new AppShutdownState();

        Assert.False(state.IsExitHandled);
        Assert.True(state.MarkExitHandled());
        Assert.True(state.IsExitHandled);
        Assert.False(state.MarkExitHandled());
    }

    [Fact]
    public void SignalStyleShutdownRequestForcesExitStateEvenWithoutWindowClose()
    {
        var state = new AppShutdownState();
        var cleanedUp = 0;

        // A termination signal requests shutdown directly (no Window.Closing event involved).
        Assert.True(state.RequestShutdown());
        Assert.True(state.TryCleanup(() => cleanedUp++));
        Assert.True(state.MarkExitHandled());

        Assert.True(state.IsShutdownRequested);
        Assert.True(state.IsCleanupComplete);
        Assert.True(state.IsExitHandled);
        Assert.Equal(1, cleanedUp);
        Assert.False(state.RequestShutdown());
    }

    [Fact]
    public void ConcurrentShutdownRequestsOnlyTriggerOneExit()
    {
        var state = new AppShutdownState();
        var winners = 0;

        Parallel.For(0, 32, _ =>
        {
            if (state.RequestShutdown())
                Interlocked.Increment(ref winners);
        });

        Assert.Equal(1, winners);
        Assert.True(state.IsShutdownRequested);
    }
}
