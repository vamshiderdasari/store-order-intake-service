using Core.Configuration;

namespace Core.Time;

/// <summary>Calculates store-local cutoff and staging instants for carrier schedules.</summary>
public sealed class CutoffCalculator
{
    /// <summary>Converts pickup start minus fulfillment buffer into a UTC cutoff instant.</summary>
    public DateTimeOffset CalculateCutoff(
        StoreConfiguration store,
        CarrierConfiguration carrier,
        DateOnly shipDate,
        int graceMinutes = 0)
    {
        if (graceMinutes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(graceMinutes),
                "Grace minutes cannot be negative.");
        }

        var storeTime = new StoreTimeZone(store.TimeZone);
        var cutoffWallTime = carrier.PickupWindow.Start
            .AddMinutes(-carrier.FulfillmentBufferMinutes)
            .AddMinutes(graceMinutes);
        return storeTime.ConvertWallTimeToUtc(shipDate, cutoffWallTime);
    }

    /// <summary>Converts pickup start minus staging buffer into a UTC deadline.</summary>
    public DateTimeOffset CalculateStagingDeadline(
        StoreConfiguration store,
        CarrierConfiguration carrier,
        DateOnly shipDate)
    {
        var storeTime = new StoreTimeZone(store.TimeZone);
        var stagingWallTime = carrier.PickupWindow.Start
            .AddMinutes(-carrier.StagingBufferMinutes);
        return storeTime.ConvertWallTimeToUtc(shipDate, stagingWallTime);
    }

    /// <summary>Checks lateness using the message's sent time, not the current clock.</summary>
    public bool IsPastCutoff(
        DateTimeOffset sentAt,
        DateTimeOffset cutoff,
        int graceMinutes = 0)
    {
        if (graceMinutes < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(graceMinutes),
                "Grace minutes cannot be negative.");
        }

        // The contract compares whole seconds; sentAt supplies the message-time "now".
        // Configured IANA-zone conversion keeps schedule times correct across DST changes.
        var sentWholeSecond = new DateTimeOffset(
            sentAt.UtcDateTime.Year,
            sentAt.UtcDateTime.Month,
            sentAt.UtcDateTime.Day,
            sentAt.UtcDateTime.Hour,
            sentAt.UtcDateTime.Minute,
            sentAt.UtcDateTime.Second,
            TimeSpan.Zero);
        var cutoffUtc = cutoff.ToUniversalTime();

        return sentWholeSecond.ToUnixTimeSeconds() >
               cutoffUtc.ToUnixTimeSeconds();
    }
}
