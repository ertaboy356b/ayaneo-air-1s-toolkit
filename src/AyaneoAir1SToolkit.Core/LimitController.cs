namespace AyaneoAir1SToolkit.Core;

public sealed class LimitController
{
    private readonly LimitStateStore _store;

    public LimitController() : this(new LimitStateStore())
    {
    }

    internal LimitController(LimitStateStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public LimitStatus GetStatus()
    {
        try
        {
            var persisted = _store.Load();
            return new LimitStatus(persisted ?? ChargingLimitRules.DefaultState, persisted, null);
        }
        catch (Exception ex)
        {
            return new LimitStatus(ChargingLimitRules.DefaultState, null, ex.Message);
        }
    }

    public LimitResult Enable(int? upperPercent = null, int? lowerPercent = null)
    {
        ChargingLimitState? persisted;
        try
        {
            persisted = _store.Load();
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to read persisted limit state: {ex.Message}");
        }
        var previous = persisted ?? ChargingLimitRules.DefaultState;
        var next = new ChargingLimitState(
            true,
            upperPercent ?? persisted?.UpperPercent ?? ChargingLimitRules.DefaultUpperPercent,
            lowerPercent ?? persisted?.LowerPercent ?? ChargingLimitRules.DefaultLowerPercent);
        if (!ChargingLimitRules.Validate(next, out var validationError))
            return LimitResult.Fail(LimitErrorCodes.InvalidThresholds, validationError!, previous);
        if (persisted == next)
            return LimitResult.Ok(next, previous, false);
        try
        {
            _store.Save(next);
            return LimitResult.Ok(next, previous, true);
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to save limit state: {ex.Message}", previous);
        }
    }

    public LimitResult SetThresholds(int upperPercent, int lowerPercent)
    {
        ChargingLimitState? persisted;
        try
        {
            persisted = _store.Load();
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to read persisted limit state: {ex.Message}");
        }
        var previous = persisted ?? ChargingLimitRules.DefaultState;
        var next = new ChargingLimitState(persisted?.Enabled ?? false, upperPercent, lowerPercent);
        if (!ChargingLimitRules.Validate(next, out var validationError))
            return LimitResult.Fail(LimitErrorCodes.InvalidThresholds, validationError!, previous);
        if (persisted == next)
            return LimitResult.Ok(next, previous, false);
        try
        {
            _store.Save(next);
            return LimitResult.Ok(next, previous, true);
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to save limit state: {ex.Message}", previous);
        }
    }

    public LimitResult Disable()
    {
        ChargingLimitState? persisted;
        try
        {
            persisted = _store.Load();
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to read persisted limit state: {ex.Message}");
        }
        var previous = persisted ?? ChargingLimitRules.DefaultState;
        if (persisted is null || !persisted.Enabled)
            return LimitResult.Ok(previous, previous, false);
        var next = previous with { Enabled = false };
        try
        {
            _store.Save(next);
            return LimitResult.Ok(next, previous, true);
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to save limit state: {ex.Message}", previous);
        }
    }

    public LimitResult Clear()
    {
        var existed = false;
        try
        {
            existed = File.Exists(_store.StatePath);
            _store.Clear();
            return LimitResult.Ok(ChargingLimitRules.DefaultState, null, existed);
        }
        catch (Exception ex)
        {
            return LimitResult.Fail(LimitErrorCodes.PersistenceFailed, $"failed to clear limit state: {ex.Message}");
        }
    }
}
