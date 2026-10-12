
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.UnitTests.ForecastsTests;

public class ForecastModelsTests
{
    [Fact]
    public void GeographicCoordinate_InvalidLatitude_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new GeographicCoordinate(91, 13.0038));
    }

    [Fact]
    public void GeographicCoordinate_InvalidLongitude_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new GeographicCoordinate(55.6050, 181));
    }

    [Fact]
    public void ForecastTimePoint_NegativePrecipitation_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => CreateTimePoint(-1));
    }

    [Fact]
    public void ForecastTimePoint_MissingPrecipitationInterval_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => new ForecastTimePoint(
                DateTimeOffset.Parse("2026-10-12T08:00:00Z"),
                null,
                10,
                4,
                0.5));
    }

    [Fact]
    public void ForecastSnapshot_SortsValuesByTime()
    {
        var earlier = CreateTimePoint(0);

        var later = new ForecastTimePoint(
            DateTimeOffset.Parse("2026-10-12T12:00:00Z"),
            DateTimeOffset.Parse("2026-10-12T11:00:00Z"),
            12,
            5,
            0.2);

        var snapshot = CreateSnapshot([later, earlier]);

        Assert.Equal(
            earlier.ValidAtUtc,
            snapshot.Values[0].ValidAtUtc);

        Assert.Equal(
            later.ValidAtUtc,
            snapshot.Values[1].ValidAtUtc);
    }

    [Fact]
    public void ForecastSnapshot_DuplicateTimes_Throws()
    {
        var first = CreateTimePoint(0);
        var second = CreateTimePoint(1);

        Assert.Throws<ArgumentException>(
            () => CreateSnapshot([first, second]));
    }

    [Fact]
    public void ForecastSnapshot_AllowsMissingOptionalSourceTimes()
    {
        var snapshot = CreateSnapshot([CreateTimePoint(0)]);

        Assert.Null(snapshot.ForecastCreatedAtUtc);
        Assert.Null(snapshot.ForecastReferenceTimeUtc);
    }

    private static ForecastTimePoint CreateTimePoint(
        double precipitation)
    {
        return new ForecastTimePoint(
            DateTimeOffset.Parse("2026-10-12T08:00:00Z"),
            DateTimeOffset.Parse("2026-10-12T07:00:00Z"),
            10,
            4,
            precipitation);
    }

    private static ForecastSnapshot CreateSnapshot(
        IReadOnlyList<ForecastTimePoint> values)
    {
        return new ForecastSnapshot(
            Guid.NewGuid(),
            "smhi-snow",
            new GeographicCoordinate(55.6050, 13.0038),
            new GeographicCoordinate(55.614259, 12.984395),
            DateTimeOffset.Parse("2026-10-12T07:02:00Z"),
            null,
            null,
            values);
    }
}
