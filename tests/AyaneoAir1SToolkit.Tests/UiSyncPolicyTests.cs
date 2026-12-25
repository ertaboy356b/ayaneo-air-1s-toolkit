using AyaneoAir1SToolkit.App;
using Xunit;

namespace AyaneoAir1SToolkit.Tests;

public class UiSyncPolicyTests
{
    [Fact]
    public void OnlyInitialRefreshAndSuccessfulLimitApplySyncThresholdFields()
    {
        Assert.True(UiSyncPolicy.SyncLimitThresholds(UiSyncContext.InitialOrExplicitRefresh));
        Assert.True(UiSyncPolicy.SyncLimitThresholds(UiSyncContext.LimitApplySuccess));
        foreach (var context in new[]
                 {
                     UiSyncContext.LedApply,
                     UiSyncContext.SleepModeToggle,
                     UiSyncContext.LimitApplyFailure,
                     UiSyncContext.ManualChargeToggle,
                     UiSyncContext.Polling,
                 })
        {
            Assert.False(UiSyncPolicy.SyncLimitThresholds(context));
        }
    }

    [Fact]
    public void UnsavedLedFieldsPreservedDuringLimitApplyErrorsAndPolling()
    {
        Assert.True(UiSyncPolicy.SyncLedFormValues(UiSyncContext.InitialOrExplicitRefresh));
        Assert.True(UiSyncPolicy.SyncLedFormValues(UiSyncContext.LedApply));
        Assert.True(UiSyncPolicy.SyncLedFormValues(UiSyncContext.SleepModeToggle));
        foreach (var context in new[]
                 {
                     UiSyncContext.LimitApplySuccess,
                     UiSyncContext.LimitApplyFailure,
                     UiSyncContext.ManualChargeToggle,
                     UiSyncContext.Polling,
                 })
        {
            Assert.False(UiSyncPolicy.SyncLedFormValues(context));
        }
        // Live charge/limit/daemon status refreshes in every context.
        foreach (UiSyncContext context in Enum.GetValues<UiSyncContext>())
            Assert.True(UiSyncPolicy.SyncLiveStatus(context));
    }
}
