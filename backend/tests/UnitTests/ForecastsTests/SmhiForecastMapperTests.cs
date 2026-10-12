
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.WeatherApis.Smhi;

namespace Clarus.UnitTests.ForecastsTests;

public class SmhiForecastMapperTests
{
    private const string ValidJson = """
    {
        "createdTime": "2026-10-12T07:01:04Z",
        "referenceTime": "2026-10-12T06:45:00Z",
        "geometry": {
            "type": "Point",
            "coordinates": [12.984395, 55.614259]
        },
        "timeSeries": [
            {
                "time": "2026-10-12T07:00:00Z",
                "intervalParametersStartTime": "2026-10-12T06:00:00Z",
                "data": {
                    "air_temperature": 9.2,
                    "wind_speed": 6.3,
                    "precipitation_amount_mean_deterministic": 0
                }
            },
            {
                "time": "2026-10-15T00:00:00Z",
                "intervalParametersStartTime": "2026-10-14T18:00:00Z",
                "data": {
                    "air_temperature": 10.8,
                    "wind_speed": 2.9,
                    "precipitation_amount_mean_deterministic": 1.2
                }
            },
            {
                "time": "2026-10-15T12:00:00Z",
                "intervalParametersStartTime": "2026-10-15T00:00:00Z",
                "data": {
                    "air_temperature": 12.9,
                    "wind_speed": 5.8,
                    "precipitation_amount_mean_deterministic": 0.5
                }
            }
        ]
    }
    """;

    [Fact]
    public void Map_ValidResponse_CreatesCompleteSnapshot()
    {
        var raw = CreateRawResponse();
        var mapper = new SmhiForecastMapper();

        var snapshot = mapper.Map(raw);

        Assert.NotEqual(Guid.Empty, snapshot.Id);
        Assert.Equal(raw.Id, snapshot.RawWeatherApiResponseId);
        Assert.Equal("smhi-snow", snapshot.SourceKey);
        Assert.Equal(raw.RetrievedAtUtc, snapshot.RetrievedAtUtc);

        Assert.Equal(
            55.6050,
            snapshot.RequestedCoordinate.Latitude);

        Assert.Equal(
            13.0038,
            snapshot.RequestedCoordinate.Longitude);

        Assert.Equal(
            55.614259,
            snapshot.ForecastCoordinate.Latitude);

        Assert.Equal(
            12.984395,
            snapshot.ForecastCoordinate.Longitude);

        Assert.Equal(
            DateTimeOffset.Parse("2026-10-12T07:01:04Z"),
            snapshot.ForecastCreatedAtUtc);

        Assert.Equal(
            DateTimeOffset.Parse("2026-10-12T06:45:00Z"),
            snapshot.ForecastReferenceTimeUtc);

        Assert.Equal(3, snapshot.Values.Count);
    }

    [Fact]
    public void Map_ValidResponse_PreservesWeatherValues()
    {
        var snapshot = new SmhiForecastMapper()
            .Map(CreateRawResponse());

        var first = snapshot.Values[0];

        Assert.Equal(
            DateTimeOffset.Parse("2026-10-12T07:00:00Z"),
            first.ValidAtUtc);

        Assert.Equal(9.2, first.TemperatureCelsius);
        Assert.Equal(6.3, first.WindSpeedMetersPerSecond);
        Assert.Equal(0, first.PrecipitationMillimeters);

        var second = snapshot.Values[1];

        Assert.Equal(10.8, second.TemperatureCelsius);
        Assert.Equal(2.9, second.WindSpeedMetersPerSecond);
        Assert.Equal(1.2, second.PrecipitationMillimeters);
    }

    [Fact]
    public void Map_ValidResponse_PreservesDifferentIntervals()
    {
        var snapshot = new SmhiForecastMapper()
            .Map(CreateRawResponse());

        var first = snapshot.Values[0];
        var second = snapshot.Values[1];
        var third = snapshot.Values[2];

        Assert.Equal(
            TimeSpan.FromHours(1),
            first.ValidAtUtc -
                first.PrecipitationIntervalStartUtc!.Value);

        Assert.Equal(
            TimeSpan.FromHours(6),
            second.ValidAtUtc -
                second.PrecipitationIntervalStartUtc!.Value);

        Assert.Equal(
            TimeSpan.FromHours(12),
            third.ValidAtUtc -
                third.PrecipitationIntervalStartUtc!.Value);
    }

    [Fact]
    public void Map_WrongSource_ThrowsArgumentException()
    {
        var raw = CreateRawResponse(
            sourceKey: "met-norway");

        var mapper = new SmhiForecastMapper();

        Assert.Throws<ArgumentException>(
            () => mapper.Map(raw));
    }

    [Fact]
    public void Map_InvalidJson_ThrowsInvalidDataException()
    {
        var raw = CreateRawResponse(
            json: "{invalid-json}");

        var mapper = new SmhiForecastMapper();

        Assert.Throws<InvalidDataException>(
            () => mapper.Map(raw));
    }

    [Fact]
    public void Map_InvalidGeometry_ThrowsInvalidDataException()
    {
        var json = ValidJson.Replace(
            "\"type\": \"Point\"",
            "\"type\": \"Polygon\"",
            StringComparison.Ordinal);

        var mapper = new SmhiForecastMapper();

        Assert.Throws<InvalidDataException>(
            () => mapper.Map(CreateRawResponse(json: json)));
    }

    [Fact]
    public void Map_MissingPrecipitationInterval_ThrowsInvalidDataException()
    {
        var json = ValidJson.Replace(
            "\"intervalParametersStartTime\": \"2026-10-12T06:00:00Z\"",
            "\"intervalParametersStartTime\": null",
            StringComparison.Ordinal);

        var mapper = new SmhiForecastMapper();

        Assert.Throws<InvalidDataException>(
            () => mapper.Map(CreateRawResponse(json: json)));
    }

    [Fact]
    public void Map_NegativePrecipitation_ThrowsInvalidDataException()
    {
        var json = ValidJson.Replace(
            "\"precipitation_amount_mean_deterministic\": 1.2",
            "\"precipitation_amount_mean_deterministic\": -1.2",
            StringComparison.Ordinal);

        var mapper = new SmhiForecastMapper();

        Assert.Throws<InvalidDataException>(
            () => mapper.Map(CreateRawResponse(json: json)));
    }

    [Fact]
    public void Map_EmptyTimeSeries_ThrowsInvalidDataException()
    {
        const string json = """
        {
            "createdTime": "2026-10-12T07:01:04Z",
            "referenceTime": "2026-10-12T06:45:00Z",
            "geometry": {
                "type": "Point",
                "coordinates": [12.984395, 55.614259]
            },
            "timeSeries": []
        }
        """;

        var mapper = new SmhiForecastMapper();

        Assert.Throws<InvalidDataException>(
            () => mapper.Map(CreateRawResponse(json: json)));
    }

    [Fact]
    public void Map_MissingReferenceTime_ThrowsException()
    {
        var json = ValidJson.Replace(
            "\"referenceTime\": \"2026-10-12T06:45:00Z\"",
            "\"referenceTime\": null",
            StringComparison.Ordinal);

        var mapper = new SmhiForecastMapper();

        Assert.ThrowsAny<Exception>(
            () => mapper.Map(CreateRawResponse(json: json)));
    }

    private static RawWeatherApiResponse CreateRawResponse(
        string json = ValidJson,
        string sourceKey = "smhi-snow")
    {
        return new RawWeatherApiResponse(
            sourceKey,
            55.6050,
            13.0038,
            new Uri("https://example.com/forecast"),
            DateTimeOffset.Parse("2026-10-12T07:02:00Z"),
            json);
    }
}
