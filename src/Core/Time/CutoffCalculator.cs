using Core.Configuration;

namespace Core.Time;

public sealed class CutoffCalculator
{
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

        // Cutoff comparisons use whole seconds even if sentAt contains milliseconds or ticks.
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
