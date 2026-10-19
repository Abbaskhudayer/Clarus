using System.Text.Json;
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.WeatherApis.Smhi;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar hur SMHI:s observationsdata omvandlas till domänmodeller
public class SmhiObservationMapperTests
{
    private static readonly DateTimeOffset ObservedAtUtc =
        new(2026, 10, 18, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset RetrievedAtUtc =
        new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, "6.8", 6.8, "celsius")]
    [InlineData(4, "3.2", 3.2, "meter per sekund")]
    [InlineData(7, "0.5", 0.5, "millimeter")]
    public void Map_ValidMeasurement_PreservesValueAndMetadata(
        int parameterId,
        string textValue,
        double expectedValue,
        string expectedUnit)
    {
        var rawResponse = CreateRawResponse(
            parameterId,
            CreateValues((ObservedAtUtc, textValue, "G")));

        var mapper = new SmhiObservationMapper();

        var observation = Assert.Single(
            mapper.Map(
                rawResponse,
                "Malmö",
                "52350",
                parameterId));

        Assert.NotEqual(Guid.Empty, observation.Id);
        Assert.Equal(
            rawResponse.Id,
            observation.RawWeatherApiResponseId);

        Assert.Equal("smhi-metobs", observation.SourceKey);
        Assert.Equal("Malmö", observation.LocationName);
        Assert.Equal("52350", observation.StationId);
        Assert.Equal("Malmö A", observation.StationName);
        Assert.Equal(parameterId, observation.ParameterId);
        Assert.Equal(expectedValue, observation.Value);
        Assert.Equal(expectedUnit, observation.Unit);
        Assert.Equal("G", observation.Quality);

        Assert.Equal(ObservedAtUtc, observation.ObservedAtUtc);
        Assert.Equal(RetrievedAtUtc, observation.RetrievedAtUtc);

        Assert.Equal(55.5715, observation.StationCoordinate.Latitude);
        Assert.Equal(13.0708, observation.StationCoordinate.Longitude);

        if (parameterId == 7)
        {
            Assert.True(observation.IntervalStartUtc.HasValue);

            Assert.Equal(
                ObservedAtUtc.AddHours(-1),
                observation.IntervalStartUtc.Value);
        }
        else
        {
            Assert.Null(observation.IntervalStartUtc);
        }
    }

    [Fact]
    public void Map_ZeroPrecipitation_IsPreservedAsZero()
    {
        var rawResponse = CreateRawResponse(
            7,
            CreateValues((ObservedAtUtc, "0.0", "G")));

        var observation = Assert.Single(
            new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                7));

        Assert.Equal(0.0, observation.Value);
        Assert.NotNull(observation.IntervalStartUtc);
    }

    [Fact]
    public void Map_QualityCodeY_IsPreserved()
    {
        var rawResponse = CreateRawResponse(
            7,
            CreateValues((ObservedAtUtc, "1.2", "Y")));

        var observation = Assert.Single(
            new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                7));

        Assert.Equal("Y", observation.Quality);
        Assert.Equal(1.2, observation.Value);
    }

    [Fact]
    public void Map_MultipleMeasurements_AreReturnedInSourceOrder()
    {
        var nextHour = ObservedAtUtc.AddHours(1);

        var rawResponse = CreateRawResponse(
            1,
            CreateValues(
                (ObservedAtUtc, "6.8", "G"),
                (nextHour, "7.1", "G")));

        var observations = new SmhiObservationMapper().Map(
            rawResponse,
            "Malmö",
            "52350",
            1);

        Assert.Equal(2, observations.Count);
        Assert.Equal(ObservedAtUtc, observations[0].ObservedAtUtc);
        Assert.Equal(nextHour, observations[1].ObservedAtUtc);
        Assert.Equal(6.8, observations[0].Value);
        Assert.Equal(7.1, observations[1].Value);
    }

    [Theory]
    [InlineData(1, "invalid")]
    [InlineData(1, "NaN")]
    [InlineData(4, "-1")]
    [InlineData(7, "-0.5")]
    public void Map_InvalidMeasurement_ThrowsInvalidDataException(
        int parameterId,
        string textValue)
    {
        var rawResponse = CreateRawResponse(
            parameterId,
            CreateValues((ObservedAtUtc, textValue, "G")));

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                parameterId));
    }

    [Fact]
    public void Map_DuplicateTimestamps_ThrowsInvalidDataException()
    {
        var rawResponse = CreateRawResponse(
            1,
            CreateValues(
                (ObservedAtUtc, "6.8", "G"),
                (ObservedAtUtc, "7.0", "G")));

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    [Fact]
    public void Map_WrongStation_ThrowsInvalidDataException()
    {
        var rawResponse = CreateRawResponse(
            1,
            CreateValues((ObservedAtUtc, "6.8", "G")),
            stationId: "62040");

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    [Fact]
    public void Map_WrongParameter_ThrowsInvalidDataException()
    {
        var rawResponse = CreateRawResponse(
            4,
            CreateValues((ObservedAtUtc, "3.2", "G")));

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    [Fact]
    public void Map_WrongPeriod_ThrowsInvalidDataException()
    {
        var rawResponse = CreateRawResponse(
            1,
            CreateValues((ObservedAtUtc, "6.8", "G")),
            period: "latest-months");

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    [Fact]
    public void Map_EmptyMeasurements_ThrowsInvalidDataException()
    {
        var rawResponse = CreateRawResponse(1, "[]");

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    [Fact]
    public void Map_NoValidStationPosition_ThrowsInvalidDataException()
    {
        var rawResponse = CreateRawResponse(
            1,
            CreateValues((ObservedAtUtc, "6.8", "G")),
            positionsJson: "[]");

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    [Fact]
    public void Map_InvalidJson_ThrowsInvalidDataException()
    {
        var rawResponse = new RawWeatherApiResponse(
            "smhi-metobs",
            55.5715,
            13.0708,
            new Uri("https://example.com/observations"),
            RetrievedAtUtc,
            "{invalid-json");

        Assert.Throws<InvalidDataException>(
            () => new SmhiObservationMapper().Map(
                rawResponse,
                "Malmö",
                "52350",
                1));
    }

    // Skapar ett representativt svar med samma struktur som SMHI:s API
    private static RawWeatherApiResponse CreateRawResponse(
        int parameterId,
        string valuesJson,
        string stationId = "52350",
        string period = "latest-day",
        string? positionsJson = null)
    {
        var unit = parameterId switch
        {
            1 => "celsius",
            4 => "meter per sekund",
            7 => "millimeter",
            _ => throw new ArgumentOutOfRangeException(
                nameof(parameterId))
        };

        var positions = positionsJson ??
            """
            [
              {
                "from": 0,
                "to": null,
                "height": 5,
                "latitude": 55.5715,
                "longitude": 13.0708
              }
            ]
            """;

        var json = $$"""
        {
          "parameter": {
            "key": "{{parameterId}}",
            "unit": "{{unit}}"
          },
          "station": {
            "key": "{{stationId}}",
            "name": "Malmö A"
          },
          "period": {
            "key": "{{period}}"
          },
          "position": {{positions}},
          "value": {{valuesJson}}
        }
        """;

        return new RawWeatherApiResponse(
            "smhi-metobs",
            55.5715,
            13.0708,
            new Uri("https://example.com/observations"),
            RetrievedAtUtc,
            json);
    }

    private static string CreateValues(
        params (DateTimeOffset Time, string Value, string Quality)[]
            measurements)
    {
        return JsonSerializer.Serialize(
            measurements.Select(measurement => new
            {
                date = measurement.Time.ToUnixTimeMilliseconds(),
                value = measurement.Value,
                quality = measurement.Quality
            }));
    }
}
