using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Configuration;
using Clarus.Worker.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace Clarus.UnitTests.DataCollectionTests;

public class ForecastEvaluationJobTests
{
    [Fact]
    public async Task BackfillAsync_ProcessesHistoricalBatchesAndCanRepeat()
    {
        var forecasts = new EmptyForecastRepository();
        var observations = new EmptyObservationRepository();
        var accuracy = new MemoryAccuracyRepository();
        var comparisons = new MemoryComparisonRepository();
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var timeProvider = new FixedTimeProvider(
            new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        var matching = new ForecastObservationMatchingService(
            forecasts, observations, timeZone);
        var evaluation = new ForecastEvaluationService(
            matching,
            new AccuracyHistoryService(
                matching, new ForecastAccuracyScoringService(),
                timeProvider, timeZone),
            new ForecastComparisonService(matching, timeProvider, timeZone),
            accuracy, comparisons, timeProvider);

        var locations = new[]
        {
            new WeatherLocationOptions
            {
                Name = "Malmö", Latitude = 55.605, Longitude = 13.0038
            }
        };
        var stations = new[]
        {
            new SmhiObservationStationOptions
            {
                Name = "Malmö", StationId = "52350",
                Latitude = 55.5715, Longitude = 13.0708
            }
        };
        var evaluationJob = new ForecastEvaluationJob(
            evaluation, locations, stations, timeProvider, timeZone,
            NullLogger<ForecastEvaluationJob>.Instance);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Backfill:FirstDate"] = "2026-11-01",
                ["Backfill:LastDate"] = "2026-11-08",
                ["Backfill:Locations"] = "malmö"
            })
            .Build();
        var backfill = new ForecastBackfillJob(
            evaluation, evaluationJob, timeProvider, timeZone,
            configuration, NullLogger<ForecastBackfillJob>.Instance);

        await backfill.RunAsync();

        var publication = await accuracy.GetPublicationAsync("Malmö", "52350");
        Assert.NotNull(publication);
        Assert.Equal(8, publication.ComparisonRevisions.Count);
        Assert.Empty(publication.AccuracyRevisions);
        Assert.Equal(5, publication.ContextRevisions.Count);
        Assert.Equal(8 * 7, comparisons.StagedCount);
        Assert.Equal(5, accuracy.StagedCount);

        await backfill.RunAsync();

        Assert.Equal(publication.Revision,
            (await accuracy.GetPublicationAsync("Malmö", "52350"))!.Revision);
        Assert.Equal(8 * 7, comparisons.StagedCount);
        Assert.Equal(5, accuracy.StagedCount);
    }

    [Fact]
    public async Task RunAfterCollectionAsync_RequiresCompleteCollectionAndUsesSwedishDate()
    {
        var forecasts = new EmptyForecastRepository();
        var observations = new EmptyObservationRepository();
        var accuracy = new MemoryAccuracyRepository();
        var comparisons = new MemoryComparisonRepository();
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var timeProvider = new FixedTimeProvider(
            new DateTimeOffset(2026, 10, 25, 23, 30, 0, TimeSpan.Zero));
        var matching = new ForecastObservationMatchingService(
            forecasts, observations, timeZone);

        var evaluation = new ForecastEvaluationService(
            matching,
            new AccuracyHistoryService(
                matching, new ForecastAccuracyScoringService(),
                timeProvider, timeZone),
            new ForecastComparisonService(matching, timeProvider, timeZone),
            accuracy,
            comparisons,
            timeProvider);

        var locations = new[]
        {
            new WeatherLocationOptions
            {
                Name = "Malmö", Latitude = 55.605, Longitude = 13.0038
            }
        };

        var stations = new[]
        {
            new SmhiObservationStationOptions
            {
                Name = "Malmö", StationId = "52350",
                Latitude = 55.5715, Longitude = 13.0708
            }
        };

        var job = new ForecastEvaluationJob(
            evaluation, locations, stations, timeProvider, timeZone,
            NullLogger<ForecastEvaluationJob>.Instance);

        Assert.False(await job.RunAfterCollectionAsync((2, 1, 0)));
        Assert.False(await job.RunAfterCollectionAsync((0, 0, 3)));
        Assert.Null(await accuracy.GetPublicationAsync("Malmö", "52350"));

        Assert.True(await job.RunAfterCollectionAsync((3, 0, 0)));

        var publication = await accuracy.GetPublicationAsync("Malmö", "52350");
        Assert.NotNull(publication);

        var weatherDate = new DateOnly(2026, 10, 25);
        Assert.Empty(publication.AccuracyRevisions);
        Assert.Equal(5, publication.ContextRevisions.Count);
        Assert.Single(publication.ComparisonRevisions);
        Assert.Equal(7, comparisons.StagedCount);

        var reader = new PublishedEvaluationReader(
            accuracy, comparisons, timeProvider, timeZone);
        Assert.NotNull(await reader.GetAccuracyAsync(
            "Malmö", "52350", weatherDate, CancellationToken.None));
        foreach (var days in new[] { 7, 14, 21, 30 })
        {
            var history = await reader.GetHistoryAsync(
                "Malmö", "52350", days, weatherDate, CancellationToken.None);
            Assert.Equal(days * 21, history!.Results.Count);
        }
        Assert.NotNull(await reader.GetComparisonAsync(
            "Malmö", "52350", weatherDate, 7, CancellationToken.None));
        Assert.Null(await reader.GetAccuracyAsync(
            "Malmö", "52350", weatherDate.AddDays(-1),
            CancellationToken.None));
        Assert.Null(await reader.GetHistoryAsync(
            "Malmö", "52350", 7, weatherDate.AddDays(-1),
            CancellationToken.None));

        Assert.True(await job.RunAfterCollectionAsync((3, 0, 0)));
        Assert.Equal(publication.Revision,
            (await accuracy.GetPublicationAsync("Malmö", "52350"))!.Revision);
        Assert.Equal(5, accuracy.StagedCount);
        Assert.Equal(7, comparisons.StagedCount);

        timeProvider.UtcNow = new DateTimeOffset(
            2026, 10, 26, 23, 30, 0, TimeSpan.Zero);
        Assert.True(await job.RunAfterCollectionAsync((3, 0, 0)));
        var nextPublication = await accuracy.GetPublicationAsync("Malmö", "52350");
        Assert.NotNull(nextPublication);
        Assert.Equal(5, nextPublication.ContextRevisions.Count);
        Assert.Equal(publication.ContextRevisions,
            nextPublication.PreviousContextRevisions);
        Assert.Equal(2, nextPublication.ComparisonRevisions.Count);
    }

    [Fact]
    public async Task EvaluationContexts_MatchLegacyEndpointsAcrossDateBoundary()
    {
        var forecasts = new EmptyForecastRepository();
        var observations = new EmptyObservationRepository();
        var accuracy = new MemoryAccuracyRepository();
        var comparisons = new MemoryComparisonRepository();
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var timeProvider = new FixedTimeProvider(
            new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var locations = new[]
        {
            new ForecastEvaluationLocation("Malmö", "52350",
                new GeographicCoordinate(55.605, 13.0038)),
            new ForecastEvaluationLocation("Helsingborg", "62040",
                new GeographicCoordinate(56.0465, 12.6945))
        };
        foreach (var location in locations)
        {
            AddBoundaryData(forecasts, observations, location);
        }

        var matching = new ForecastObservationMatchingService(
            forecasts, observations, timeZone);
        var scoring = new ForecastAccuracyScoringService();
        var history = new AccuracyHistoryService(
            matching, scoring, timeProvider, timeZone);
        var comparison = new ForecastComparisonService(
            matching, timeProvider, timeZone);
        var ranking = new SourceRankingService(
            matching, scoring, timeProvider, timeZone);
        var evaluation = new ForecastEvaluationService(
            matching, history, comparison, accuracy, comparisons, timeProvider);
        var lastDate = new DateOnly(2026, 11, 29);
        var boundaryDate = new DateOnly(2026, 10, 24);
        await evaluation.EvaluateAsync(locations, boundaryDate,
            boundaryDate, lastDate);
        var reader = new PublishedEvaluationReader(
            accuracy, comparisons, timeProvider, timeZone);

        foreach (var location in locations)
        {
            var expectedRankings = await ranking.GetAllRankingsAsync(
                location.LocationName, location.StationId,
                location.RequestedCoordinate);
            var savedRanking = await reader.GetAccuracyAsync(
                location.LocationName, location.StationId,
                lastDate, CancellationToken.None);
            Assert.NotNull(savedRanking);
            foreach (var expected in expectedRankings)
            {
                foreach (var entry in expected.Rankings)
                {
                    var actual = Assert.Single(savedRanking.Results, result =>
                        result.ForecastHorizonDays == expected.ForecastHorizonDays &&
                        result.SourceKey == entry.Accuracy.SourceKey);
                    Assert.Equal(JsonSerializer.Serialize(entry.Accuracy),
                        JsonSerializer.Serialize(actual));
                }
            }

            foreach (var days in new[] { 7, 14, 21, 30 })
            {
                var saved = await reader.GetHistoryAsync(
                    location.LocationName, location.StationId,
                    days, lastDate, CancellationToken.None);
                Assert.NotNull(saved);
                foreach (var horizon in Enumerable.Range(1, 7))
                {
                    var expected = await history.GetHistoryAsync(
                        location.LocationName, location.StationId,
                        location.RequestedCoordinate, horizon, days);
                    foreach (var point in expected.Points)
                    {
                        var actual = Assert.Single(saved.Results, result =>
                            result.LastObservationDate == point.WindowEndDate &&
                            result.ForecastHorizonDays == horizon &&
                            result.SourceKey == point.SourceKey);
                        Assert.Equal(point.TotalScore, actual.TotalScore);
                        Assert.Equal(point.TotalScoreUnavailableReason,
                            actual.TotalScoreUnavailableReason);
                        Assert.Equal(point.TemperatureScore,
                            actual.Temperature.AccuracyScore);
                        Assert.Equal(point.WindScore,
                            actual.Wind.AccuracyScore);
                        Assert.Equal(point.PrecipitationScore,
                            actual.Precipitation.AccuracyScore);
                        Assert.Equal(point.PrecipitationComparisonCount,
                            actual.Precipitation.ComparisonCount);
                        Assert.Equal(point.TemperatureComparisonCount,
                            actual.Temperature.ComparisonCount);
                        Assert.Equal(point.WindComparisonCount,
                            actual.Wind.ComparisonCount);
                    }
                }
            }

            foreach (var horizon in Enumerable.Range(1, 7))
            {
                var expected = await comparison.GetComparisonsAsync(
                    location.LocationName, location.StationId,
                    location.RequestedCoordinate, horizon, boundaryDate);
                var saved = await reader.GetComparisonAsync(
                    location.LocationName, location.StationId,
                    boundaryDate, horizon, CancellationToken.None);
                Assert.NotNull(saved);
                Assert.Equal(JsonSerializer.Serialize(expected.Matches),
                    JsonSerializer.Serialize(saved.Matches));
            }

            var longMatches = await matching.GetMatchesAsync(
                location.LocationName, location.StationId,
                location.RequestedCoordinate.Latitude,
                location.RequestedCoordinate.Longitude,
                new DateOnly(2026, 10, 2), lastDate);
            var shortMatches = await matching.GetMatchesAsync(
                location.LocationName, location.StationId,
                location.RequestedCoordinate.Latitude,
                location.RequestedCoordinate.Longitude,
                boundaryDate, lastDate);
            Assert.Equal(6, shortMatches.Count(match =>
                match.ForecastHorizonDays == 2 && match.ParameterId == 7 &&
                match.IntervalStartUtc is not null &&
                match.IntervalStartUtc.Value.UtcDateTime >=
                    new DateTime(2026, 10, 23, 22, 0, 0, DateTimeKind.Utc) &&
                match.IntervalStartUtc.Value.UtcDateTime <
                    new DateTime(2026, 10, 24, 0, 0, 0, DateTimeKind.Utc)));
            Assert.DoesNotContain(longMatches, match =>
                match.ForecastHorizonDays == 2 && match.ParameterId == 7 &&
                match.IntervalStartUtc is not null &&
                match.IntervalStartUtc.Value.UtcDateTime >=
                    new DateTime(2026, 10, 23, 22, 0, 0, DateTimeKind.Utc) &&
                match.IntervalStartUtc.Value.UtcDateTime <
                    new DateTime(2026, 10, 24, 0, 0, 0, DateTimeKind.Utc));
        }

        var splitAccuracy = new MemoryAccuracyRepository();
        var splitComparisons = new MemoryComparisonRepository();
        var split = new ForecastEvaluationService(matching, history, comparison,
            splitAccuracy, splitComparisons, timeProvider);
        var firstBlock = boundaryDate.AddDays(-1);
        await split.EvaluateAsync(locations, firstBlock, firstBlock, lastDate);
        await split.EvaluateAsync(locations, boundaryDate, boundaryDate, lastDate);

        var togetherAccuracy = new MemoryAccuracyRepository();
        var togetherComparisons = new MemoryComparisonRepository();
        var together = new ForecastEvaluationService(matching, history, comparison,
            togetherAccuracy, togetherComparisons, timeProvider);
        await together.EvaluateAsync(locations, firstBlock, boundaryDate, lastDate);
        var splitReader = new PublishedEvaluationReader(
            splitAccuracy, splitComparisons, timeProvider, timeZone);
        var togetherReader = new PublishedEvaluationReader(
            togetherAccuracy, togetherComparisons, timeProvider, timeZone);

        foreach (var location in locations)
        {
            var splitRanking = await splitReader.GetAccuracyAsync(
                location.LocationName, location.StationId,
                lastDate, CancellationToken.None);
            var togetherRanking = await togetherReader.GetAccuracyAsync(
                location.LocationName, location.StationId,
                lastDate, CancellationToken.None);
            Assert.Equal(JsonSerializer.Serialize(splitRanking!.Results),
                JsonSerializer.Serialize(togetherRanking!.Results));
            foreach (var days in new[] { 7, 14, 21, 30 })
            {
                var a = await splitReader.GetHistoryAsync(
                    location.LocationName, location.StationId,
                    days, lastDate, CancellationToken.None);
                var b = await togetherReader.GetHistoryAsync(
                    location.LocationName, location.StationId,
                    days, lastDate, CancellationToken.None);
                Assert.Equal(JsonSerializer.Serialize(a!.Results),
                    JsonSerializer.Serialize(b!.Results));
            }
            foreach (var date in new[] { firstBlock, boundaryDate })
            {
                foreach (var horizon in Enumerable.Range(1, 7))
                {
                    var a = await splitReader.GetComparisonAsync(
                        location.LocationName, location.StationId,
                        date, horizon, CancellationToken.None);
                    var b = await togetherReader.GetComparisonAsync(
                        location.LocationName, location.StationId,
                        date, horizon, CancellationToken.None);
                    Assert.Equal(JsonSerializer.Serialize(a!.Matches),
                        JsonSerializer.Serialize(b!.Matches));
                }
            }
        }
    }

    private static void AddBoundaryData(
        EmptyForecastRepository forecasts,
        EmptyObservationRepository observations,
        ForecastEvaluationLocation location)
    {
        var firstDate = new DateOnly(2026, 10, 21);
        var lastDate = new DateOnly(2026, 11, 29);
        for (var date = firstDate; date <= lastDate;
            date = date.AddDays(1))
        {
            var noon = new DateTimeOffset(
                date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
            foreach (var (parameter, value, unit) in new[]
            {
                (1, 10.0, "celsius"), (4, 4.0, "m/s"), (7, 0.1, "mm")
            })
            {
                observations.Items.Add(new WeatherObservation(
                    Guid.NewGuid(), "smhi-metobs", location.LocationName,
                    location.StationId, location.LocationName,
                    location.RequestedCoordinate, parameter, noon,
                    parameter == 7 ? noon.AddHours(-1) : null,
                    value, unit, "G", noon.AddDays(1)));
            }

            if (date >= lastDate)
            {
                continue;
            }

            var values = new List<ForecastTimePoint>();
            for (var horizon = 1; horizon <= 7 &&
                date.AddDays(horizon) <= lastDate; horizon++)
            {
                var targetNoon = noon.AddDays(horizon);
                values.Add(new ForecastTimePoint(targetNoon,
                    targetNoon.AddHours(-1), 10, 4, 0.1));
            }
            if (date == new DateOnly(2026, 10, 21))
            {
                values.Add(new ForecastTimePoint(
                    new DateTimeOffset(2026, 10, 24, 0, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 10, 23, 18, 0, 0, TimeSpan.Zero),
                    null, null, 0.6));
            }
            if (date == new DateOnly(2026, 10, 22))
            {
                foreach (var hour in new[] { 22, 23 })
                {
                    var start = new DateTimeOffset(
                        2026, 10, 23, hour, 0, 0, TimeSpan.Zero);
                    values.Add(new ForecastTimePoint(
                        start.AddHours(1), start, null, null, 0.1));
                }
            }
            foreach (var source in new[] { "smhi-snow", "met-norway", "dwd-icon" })
            {
                forecasts.Items.Add(new ForecastSnapshot(
                    Guid.NewGuid(), source, location.RequestedCoordinate,
                    location.RequestedCoordinate, noon.AddHours(-8),
                    null, null, values));
            }
        }

        for (var hour = 18; hour < 24; hour++)
        {
            var start = new DateTimeOffset(
                2026, 10, 23, hour, 0, 0, TimeSpan.Zero);
            observations.Items.Add(new WeatherObservation(
                Guid.NewGuid(), "smhi-metobs", location.LocationName,
                location.StationId, location.LocationName,
                location.RequestedCoordinate, 7, start.AddHours(1), start,
                0.1, "mm", "G", start.AddDays(1)));
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; }

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            UtcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class EmptyForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> Items { get; } = [];

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey, double requestedLatitude,
            double requestedLongitude, DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ForecastSnapshot>>(Items
                .Where(item => item.SourceKey == sourceKey &&
                    item.RequestedCoordinate.Latitude == requestedLatitude &&
                    item.RequestedCoordinate.Longitude == requestedLongitude &&
                    item.RetrievedAtUtc >= fromUtc &&
                    item.RetrievedAtUtc <= toUtc)
                .ToArray());

        public Task SaveAsync(ForecastSnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForecastSnapshot?> GetByIdAsync(Guid id,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(
            Guid rawWeatherApiResponseId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForecastSnapshot?> GetLatestAsync(
            string sourceKey, double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class EmptyObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> Items { get; } = [];

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId, int parameterId, DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WeatherObservation>>(Items
                .Where(item => item.StationId == stationId &&
                    item.ParameterId == parameterId &&
                    item.ObservedAtUtc >= fromUtc &&
                    item.ObservedAtUtc <= toUtc)
                .ToArray());

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class MemoryAccuracyRepository : IForecastAccuracyRepository
    {
        private readonly Dictionary<(string Location, DateOnly Date, Guid Revision),
            ForecastAccuracySnapshot> _snapshots = [];

        private readonly Dictionary<string, EvaluationPublication> _publications = [];

        public int StagedCount => _snapshots.Count;

        public Task StageAsync(ForecastAccuracySnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            _snapshots.Add((snapshot.LocationName, snapshot.WindowEndDate,
                snapshot.Revision), snapshot);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ForecastAccuracySnapshot>> GetSnapshotsAsync(
            string locationName, string stationId,
            IReadOnlyDictionary<DateOnly, Guid> revisions,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ForecastAccuracySnapshot> result = revisions
                .Where(pair => _snapshots.ContainsKey(
                    (locationName, pair.Key, pair.Value)))
                .Select(pair => _snapshots[(locationName, pair.Key, pair.Value)])
                .ToArray();

            return Task.FromResult(result);
        }

        public Task<EvaluationPublication?> GetPublicationAsync(
            string locationName, string stationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_publications.GetValueOrDefault(locationName));

        public Task<bool> PublishAsync(EvaluationPublication publication,
            Guid? expectedRevision,
            CancellationToken cancellationToken = default)
        {
            if (_publications.GetValueOrDefault(publication.LocationName)?.Revision
                != expectedRevision)
            {
                return Task.FromResult(false);
            }

            _publications[publication.LocationName] = publication;
            return Task.FromResult(true);
        }

        public Task CleanupAsync(EvaluationPublication publication,
            DateTimeOffset cutoffUtc,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class MemoryComparisonRepository : IForecastComparisonRepository
    {
        private readonly Dictionary<(string Location, DateOnly Date, int Horizon, Guid Revision),
            ForecastComparisonSnapshot> _snapshots = [];

        public int StagedCount => _snapshots.Count;

        public Task StageAsync(ForecastComparisonSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            _snapshots.Add((snapshot.LocationName, snapshot.WeatherDate,
                snapshot.ForecastHorizonDays, snapshot.Revision), snapshot);
            return Task.CompletedTask;
        }

        public Task<ForecastComparisonSnapshot?> GetSnapshotAsync(
            string locationName, string stationId, DateOnly weatherDate,
            int forecastHorizonDays, Guid revision,
            CancellationToken cancellationToken = default)
        {
            _snapshots.TryGetValue(
                (locationName, weatherDate, forecastHorizonDays, revision),
                out var snapshot);

            return Task.FromResult(snapshot);
        }
    }
}
