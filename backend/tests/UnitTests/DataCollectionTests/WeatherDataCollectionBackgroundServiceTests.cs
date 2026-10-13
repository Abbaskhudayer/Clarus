
using Clarus.Worker.Scheduling;

namespace Clarus.UnitTests.DataCollectionTests;

public class WeatherDataCollectionBackgroundServiceTests
{
    private static readonly TimeZoneInfo SwedishTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    private static readonly TimeOnly CollectionTime = new(6, 30);

    [Fact]
    public void GetNextRunUtc_BeforeCollectionTime_ReturnsSameDay()
    {
        var nowUtc = new DateTimeOffset(
            2026, 10, 12, 4, 0, 0, TimeSpan.Zero);

        var result = WeatherDataCollectionBackgroundService
            .GetNextRunUtc(
                nowUtc,
                CollectionTime,
                SwedishTimeZone);

        Assert.Equal(
            new DateTimeOffset(
                2026, 10, 12, 4, 30, 0, TimeSpan.Zero),
            result);
    }

    [Fact]
    public void GetNextRunUtc_AfterCollectionTime_ReturnsNextDay()
    {
        var nowUtc = new DateTimeOffset(
            2026, 10, 12, 5, 0, 0, TimeSpan.Zero);

        var result = WeatherDataCollectionBackgroundService
            .GetNextRunUtc(
                nowUtc,
                CollectionTime,
                SwedishTimeZone);

        Assert.Equal(
            new DateTimeOffset(
                2026, 10, 13, 4, 30, 0, TimeSpan.Zero),
            result);
    }

    [Fact]
    public void GetNextRunUtc_AtCollectionTime_ReturnsNextDay()
    {
        var nowUtc = new DateTimeOffset(
            2026, 10, 12, 4, 30, 0, TimeSpan.Zero);

        var result = WeatherDataCollectionBackgroundService
            .GetNextRunUtc(
                nowUtc,
                CollectionTime,
                SwedishTimeZone);

        Assert.Equal(
            new DateTimeOffset(
                2026, 10, 13, 4, 30, 0, TimeSpan.Zero),
            result);
    }

    [Fact]
    public void GetNextRunUtc_WinterTimeChange_KeepsLocalCollectionTime()
    {
        var nowUtc = new DateTimeOffset(
            2026, 10, 24, 5, 0, 0, TimeSpan.Zero);

        var result = WeatherDataCollectionBackgroundService
            .GetNextRunUtc(
                nowUtc,
                CollectionTime,
                SwedishTimeZone);

        // Efter tidsomställningen motsvarar 06:30 svensk tid 05:30 UTC
        Assert.Equal(
            new DateTimeOffset(
                2026, 10, 25, 5, 30, 0, TimeSpan.Zero),
            result);
    }

    [Fact]
    public void GetNextRunUtc_SummerTimeChange_KeepsLocalCollectionTime()
    {
        var nowUtc = new DateTimeOffset(
            2027, 3, 27, 6, 0, 0, TimeSpan.Zero);

        var result = WeatherDataCollectionBackgroundService
            .GetNextRunUtc(
                nowUtc,
                CollectionTime,
                SwedishTimeZone);

        Assert.Equal(
            new DateTimeOffset(
                2027, 3, 28, 4, 30, 0, TimeSpan.Zero),
            result);
    }

    [Theory]
    [InlineData(2026, 10, 24, 4, 29, false)]
    [InlineData(2026, 10, 24, 4, 30, true)]
    [InlineData(2026, 10, 24, 5, 30, false)]
    [InlineData(2026, 10, 25, 4, 30, false)]
    [InlineData(2026, 10, 25, 5, 30, true)]
    [InlineData(2027, 3, 27, 5, 30, true)]
    [InlineData(2027, 3, 28, 4, 30, true)]
    [InlineData(2027, 3, 28, 5, 30, false)]
    public void IsWithinCollectionWindow_DaylightSavingTime_SelectsCorrectRun(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        bool expected)
    {
        var nowUtc = new DateTimeOffset(
            year,
            month,
            day,
            hour,
            minute,
            0,
            TimeSpan.Zero);

        var result = WeatherDataCollectionBackgroundService
            .IsWithinCollectionWindow(
                nowUtc,
                CollectionTime,
                SwedishTimeZone);

        Assert.Equal(expected, result);
    }
}
