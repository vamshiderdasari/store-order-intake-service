namespace Core.Time;

public sealed class StoreTimeZone
{
    private readonly TimeZoneInfo _timeZone;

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

    public string TimeZoneId { get; }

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

    public DateTimeOffset ConvertUtcToLocal(DateTimeOffset utc)
    {
        var utcDateTime = utc.UtcDateTime;
        var localDateTime = TimeZoneInfo.ConvertTimeFromUtc(utcDateTime, _timeZone);
        var offset = _timeZone.GetUtcOffset(utcDateTime);

        // Use the configured zone's offset explicitly; never infer it from the host zone.
        return new DateTimeOffset(
            DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified),
            offset);
    }
}
