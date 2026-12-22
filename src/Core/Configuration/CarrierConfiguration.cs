namespace Core.Configuration;

/// <summary>Defines a carrier's pickup timing, buffers, and blackout dates.</summary>
public sealed record CarrierConfiguration(
    string CarrierCode,
    PickupWindow PickupWindow,
    int FulfillmentBufferMinutes,
    int StagingBufferMinutes,
    IReadOnlyList<DateOnly> BlackoutDates);
