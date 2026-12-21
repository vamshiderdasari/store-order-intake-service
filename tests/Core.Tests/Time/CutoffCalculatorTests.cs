using Core.Configuration;
using Core.Time;

namespace Core.Tests.Time;

public sealed class CutoffCalculatorTests
{
    private readonly CapacityConfiguration _configuration =
        CapacityConfigurationLoader.Load(FindRepositoryFile("data", "capacity-config.json"));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CalculateCutoff_RejectsInvalidGrace(int grace)
    {
        if (grace == 0)
        {
            return;
        }

        var store = _configuration.Stores.Single(candidate => candidate.StoreId == "101");
        var carrier = _configuration.Carriers.Single(candidate => candidate.CarrierCode == "PARCEL");

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new CutoffCalculator().CalculateCutoff(store, carrier, new DateOnly(2026, 11, 23), grace));
    }

    [Fact]
    public void CutoffAndStagingUseStoreLocalSchedule()
    {
        var store = _configuration.Stores.Single(candidate => candidate.StoreId == "101");
        var carrier = _configuration.Carriers.Single(candidate => candidate.CarrierCode == "PARCEL");
        var calculator = new CutoffCalculator();

        var cutoff = calculator.CalculateCutoff(store, carrier, new DateOnly(2026, 11, 23));
        var staging = calculator.CalculateStagingDeadline(store, carrier, new DateOnly(2026, 11, 23));

        Assert.Equal(new DateTimeOffset(2026, 11, 23, 16, 0, 0, TimeSpan.Zero), cutoff);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 16, 30, 0, TimeSpan.Zero), staging);
    }

    [Fact]
    public void SharedComparison_AcceptsAtCutoffAndBeforeCutoff()
    {
        var cutoff = new DateTimeOffset(2026, 11, 23, 16, 0, 0, TimeSpan.Zero);
        var calculator = new CutoffCalculator();

        Assert.False(calculator.IsPastCutoff(cutoff, cutoff));
        Assert.False(calculator.IsPastCutoff(cutoff.AddSeconds(-1), cutoff));
        Assert.True(calculator.IsPastCutoff(cutoff.AddSeconds(1), cutoff));
    }

    [Fact]
    public void SharedComparison_TruncatesFractionalSeconds()
    {
        var cutoff = new DateTimeOffset(2026, 11, 23, 16, 0, 0, TimeSpan.Zero);
        var calculator = new CutoffCalculator();
        var atFraction = cutoff.AddTicks(5_000_000);

        Assert.False(calculator.IsPastCutoff(atFraction, cutoff));
    }

    [Fact]
    public void CalculateCutoff_AppliesZeroGraceByDefault()
    {
        var store = _configuration.Stores.Single(candidate => candidate.StoreId == "101");
        var carrier = _configuration.Carriers.Single(candidate => candidate.CarrierCode == "PARCEL");

        var cutoff = new CutoffCalculator().CalculateCutoff(
            store,
            carrier,
            new DateOnly(2026, 11, 23));

        Assert.Equal(new DateTimeOffset(2026, 11, 23, 16, 0, 0, TimeSpan.Zero), cutoff);
    }

    [Fact]
    public void EarlierDayMessageIsComparedAgainstShipDateCutoff()
    {
        var store = _configuration.Stores.Single(candidate => candidate.StoreId == "101");
        var carrier = _configuration.Carriers.Single(candidate => candidate.CarrierCode == "PARCEL");
        var calculator = new CutoffCalculator();
        var cutoff = calculator.CalculateCutoff(store, carrier, new DateOnly(2026, 11, 23));

        Assert.False(calculator.IsPastCutoff(
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            cutoff));
    }

    [Theory]
    [InlineData(2026, 10, 30, 15)]
    [InlineData(2026, 11, 2, 16)]
    public void CalculateCutoff_HandlesDetroitDst(
        int year,
        int month,
        int day,
        int expectedUtcHour)
    {
        var store = _configuration.Stores.Single(candidate => candidate.StoreId == "101");
        var carrier = _configuration.Carriers.Single(candidate => candidate.CarrierCode == "PARCEL");

        var cutoff = new CutoffCalculator().CalculateCutoff(
            store,
            carrier,
            new DateOnly(year, month, day));

        Assert.Equal(expectedUtcHour, cutoff.Hour);
    }

    private static string FindRepositoryFile(params string[] parts)
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var candidate = Path.Combine(
                new[] { directory.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("Could not locate repository fixture.");
    }
}
