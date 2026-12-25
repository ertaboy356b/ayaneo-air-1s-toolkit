namespace AyaneoAir1SToolkit.App;

public enum UiSyncContext
{
    InitialOrExplicitRefresh,
    LedApply,
    SleepModeToggle,
    LimitApplySuccess,
    LimitApplyFailure,
    ManualChargeToggle,
    Polling,
}

/// <summary>
/// Pure UI sync policy: determines whether persisted values are allowed to
/// overwrite user-entered form values. Initial/explicit Refresh syncs all;
/// successful Limit Apply syncs persisted thresholds but preserves unsaved LED
/// fields; errors/unrelated actions/polling preserve both forms.
/// </summary>
public static class UiSyncPolicy
{
    public static bool SyncLimitThresholds(UiSyncContext context) => context is
        UiSyncContext.InitialOrExplicitRefresh or UiSyncContext.LimitApplySuccess;

    public static bool SyncLedFormValues(UiSyncContext context) => context is
        UiSyncContext.InitialOrExplicitRefresh or UiSyncContext.LedApply or UiSyncContext.SleepModeToggle;

    public static bool SyncLiveStatus(UiSyncContext context) => true;
}
