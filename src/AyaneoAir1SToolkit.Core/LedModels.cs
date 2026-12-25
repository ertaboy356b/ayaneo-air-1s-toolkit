namespace AyaneoAir1SToolkit.Core;

public sealed record LedColor(int Red, int Green, int Blue)
{
    public static LedColor Clamp(int red, int green, int blue) =>
        new(Math.Clamp(red, 0, 255), Math.Clamp(green, 0, 255), Math.Clamp(blue, 0, 255));

    public string ToTriplet() => $"{Red} {Green} {Blue}";
}

public static class LedSuspendModes
{
    public const string Oem = "oem";
    public const string Keep = "keep";
    public const string Off = "off";

    public static bool TryParse(string? value, out string mode)
    {
        switch (value?.Trim())
        {
            case Oem:
                mode = Oem;
                return true;
            case Keep:
                mode = Keep;
                return true;
            case Off:
                mode = Off;
                return true;
            default:
                mode = "";
                return false;
        }
    }
}

public sealed record LedDesiredState(int Brightness, LedColor Color, string? SuspendMode);

public sealed record LedSetRequest(bool? On = null, int? Brightness = null, LedColor? Color = null, string? SuspendMode = null);

public static class LedErrorCodes
{
    public const string UnsupportedDevice = "unsupported-device";
    public const string InterfaceUnavailable = "interface-unavailable";
    public const string MalformedAttribute = "malformed-attribute";
    public const string UnsupportedAttributeValue = "unsupported-attribute-value";
    public const string ModeNotAdvertised = "mode-not-advertised";
    public const string SuspendModeUnavailable = "suspend-mode-unavailable";
    public const string PermissionDenied = "permission-denied";
    public const string InvalidArgument = "invalid-argument";
    public const string Busy = "busy";
    public const string Timeout = "timeout";
    public const string ReadBackMismatch = "read-back-mismatch";
    public const string WriteFailed = "write-failed";
    public const string PersistenceFailed = "persistence-failed";
}

public sealed record LedError(string Code, string Message);

public sealed record LedResult(
    bool Success,
    bool Changed,
    LedDesiredState? AppliedState,
    LedDesiredState? PreviousState,
    LedError? Error,
    LedError? Warning = null)
{
    public static LedResult Ok(LedDesiredState? appliedState, LedDesiredState? previousState, bool changed, LedError? warning = null) =>
        new(true, changed, appliedState, previousState, null, warning);

    public static LedResult Fail(
        string code,
        string message,
        LedDesiredState? appliedState = null,
        LedDesiredState? previousState = null) =>
        new(false, false, appliedState, previousState, new LedError(code, message));
}

public enum LedInterfaceState
{
    Ok,
    UnsupportedDevice,
    Unavailable,
    Malformed,
    UnsupportedValue,
}

public sealed record LedStatus(
    HardwareSnapshot Snapshot,
    LedInterfaceState InterfaceState,
    LedCapabilities? Capabilities,
    LedColor? CurrentColor,
    string? CurrentSuspendMode,
    string? InterfaceError,
    LedDesiredState? PersistedDesiredState,
    string? PersistenceError)
{
    public bool SuspendModeSupported => Capabilities?.SuspendMode is not null;
}
