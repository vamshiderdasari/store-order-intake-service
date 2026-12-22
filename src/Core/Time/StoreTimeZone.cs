namespace Core.Time;

/// <summary>Converts schedule times with the store's configured IANA time-zone rules.</summary>
public sealed class StoreTimeZone
{
    private readonly TimeZoneInfo _timeZone;

    /// <summary>Resolves an IANA zone so conversions use its real daylight-saving rules.</summary>
    public StoreTimeZone(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            throw new ArgumentException("A configured IANA time zone is required.", nameof(timeZoneId));
        }

        try
        {
            _timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"Configured time zone '{timeZoneId}' is not available.",
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidOperationException(
                $"Configured time zone '{timeZoneId}' is invalid.",
                exception);
        }

        TimeZoneId = timeZoneId;
    }

    /// <summary>Gets the configured IANA identifier used for local-time conversions.</summary>
    public string TimeZoneId { get; }

    /// <summary>
    /// Converts a store-local wall time to UTC using the configured zone's transition rules.
    /// </summary>
    public DateTimeOffset ConvertWallTimeToUtc(DateOnly date, TimeOnly time)
    {
        var local = new DateTime(
            date.Year,
            date.Month,
            date.Day,
            time.Hour,
            time.Minute,
            time.Second,
            DateTimeKind.Unspecified);

        if (_timeZone.IsInvalidTime(local))
        {
            throw new InvalidOperationException(
                $"Wall time {date:yyyy-MM-dd} {time:HH:mm:ss} is invalid in {TimeZoneId}.");
        }

        var utc = TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
        return new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
    }

    /// <summary>Converts a UTC instant to local time with the configured zone's offset.</summary>
    public DateTimeOffset ConvertUtcToLocal(DateTimeOffset utc)
    {
        var utcDateTime = utc.UtcDateTime;
        var localDateTime = TimeZoneInfo.ConvertTimeFromUtc(utcDateTime, _timeZone);
        var offset = _timeZone.GetUtcOffset(utcDateTime);

        // DateTimeOffset would otherwise associate an unspecified local time with the host zone.
        return new DateTimeOffset(
            DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified),
            offset);
    }
}
