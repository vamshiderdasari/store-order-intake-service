namespace Core.Configuration;

public sealed record CarrierConfiguration(
    string CarrierCode,
    PickupWindow PickupWindow,
    int FulfillmentBufferMinutes,
    int StagingBufferMinutes,
    IReadOnlyList<DateOnly> BlackoutDates);
