namespace Core.Configuration;

/// <summary>Marks a store as unavailable for order intake on one date.</summary>
public sealed record StoreShutOff(DateOnly Date, string Reason);
