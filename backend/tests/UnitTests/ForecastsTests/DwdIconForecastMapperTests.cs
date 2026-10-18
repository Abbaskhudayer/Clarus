using System.Text.Json;
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.WeatherApis.OpenMeteo;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar att DWD ICON:s prognoser mappas utan att vädervärden förändras
public class DwdIconForecastMapperTests
{
    private const long StartUnix = 1792188000;

    [Fact]
    public void Map_ValidResponse_CreatesCompleteSnapshot()
    {
        var raw = CreateRawResponse(CreateJson());
        var snapshot = new DwdIconForecastMapper().Map(raw);

        Assert.NotEqual(Guid.Empty, snapshot.Id);
        Assert.Equal(raw.Id, snapshot.RawWeatherApiResponseId);
        Assert.Equal("dwd-icon", snapshot.SourceKey);
        Assert.Equal(raw.RetrievedAtUtc, snapshot.RetrievedAtUtc);

        Assert.Equal(55.6050, snapshot.RequestedCoordinate.Latitude);
        Assert.Equal(13.0038, snapshot.RequestedCoordinate.Longitude);
        Assert.Equal(55.6, snapshot.ForecastCoordinate.Latitude);
        Assert.Equal(13.0, snapshot.ForecastCoordinate.Longitude);

        Assert.Null(snapshot.ForecastCreatedAtUtc);
        Assert.Null(snapshot.ForecastReferenceTimeUtc);

        Assert.Equal(2, snapshot.Values.Count);

        var first = snapshot.Values[0];
        var firstTime = DateTimeOffset.FromUnixTimeSeconds(StartUnix);

        Assert.Equal(firstTime, first.ValidAtUtc);
        Assert.Equal(10.5, first.TemperatureCelsius);
        Assert.Equal(3.4, first.WindSpeedMetersPerSecond);
        Assert.Equal(0.0, first.PrecipitationMillimeters);
        Assert.Equal(
            firstTime.AddHours(-1),
            first.PrecipitationIntervalStartUtc);

        var second = snapshot.Values[1];
        var secondTime = firstTime.AddHours(1);

        Assert.Equal(secondTime, second.ValidAtUtc);
        Assert.Equal(11.2, second.TemperatureCelsius);
        Assert.Equal(4.1, second.WindSpeedMetersPerSecond);
        Assert.Equal(0.4, second.PrecipitationMillimeters);
        Assert.Equal(
            firstTime,
            second.PrecipitationIntervalStartUtc);

        Assert.Contains("\"hourly\"", raw.RawJson);
    }

    [Fact]
    public void Map_Helsingborg_UsesReturnedGridCoordinates()
    {
        var json = CreateJson(
            latitude: 56.04,
            longitude: 12.699999);

        var snapshot = new DwdIconForecastMapper().Map(
            CreateRawResponse(
                json,
                requestedLatitude: 56.0465,
                requestedLongitude: 12.6945));

        Assert.Equal(56.0465, snapshot.RequestedCoordinate.Latitude);
        Assert.Equal(12.6945, snapshot.RequestedCoordinate.Longitude);
        Assert.Equal(56.04, snapshot.ForecastCoordinate.Latitude);
        Assert.Equal(12.699999, snapshot.ForecastCoordinate.Longitude);
    }

    [Fact]
    public void Map_MissingPrecipitation_PreservesNull()
    {
        var hourly = CreateHourly(
            precipitations: [null, 0.4]);

        var snapshot = new DwdIconForecastMapper().Map(
            CreateRawResponse(CreateJson(hourly: hourly)));

        Assert.Null(snapshot.Values[0].PrecipitationMillimeters);
        Assert.Null(snapshot.Values[0].PrecipitationIntervalStartUtc);

        Assert.Equal(10.5, snapshot.Values[0].TemperatureCelsius);
        Assert.Equal(3.4, snapshot.Values[0].WindSpeedMetersPerSecond);

        Assert.Equal(0.4, snapshot.Values[1].PrecipitationMillimeters);
    }

    [Fact]
    public void Map_MissingTemperatureAndWind_PreservesNull()
    {
        var hourly = CreateHourly(
            temperatures: [null, 11.2],
            windSpeeds: [null, 4.1]);

        var snapshot = new DwdIconForecastMapper().Map(
            CreateRawResponse(CreateJson(hourly: hourly)));

        Assert.Null(snapshot.Values[0].TemperatureCelsius);
        Assert.Null(snapshot.Values[0].WindSpeedMetersPerSecond);
        Assert.Equal(0.0, snapshot.Values[0].PrecipitationMillimeters);
        Assert.Equal(2, snapshot.Values.Count);
    }

    [Fact]
    public void Map_AllValuesMissingForOneHour_SkipsOnlyThatHour()
    {
        var hourly = CreateHourly(
            times:
            [
                StartUnix,
                StartUnix + 3600,
                StartUnix + 7200
            ],
            temperatures: [10.5, null, 12.3],
            precipitations: [0.0, null, 0.7],
            windSpeeds: [3.4, null, 4.5]);

        var snapshot = new DwdIconForecastMapper().Map(
            CreateRawResponse(CreateJson(hourly: hourly)));

        Assert.Equal(2, snapshot.Values.Count);

        var lastTime = DateTimeOffset.FromUnixTimeSeconds(
            StartUnix + 7200);

        Assert.Equal(lastTime, snapshot.Values[1].ValidAtUtc);
        Assert.Equal(12.3, snapshot.Values[1].TemperatureCelsius);
        Assert.Equal(0.7, snapshot.Values[1].PrecipitationMillimeters);

        // Nederbördsintervallet får inte utökas när en timme saknas
        Assert.Equal(
            lastTime.AddHours(-1),
            snapshot.Values[1].PrecipitationIntervalStartUtc);
    }

    [Fact]
    public void Map_AllWeatherValuesMissing_ThrowsInvalidDataException()
    {
        var hourly = CreateHourly(
            temperatures: [null, null],
            precipitations: [null, null],
            windSpeeds: [null, null]);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Fact]
    public void Map_DaylightSavingTransition_KeepsDistinctUtcTimes()
    {
        var firstTime = new DateTimeOffset(
            2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

        var hourly = CreateHourly(
            times:
            [
                firstTime.ToUnixTimeSeconds(),
                firstTime.AddHours(1).ToUnixTimeSeconds()
            ]);

        var snapshot = new DwdIconForecastMapper().Map(
            CreateRawResponse(CreateJson(hourly: hourly)));

        Assert.Equal(firstTime, snapshot.Values[0].ValidAtUtc);
        Assert.Equal(
            firstTime.AddHours(1),
            snapshot.Values[1].ValidAtUtc);

        Assert.Equal(
            TimeSpan.FromHours(1),
            snapshot.Values[1].ValidAtUtc -
            snapshot.Values[0].ValidAtUtc);
    }

    [Fact]
    public void Map_WrongSource_ThrowsArgumentException()
    {
        var raw = CreateRawResponse(
            CreateJson(),
            sourceKey: "smhi-snow");

        Assert.Throws<ArgumentException>(
            () => new DwdIconForecastMapper().Map(raw));
    }

    [Theory]
    [InlineData("{invalid-json}")]
    [InlineData("null")]
    public void Map_InvalidJson_ThrowsInvalidDataException(
        string json)
    {
        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(json)));
    }

    [Fact]
    public void Map_WrongTimezone_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(
                    CreateJson(timezone: "UTC"))));
    }

    [Theory]
    [InlineData("iso8601", "°C", "mm", "m/s")]
    [InlineData("unixtime", "°F", "mm", "m/s")]
    [InlineData("unixtime", "°C", "cm", "m/s")]
    [InlineData("unixtime", "°C", "mm", "km/h")]
    public void Map_InvalidUnits_ThrowsInvalidDataException(
        string timeUnit,
        string temperatureUnit,
        string precipitationUnit,
        string windUnit)
    {
        var units = new DwdIconForecastHourlyUnits
        {
            Time = timeUnit,
            Temperature2m = temperatureUnit,
            Precipitation = precipitationUnit,
            WindSpeed10m = windUnit
        };

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(
                    CreateJson(units: units))));
    }

    [Theory]
    [InlineData(91.0, 13.0)]
    [InlineData(55.6, 181.0)]
    public void Map_InvalidCoordinates_ThrowsInvalidDataException(
        double latitude,
        double longitude)
    {
        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(
                    CreateJson(
                        latitude: latitude,
                        longitude: longitude))));
    }

    [Fact]
    public void Map_MissingCoordinates_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(
                    CreateJson(latitude: null))));
    }

    [Fact]
    public void Map_EmptyTimeSeries_ThrowsInvalidDataException()
    {
        var hourly = CreateHourly(
            times: [],
            temperatures: [],
            precipitations: [],
            windSpeeds: []);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Theory]
    [InlineData("time")]
    [InlineData("temperature")]
    [InlineData("precipitation")]
    [InlineData("wind")]
    public void Map_MissingHourlyArray_ThrowsInvalidDataException(
        string missing)
    {
        var hourly = new DwdIconForecastHourly
        {
            Time = missing == "time"
                ? null
                : [StartUnix, StartUnix + 3600],

            Temperature2m = missing == "temperature"
                ? null
                : [10.5, 11.2],

            Precipitation = missing == "precipitation"
                ? null
                : [0.0, 0.4],

            WindSpeed10m = missing == "wind"
                ? null
                : [3.4, 4.1]
        };

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Fact]
    public void Map_DifferentArrayLengths_ThrowsInvalidDataException()
    {
        var hourly = CreateHourly(
            temperatures: [10.5]);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2)]
    public void Map_InvalidHourlyInterval_ThrowsInvalidDataException(
        int intervalHours)
    {
        var hourly = CreateHourly(
            times:
            [
                StartUnix,
                StartUnix + intervalHours * 3600L
            ]);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Fact]
    public void Map_InvalidUnixTimestamp_ThrowsInvalidDataException()
    {
        var hourly = CreateHourly(
            times: [long.MaxValue, long.MaxValue - 3600]);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Fact]
    public void Map_NegativePrecipitation_ThrowsInvalidDataException()
    {
        var hourly = CreateHourly(
            precipitations: [0.0, -0.4]);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    [Fact]
    public void Map_NegativeWindSpeed_ThrowsInvalidDataException()
    {
        var hourly = CreateHourly(
            windSpeeds: [3.4, -1.0]);

        Assert.Throws<InvalidDataException>(
            () => new DwdIconForecastMapper().Map(
                CreateRawResponse(CreateJson(hourly: hourly))));
    }

    private static RawWeatherApiResponse CreateRawResponse(
        string json,
        double requestedLatitude = 55.6050,
        double requestedLongitude = 13.0038,
        string sourceKey = "dwd-icon")
    {
        return new RawWeatherApiResponse(
            sourceKey,
            requestedLatitude,
            requestedLongitude,
            new Uri("https://api.open-meteo.com/v1/dwd-icon"),
            DateTimeOffset.Parse("2026-10-17T06:30:00Z"),
            json);
    }

    private static DwdIconForecastHourly CreateHourly(
        long[]? times = null,
        double?[]? temperatures = null,
        double?[]? precipitations = null,
        double?[]? windSpeeds = null)
    {
        return new DwdIconForecastHourly
        {
            Time = times ?? [StartUnix, StartUnix + 3600],
            Temperature2m = temperatures ?? [10.5, 11.2],
            Precipitation = precipitations ?? [0.0, 0.4],
            WindSpeed10m = windSpeeds ?? [3.4, 4.1]
        };
    }

    private static string CreateJson(
        DwdIconForecastHourly? hourly = null,
        DwdIconForecastHourlyUnits? units = null,
        double? latitude = 55.6,
        double? longitude = 13.0,
        string? timezone = "Europe/Stockholm")
    {
        var response = new DwdIconForecastResponse
        {
            Latitude = latitude,
            Longitude = longitude,
            UtcOffsetSeconds = 7200,
            Timezone = timezone,
            GenerationTimeMilliseconds = 2.5,
            Elevation = 11,

            HourlyUnits = units ?? new DwdIconForecastHourlyUnits
            {
                Time = "unixtime",
                Temperature2m = "°C",
                Precipitation = "mm",
                WindSpeed10m = "m/s"
            },

            Hourly = hourly ?? CreateHourly()
        };

        return JsonSerializer.Serialize(response);
    }
}
