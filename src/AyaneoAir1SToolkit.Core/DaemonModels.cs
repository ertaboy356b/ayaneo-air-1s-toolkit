namespace AyaneoAir1SToolkit.Core;

public sealed record DaemonStartupResult(
    bool LedApplied,
    bool ChargeApplied,
    bool LimitEnforced,
    IReadOnlyList<string> Errors)
{
    public bool Success => Errors.Count == 0;
}

public sealed record DaemonTickResult(
    DateTimeOffset Timestamp,
    bool? AcOnline,
    bool LimitEnabled,
    string Action,
    bool LedReapplied,
    IReadOnlyList<string> Errors)
{
    public bool Success => Errors.Count == 0;
}

public sealed record DaemonRunResult(
    bool Success,
    string? Error,
    int TickCount,
    IReadOnlyList<string> Errors);
