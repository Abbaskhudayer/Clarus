using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.ForecastsTests;

public class ForecastObservationMatchingServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";
    private const double Latitude = 55.6050;
    private const double Longitude = 13.0038;

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private static readonly DateTimeOffset RetrievedAt =
        DateTimeOffset.Parse("2026-10-19T06:30:00+02:00");

    private static readonly DateTimeOffset ObservedAt =
        DateTimeOffset.Parse("2026-10-20T12:00:00+02:00");

    private static readonly DateOnly LastCompleteDate =
        new(2026, 10, 20);

    [Fact]
    public async Task GetMatchesAsync_AllSourcesAvailable_ReturnsThreeMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        var observation = CreateObservation(1, ObservedAt, 9.5);
        observations.Items.Add(observation);

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);
        Assert.All(matches, match =>
        {
            Assert.Equal(1, match.ParameterId);
            Assert.Equal(1, match.ForecastHorizonDays);
            Assert.Equal(ObservedAt, match.ObservedAtUtc);
            Assert.Equal(10, match.ForecastValue);
            Assert.Equal(9.5, match.ObservedValue);
            Assert.Equal(StationId, match.StationId);
            Assert.Equal([observation.Id], match.ObservationIds);
        });

        foreach (var sourceKey in SourceKeys)
        {
            Assert.Contains(matches, match => match.SourceKey == sourceKey);
        }
    }

    [Fact]
    public async Task GetMatchesAsync_MissingSource_ReturnsNoMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        forecasts.Items.RemoveAll(
            snapshot => snapshot.SourceKey == "dwd-icon");

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_DifferentForecastHour_ReturnsNoMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        foreach (var sourceKey in SourceKeys)
        {
            var forecastTime = sourceKey == "met-norway"
                ? ObservedAt.AddHours(1)
                : ObservedAt;

            forecasts.Items.Add(
                CreateSnapshot(sourceKey, RetrievedAt, forecastTime));
        }

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_SixHourPrecipitation_SkipsOnlyPrecipitation()
    {
        var (service, forecasts, observations) = CreateContext();

        foreach (var sourceKey in SourceKeys)
        {
            var intervalStart = sourceKey == "met-norway"
                ? ObservedAt.AddHours(-6)
                : ObservedAt.AddHours(-1);

            forecasts.Items.Add(
                CreateSnapshot(
                    sourceKey,
                    RetrievedAt,
                    ObservedAt,
                    precipitationIntervalStart: intervalStart));
        }

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));
        observations.Items.Add(CreateObservation(7, ObservedAt, 0));

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);
        Assert.All(matches, match => Assert.Equal(1, match.ParameterId));
    }

    [Fact]
    public async Task GetMatchesAsync_MatchingPrecipitationIntervals_AcceptsZero()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        var observation = CreateObservation(7, ObservedAt, 0);
        observations.Items.Add(observation);

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);
        Assert.All(matches, match =>
        {
            Assert.Equal(7, match.ParameterId);
            Assert.Equal(0, match.ForecastValue);
            Assert.Equal(0, match.ObservedValue);
            Assert.Equal(
                ObservedAt.AddHours(-1),
                match.IntervalStartUtc);
            Assert.Equal([observation.Id], match.ObservationIds);
        });
    }

    [Fact]
    public async Task GetMatchesAsync_SevenDayHorizon_ReturnsCorrectHorizon()
    {
        var (service, forecasts, observations) = CreateContext();

        var observedAt =
            DateTimeOffset.Parse("2026-10-26T12:00:00+01:00");

        AddForecasts(forecasts, RetrievedAt, observedAt);

        observations.Items.Add(CreateObservation(1, observedAt, 8));

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 26));

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
            Assert.Equal(7, match.ForecastHorizonDays));
    }

    [Fact]
    public async Task GetMatchesAsync_MultipleSnapshotsSameDay_UsesFirst()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        forecasts.Items.Add(
            CreateSnapshot(
                "smhi-snow",
                RetrievedAt.AddMinutes(30),
                ObservedAt,
                temperature: 15));

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        var smhiMatch = Assert.Single(
            matches, match => match.SourceKey == "smhi-snow");

        Assert.Equal(10, smhiMatch.ForecastValue);
        Assert.Equal(RetrievedAt, smhiMatch.ForecastRetrievedAtUtc);
    }

    [Fact]
    public async Task GetMatchesAsync_UnsupportedObservationQuality_ReturnsNoMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        observations.Items.Add(
            CreateObservation(1, ObservedAt, 9.5, quality: "Y"));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_HistoryQuery_IncludesEarlierForecastDays()
    {
        var (service, forecasts, _) = CreateContext();

        await GetMatchesAsync(service);

        Assert.Equal(3, forecasts.HistoryQueries.Count);

        var expectedFromUtc =
            DateTimeOffset.Parse("2026-09-13T22:00:00Z");

        Assert.All(forecasts.HistoryQueries, query =>
            Assert.Equal(expectedFromUtc, query.FromUtc));
    }

    [Fact]
    public async Task GetMatchesAsync_TemperatureAndWind_KeepHourlyMatching()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        var temperature = CreateObservation(1, ObservedAt, 9.5);
        var wind = CreateObservation(4, ObservedAt, 3.5);

        observations.Items.AddRange([temperature, wind]);

        var matches = await GetMatchesAsync(service);

        Assert.Equal(6, matches.Count);

        Assert.All(matches.Where(match => match.ParameterId == 1), match =>
        {
            Assert.Equal(10, match.ForecastValue);
            Assert.Equal(9.5, match.ObservedValue);
            Assert.Equal([temperature.Id], match.ObservationIds);
        });

        Assert.All(matches.Where(match => match.ParameterId == 4), match =>
        {
            Assert.Equal(4, match.ForecastValue);
            Assert.Equal(3.5, match.ObservedValue);
            Assert.Equal([wind.Id], match.ObservationIds);
        });
    }

    [Fact]
    public async Task GetMatchesAsync_MixedPrecipitationIntervals_SumsSixHours()
    {
        var (service, forecasts, observations) = CreateContext();

        var start =
            DateTimeOffset.Parse("2026-10-20T06:00:00+02:00");

        var end = start.AddHours(6);

        // SMHI använder 1 + 2 + 3 timmar
        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "smhi-snow",
            RetrievedAt,
            (start, start.AddHours(1), 0.2),
            (start.AddHours(1), start.AddHours(3), 0.3),
            (start.AddHours(3), end, 1.5)));

        // MET Norway använder en sextimmarsperiod
        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "met-norway",
            RetrievedAt,
            (start, end, 2.7)));

        // DWD ICON använder sex entimmesperioder
        forecasts.Items.Add(CreateHourlyPrecipitationSnapshot(
            "dwd-icon",
            RetrievedAt,
            start,
            6,
            0.25));

        var observedHours = AddPrecipitationObservations(
            observations,
            start,
            6,
            0.25);

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
        {
            Assert.Equal(7, match.ParameterId);
            Assert.Equal(start, match.IntervalStartUtc);
            Assert.Equal(end, match.ObservedAtUtc);
            Assert.Equal(1, match.ForecastHorizonDays);
            Assert.Equal(1.5, match.ObservedValue);
            Assert.Equal(
                observedHours.Select(item => item.Id),
                match.ObservationIds);
        });

        Assert.Equal(
            2.0,
            Assert.Single(matches, match =>
                match.SourceKey == "smhi-snow").ForecastValue,
            6);

        Assert.Equal(
            2.7,
            Assert.Single(matches, match =>
                match.SourceKey == "met-norway").ForecastValue,
            6);

        Assert.Equal(
            1.5,
            Assert.Single(matches, match =>
                match.SourceKey == "dwd-icon").ForecastValue,
            6);
    }

    [Fact]
    public async Task GetMatchesAsync_TwelveHourPrecipitation_UsesTwelveObservations()
    {
        var (service, forecasts, observations) = CreateContext();

        var start =
            DateTimeOffset.Parse("2026-10-26T06:00:00+01:00");

        var end = start.AddHours(12);

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "smhi-snow",
            RetrievedAt,
            (start, end, 1.8)));

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "met-norway",
            RetrievedAt,
            (start, start.AddHours(6), 0.5),
            (start.AddHours(6), end, 0.7)));

        forecasts.Items.Add(CreateHourlyPrecipitationSnapshot(
            "dwd-icon",
            RetrievedAt,
            start,
            12,
            0.1));

        var observedHours = AddPrecipitationObservations(
            observations,
            start,
            12,
            0.25);

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 26));

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
        {
            Assert.Equal(7, match.ParameterId);
            Assert.Equal(7, match.ForecastHorizonDays);
            Assert.Equal(start, match.IntervalStartUtc);
            Assert.Equal(end, match.ObservedAtUtc);
            Assert.Equal(3, match.ObservedValue);
            Assert.Equal(
                observedHours.Select(item => item.Id),
                match.ObservationIds);
        });

        Assert.Equal(
            1.8,
            Assert.Single(matches, match =>
                match.SourceKey == "smhi-snow").ForecastValue,
            6);

        Assert.Equal(
            1.2,
            Assert.Single(matches, match =>
                match.SourceKey == "met-norway").ForecastValue,
            6);

        Assert.Equal(
            1.2,
            Assert.Single(matches, match =>
                match.SourceKey == "dwd-icon").ForecastValue,
            6);
    }

    [Fact]
    public async Task GetMatchesAsync_PeriodCrossesMidnight_UsesStartDateForHorizon()
    {
        var (service, forecasts, observations) = CreateContext();

        var retrievedAt =
            DateTimeOffset.Parse("2026-10-21T06:30:00+02:00");

        var start =
            DateTimeOffset.Parse("2026-10-23T20:00:00+02:00");

        var end =
            DateTimeOffset.Parse("2026-10-24T02:00:00+02:00");

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "smhi-snow", retrievedAt, (start, end, 1)));

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "met-norway", retrievedAt, (start, end, 2)));

        forecasts.Items.Add(CreateHourlyPrecipitationSnapshot(
            "dwd-icon", retrievedAt, start, 6, 0.5));

        AddPrecipitationObservations(
            observations,
            start,
            6,
            0.25);

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 24));

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
        {
            Assert.Equal(2, match.ForecastHorizonDays);
            Assert.Equal(start, match.IntervalStartUtc);
            Assert.Equal(end, match.ObservedAtUtc);
            Assert.Equal(6, match.ObservationIds.Count);
        });
    }

    [Fact]
    public async Task GetMatchesAsync_PeriodEndsAtMidnight_IncludesLastObservation()
    {
        var (service, forecasts, observations) = CreateContext();

        var start =
            DateTimeOffset.Parse("2026-10-20T23:00:00+02:00");

        var end =
            DateTimeOffset.Parse("2026-10-21T00:00:00+02:00");

        foreach (var sourceKey in SourceKeys)
        {
            forecasts.Items.Add(CreatePrecipitationSnapshot(
                sourceKey,
                RetrievedAt,
                (start, end, 0.4)));
        }

        var observation = CreateObservation(7, end, 0.3);
        observations.Items.Add(observation);

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
        {
            Assert.Equal(1, match.ForecastHorizonDays);
            Assert.Equal(start, match.IntervalStartUtc);
            Assert.Equal(end, match.ObservedAtUtc);
            Assert.Equal([observation.Id], match.ObservationIds);
            Assert.Equal(0.3, match.ObservedValue);
        });
    }

    [Fact]
    public async Task GetMatchesAsync_WinterTimeChange_UsesUtcHoursWithoutDuplicates()
    {
        var (service, forecasts, observations) = CreateContext();

        var retrievedAt =
            DateTimeOffset.Parse("2026-10-24T06:30:00+02:00");

        // Sex verkliga timmar, trots att svensk klocktid upprepar 02:00
        var start =
            DateTimeOffset.Parse("2026-10-24T22:00:00Z");

        var end =
            DateTimeOffset.Parse("2026-10-25T04:00:00Z");

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "smhi-snow", retrievedAt, (start, end, 1)));

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "met-norway", retrievedAt, (start, end, 2)));

        forecasts.Items.Add(CreateHourlyPrecipitationSnapshot(
            "dwd-icon", retrievedAt, start, 6, 0.2));

        var observedHours = AddPrecipitationObservations(
            observations,
            start,
            6,
            0.25);

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 25));

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
        {
            Assert.Equal(1, match.ForecastHorizonDays);
            Assert.Equal(start, match.IntervalStartUtc);
            Assert.Equal(end, match.ObservedAtUtc);
            Assert.Equal(1.5, match.ObservedValue);
            Assert.Equal(
                observedHours.Select(item => item.Id),
                match.ObservationIds);
        });
    }

    [Fact]
    public async Task GetMatchesAsync_MissingObservationHour_RejectsPeriod()
    {
        var (service, forecasts, observations) = CreateContext();

        var start = ObservedAt.AddHours(-6);

        foreach (var sourceKey in SourceKeys)
        {
            forecasts.Items.Add(CreatePrecipitationSnapshot(
                sourceKey,
                RetrievedAt,
                (start, ObservedAt, 1)));
        }

        var observedHours = AddPrecipitationObservations(
            observations,
            start,
            6);

        observations.Items.Remove(observedHours[3]);

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_InvalidObservationQuality_RejectsPeriod()
    {
        var (service, forecasts, observations) = CreateContext();

        var start = ObservedAt.AddHours(-6);

        foreach (var sourceKey in SourceKeys)
        {
            forecasts.Items.Add(CreatePrecipitationSnapshot(
                sourceKey,
                RetrievedAt,
                (start, ObservedAt, 1)));
        }

        AddPrecipitationObservations(
            observations,
            start,
            6);

        observations.Items[3] = CreateObservation(
            7,
            start.AddHours(4),
            0.25,
            quality: "Y");

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_MissingForecastInterval_RejectsPeriod()
    {
        var (service, forecasts, observations) = CreateContext();

        var start = ObservedAt.AddHours(-6);

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "smhi-snow",
            RetrievedAt,
            (start, ObservedAt, 1)));

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "met-norway",
            RetrievedAt,
            (start, ObservedAt, 1)));

        // DWD saknar en timme mitt i perioden
        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "dwd-icon",
            RetrievedAt,
            (start, start.AddHours(1), 0.2),
            (start.AddHours(2), ObservedAt, 0.8)));

        AddPrecipitationObservations(
            observations,
            start,
            6);

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_OverlappingForecastIntervals_RejectsPeriod()
    {
        var (service, forecasts, observations) = CreateContext();

        var start = ObservedAt.AddHours(-6);

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "smhi-snow",
            RetrievedAt,
            (start, ObservedAt, 1)));

        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "met-norway",
            RetrievedAt,
            (start, ObservedAt, 1)));

        // Två prognosintervall överlappar med en timme
        forecasts.Items.Add(CreatePrecipitationSnapshot(
            "dwd-icon",
            RetrievedAt,
            (start, start.AddHours(4), 0.6),
            (start.AddHours(3), ObservedAt, 0.5)));

        AddPrecipitationObservations(
            observations,
            start,
            6);

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_DuplicateObservationHour_RejectsPeriod()
    {
        var (service, forecasts, observations) = CreateContext();

        var start = ObservedAt.AddHours(-6);

        foreach (var sourceKey in SourceKeys)
        {
            forecasts.Items.Add(CreatePrecipitationSnapshot(
                sourceKey,
                RetrievedAt,
                (start, ObservedAt, 1)));
        }

        AddPrecipitationObservations(
            observations,
            start,
            6);

        // Samma mättidpunkt får inte räknas två gånger
        observations.Items.Add(CreateObservation(
            7,
            start.AddHours(3),
            0.25));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_OverlappingPeriodsAcrossDays_DoesNotReuseObservationHours()
    {
        var (service, forecasts, observations) = CreateContext();

        var firstStart =
            DateTimeOffset.Parse("2026-10-20T23:00:00+02:00");

        var firstEnd = firstStart.AddHours(6);
        var secondStart = firstStart.AddHours(3);
        var secondEnd = secondStart.AddHours(6);
        var thirdEnd = secondEnd.AddHours(2);

        var firstRetrievedAt =
            DateTimeOffset.Parse("2026-10-19T06:30:00+02:00");

        var secondRetrievedAt =
            DateTimeOffset.Parse("2026-10-20T06:30:00+02:00");

        foreach (var sourceKey in SourceKeys)
        {
            forecasts.Items.Add(CreatePrecipitationSnapshot(
                sourceKey,
                firstRetrievedAt,
                (firstStart, firstEnd, 1.5)));

            forecasts.Items.Add(CreatePrecipitationSnapshot(
                sourceKey,
                secondRetrievedAt,
                (secondStart, secondEnd, 1.5),
                (secondEnd, thirdEnd, 0.5)));
        }

        AddPrecipitationObservations(
            observations,
            firstStart,
            11);

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 21));

        var precipitationMatches = matches
            .Where(match =>
                match.ParameterId == 7 &&
                match.ForecastHorizonDays == 1)
            .ToArray();

        Assert.Equal(6, precipitationMatches.Length);

        foreach (var sourceKey in SourceKeys)
        {
            var sourceMatches = precipitationMatches
                .Where(match => match.SourceKey == sourceKey)
                .OrderBy(match => match.IntervalStartUtc)
                .ToArray();

            Assert.Equal(2, sourceMatches.Length);

            Assert.Equal(
                firstStart,
                sourceMatches[0].IntervalStartUtc);

            Assert.Equal(
                firstEnd,
                sourceMatches[0].ObservedAtUtc);

            Assert.Equal(
                secondEnd,
                sourceMatches[1].IntervalStartUtc);

            Assert.Equal(
                thirdEnd,
                sourceMatches[1].ObservedAtUtc);

            Assert.Empty(
                sourceMatches[0].ObservationIds.Intersect(
                    sourceMatches[1].ObservationIds));
        }

        Assert.DoesNotContain(precipitationMatches, match =>
            match.IntervalStartUtc == secondStart &&
            match.ObservedAtUtc == secondEnd);
    }

    private static (
        ForecastObservationMatchingService Service,
        FakeForecastRepository Forecasts,
        FakeObservationRepository Observations) CreateContext()
    {
        var forecasts = new FakeForecastRepository();
        var observations = new FakeObservationRepository();

        var timeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

        var service = new ForecastObservationMatchingService(
            forecasts,
            observations,
            timeZone);

        return (service, forecasts, observations);
    }

    private static Task<IReadOnlyList<Clarus.Application.Models.ForecastObservationMatch>>
        GetMatchesAsync(ForecastObservationMatchingService service)
    {
        return service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            LastCompleteDate);
    }

    private static void AddForecasts(
        FakeForecastRepository repository,
        DateTimeOffset retrievedAt,
        DateTimeOffset validAt)
    {
        foreach (var sourceKey in SourceKeys)
        {
            repository.Items.Add(
                CreateSnapshot(sourceKey, retrievedAt, validAt));
        }
    }

    private static ForecastSnapshot CreateSnapshot(
        string sourceKey,
        DateTimeOffset retrievedAt,
        DateTimeOffset validAt,
        double? temperature = 10,
        DateTimeOffset? precipitationIntervalStart = null)
    {
        var coordinate = new GeographicCoordinate(
            Latitude,
            Longitude);

        var timePoint = new ForecastTimePoint(
            validAt,
            precipitationIntervalStart ?? validAt.AddHours(-1),
            temperature,
            4,
            0);

        return new ForecastSnapshot(
            Guid.NewGuid(),
            sourceKey,
            coordinate,
            coordinate,
            retrievedAt,
            null,
            null,
            [timePoint]);
    }

    // Skapar en prognos med nederbörd för angivna tidsperioder
    private static ForecastSnapshot CreatePrecipitationSnapshot(
        string sourceKey,
        DateTimeOffset retrievedAt,
        params (DateTimeOffset Start, DateTimeOffset End, double Amount)[] periods)
    {
        var coordinate = new GeographicCoordinate(
            Latitude,
            Longitude);

        var timePoints = periods
            .Select(period => new ForecastTimePoint(
                period.End,
                period.Start,
                null,
                null,
                period.Amount))
            .ToArray();

        return new ForecastSnapshot(
            Guid.NewGuid(),
            sourceKey,
            coordinate,
            coordinate,
            retrievedAt,
            null,
            null,
            timePoints);
    }

    // Skapar en prognos med timvis nederbörd för angivna tidsperioder
    private static ForecastSnapshot CreateHourlyPrecipitationSnapshot(
        string sourceKey,
        DateTimeOffset retrievedAt,
        DateTimeOffset start,
        int hours,
        double amountPerHour)
    {
        var periods = Enumerable.Range(0, hours)
            .Select(hour => (
                Start: start.AddHours(hour),
                End: start.AddHours(hour + 1),
                Amount: amountPerHour))
            .ToArray();

        return CreatePrecipitationSnapshot(
            sourceKey,
            retrievedAt,
            periods);
    }

    // Lägger till nederbördsobservationer i det falska observationsarkivet
    private static WeatherObservation[] AddPrecipitationObservations(
        FakeObservationRepository repository,
        DateTimeOffset start,
        int hours,
        double amountPerHour = 0.25)
    {
        var observations = Enumerable.Range(0, hours)
            .Select(hour => CreateObservation(
                7,
                start.AddHours(hour + 1),
                amountPerHour))
            .ToArray();

        repository.Items.AddRange(observations);

        return observations;
    }

    // Skapar en enskild observation med angivna parametrar
    private static WeatherObservation CreateObservation(
        int parameterId,
        DateTimeOffset observedAt,
        double value,
        string quality = "G")
    {
        var intervalStart = parameterId == 7
            ? observedAt.AddHours(-1)
            : (DateTimeOffset?)null;

        var unit = parameterId switch
        {
            1 => "celsius",
            4 => "meter per sekund",
            7 => "millimeter",
            _ => throw new ArgumentOutOfRangeException(nameof(parameterId))
        };

        return new WeatherObservation(
            Guid.NewGuid(),
            "smhi-metobs",
            LocationName,
            StationId,
            "Malmö A",
            new GeographicCoordinate(55.5715, 13.0708),
            parameterId,
            observedAt,
            intervalStart,
            value,
            unit,
            quality,
            observedAt.AddDays(1));
    }

    // Simulerar hämtning av historiska prognoser
    private class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> Items { get; } = [];

        public List<(DateTimeOffset FromUtc, DateTimeOffset ToUtc)>
            HistoryQueries { get; } = [];

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            HistoryQueries.Add((fromUtc, toUtc));

            IReadOnlyList<ForecastSnapshot> result = Items
                .Where(snapshot =>
                    snapshot.SourceKey == sourceKey &&
                    snapshot.RequestedCoordinate.Latitude == requestedLatitude &&
                    snapshot.RequestedCoordinate.Longitude == requestedLongitude &&
                    snapshot.RetrievedAtUtc >= fromUtc &&
                    snapshot.RetrievedAtUtc <= toUtc)
                .ToArray();

            return Task.FromResult(result);
        }

        public Task SaveAsync(
            ForecastSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ForecastSnapshot?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(
            Guid rawWeatherApiResponseId,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ForecastSnapshot?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    // Simulerar observationshistoriken utan att ansluta till MongoDB
    private class FakeObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> Items { get; } = [];

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<WeatherObservation> result = Items
                .Where(observation =>
                    observation.StationId == stationId &&
                    observation.ParameterId == parameterId &&
                    observation.ObservedAtUtc >= fromUtc &&
                    observation.ObservedAtUtc <= toUtc)
                .ToArray();

            return Task.FromResult(result);
        }

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
