namespace AyaneoAir1SToolkit.Core;

public enum ChargeMode
{
    Auto,
    InhibitCharge,
}

public static class ChargeModes
{
    public const string AutoToken = "auto";
    public const string InhibitChargeToken = "inhibit-charge";

    public static string ToSysfsToken(this ChargeMode mode) => mode switch
    {
        ChargeMode.Auto => AutoToken,
        ChargeMode.InhibitCharge => InhibitChargeToken,
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    public static string ToWriteContents(this ChargeMode mode) => mode.ToSysfsToken() + "\n";

    public static bool TryParse(string? value, out ChargeMode mode)
    {
        switch (value?.Trim())
        {
            case AutoToken:
                mode = ChargeMode.Auto;
                return true;
            case InhibitChargeToken:
                mode = ChargeMode.InhibitCharge;
                return true;
            default:
                mode = default;
                return false;
        }
    }
}

public static class ChargeSafety
{
    public const int LowBatteryThresholdPercent = 20;
}

public static class ChargeErrorCodes
{
    public const string UnsupportedDevice = "unsupported-device";
    public const string InterfaceUnavailable = "interface-unavailable";
    public const string MalformedAttribute = "malformed-attribute";
    public const string UnsupportedAttributeValue = "unsupported-attribute-value";
    public const string ModeNotAdvertised = "mode-not-advertised";
    public const string AcOffline = "ac-offline";
    public const string LowBattery = "low-battery";
    public const string PermissionDenied = "permission-denied";
    public const string InvalidArgument = "invalid-argument";
    public const string Busy = "busy";
    public const string Timeout = "timeout";
    public const string ReadBackMismatch = "read-back-mismatch";
    public const string WriteFailed = "write-failed";
    public const string PersistenceFailed = "persistence-failed";
    public const string ManagedByChargingLimit = "managed-by-charging-limit";
}

public sealed record ChargeError(string Code, string Message);

public sealed record ChargeResult(
    bool Success,
    bool Changed,
    ChargeMode? AppliedMode,
    ChargeMode? PreviousMode,
    ChargeError? Error)
{
    public static ChargeResult Ok(ChargeMode? appliedMode, ChargeMode? previousMode, bool changed) =>
        new(true, changed, appliedMode, previousMode, null);

    public static ChargeResult Fail(
        string code,
        string message,
        ChargeMode? appliedMode = null,
        ChargeMode? previousMode = null) =>
        new(false, false, appliedMode, previousMode, new ChargeError(code, message));
}

public enum ChargeInterfaceState
{
    Ok,
    UnsupportedDevice,
    Unavailable,
    Malformed,
    UnsupportedValue,
}

public sealed record ChargeStatus(
    HardwareSnapshot Snapshot,
    ChargeInterfaceState InterfaceState,
    ChargeMode? ActiveMode,
    ChargeCapabilities? Capabilities,
    string? InterfaceError,
    bool CanEnableInhibitCharge,
    string? EnableBlockCode,
    string? EnableBlockMessage,
    ChargeMode? PersistedDesiredMode,
    string? PersistenceError,
    bool LimitManaged,
    string? LimitError);
