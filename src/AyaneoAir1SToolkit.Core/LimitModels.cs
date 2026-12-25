namespace AyaneoAir1SToolkit.Core;

public sealed record ChargingLimitState(bool Enabled, int UpperPercent, int LowerPercent);

public static class ChargingLimitRules
{
    public const int DefaultUpperPercent = 80;
    public const int DefaultLowerPercent = 70;
    public const int MinGapPercent = 5;
    public const int MinPercent = 1;
    public const int MaxPercent = 100;

    public static ChargingLimitState DefaultState { get; } = new(false, DefaultUpperPercent, DefaultLowerPercent);

    public static bool Validate(ChargingLimitState state, out string? error)
    {
        if (state.UpperPercent is < MinPercent or > MaxPercent || state.LowerPercent is < MinPercent or > MaxPercent)
        {
            error = $"thresholds must be within {MinPercent}..{MaxPercent}%";
            return false;
        }
        if (state.LowerPercent >= state.UpperPercent)
        {
            error = $"lower threshold ({state.LowerPercent}%) must be below upper threshold ({state.UpperPercent}%)";
            return false;
        }
        if (state.UpperPercent - state.LowerPercent < MinGapPercent)
        {
            error = $"gap between lower ({state.LowerPercent}%) and upper ({state.UpperPercent}%) must be at least {MinGapPercent} percentage points";
            return false;
        }
        error = null;
        return true;
    }
}

public static class LimitErrorCodes
{
    public const string InvalidThresholds = "invalid-thresholds";
    public const string PersistenceFailed = "persistence-failed";
    public const string Usage = "usage";
}

public sealed record LimitError(string Code, string Message);

public sealed record LimitResult(
    bool Success,
    bool Changed,
    ChargingLimitState? AppliedState,
    ChargingLimitState? PreviousState,
    LimitError? Error)
{
    public static LimitResult Ok(ChargingLimitState? appliedState, ChargingLimitState? previousState, bool changed) =>
        new(true, changed, appliedState, previousState, null);

    public static LimitResult Fail(
        string code,
        string message,
        ChargingLimitState? previousState = null) =>
        new(false, false, null, previousState, new LimitError(code, message));
}

public sealed record LimitStatus(
    ChargingLimitState State,
    ChargingLimitState? PersistedState,
    string? PersistenceError);
