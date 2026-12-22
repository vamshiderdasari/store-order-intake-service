namespace Core.Configuration;

/// <summary>Defines the local start and end times of a carrier pickup window.</summary>
public sealed record PickupWindow(TimeOnly Start, TimeOnly End);
