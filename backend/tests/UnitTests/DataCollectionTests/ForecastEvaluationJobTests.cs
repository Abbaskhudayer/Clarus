using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Configuration;
using Clarus.Worker.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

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
        Assert.Equal(26, publication.AccuracyRevisions.Count);
        Assert.Equal(8 * 7, comparisons.StagedCount);
        Assert.Equal(26, accuracy.StagedCount);

        await backfill.RunAsync();

        Assert.Equal(publication.Revision,
            (await accuracy.GetPublicationAsync("Malmö", "52350"))!.Revision);
        Assert.Equal(8 * 7, comparisons.StagedCount);
        Assert.Equal(26, accuracy.StagedCount);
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
        Assert.Single(publication.AccuracyRevisions);
        Assert.Single(publication.ComparisonRevisions);
        Assert.Equal(publication.AccuracyRevisions[weatherDate],
            publication.ComparisonRevisions[weatherDate]);

        var saved = await accuracy.GetSnapshotsAsync(
            "Malmö", "52350", publication.AccuracyRevisions);

        Assert.Equal(21, Assert.Single(saved).Results.Count);
        Assert.Equal(7, comparisons.StagedCount);

        var reader = new PublishedEvaluationReader(
            accuracy, comparisons, timeProvider, timeZone);
        Assert.NotNull(await reader.GetAccuracyAsync(
            "Malmö", "52350", weatherDate, CancellationToken.None));
        Assert.NotNull(await reader.GetComparisonAsync(
            "Malmö", "52350", weatherDate, 7, CancellationToken.None));
        var savedRange = await reader.GetAccuracyRangeAsync(
            "Malmö", "52350", weatherDate, weatherDate,
            CancellationToken.None);
        Assert.Equal(saved[0].Results, Assert.Single(savedRange!).Results);
        Assert.Null(await reader.GetAccuracyAsync(
            "Malmö", "52350", weatherDate.AddDays(-1),
            CancellationToken.None));
        Assert.Null(await reader.GetAccuracyRangeAsync(
            "Malmö", "52350", weatherDate.AddDays(-1), weatherDate,
            CancellationToken.None));

        Assert.True(await job.RunAfterCollectionAsync((3, 0, 0)));
        Assert.Equal(publication.Revision,
            (await accuracy.GetPublicationAsync("Malmö", "52350"))!.Revision);
        Assert.Equal(1, accuracy.StagedCount);
        Assert.Equal(7, comparisons.StagedCount);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class EmptyForecastRepository : IForecastRepository
    {
        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey, double requestedLatitude,
            double requestedLongitude, DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ForecastSnapshot>>([]);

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
        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId, int parameterId, DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WeatherObservation>>([]);

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class MemoryAccuracyRepository : IForecastAccuracyRepository
    {
        private readonly Dictionary<(DateOnly Date, Guid Revision),
            ForecastAccuracySnapshot> _snapshots = [];

        private EvaluationPublication? _publication;

        public int StagedCount => _snapshots.Count;

        public Task StageAsync(ForecastAccuracySnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            _snapshots.Add((snapshot.WindowEndDate, snapshot.Revision), snapshot);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ForecastAccuracySnapshot>> GetSnapshotsAsync(
            string locationName, string stationId,
            IReadOnlyDictionary<DateOnly, Guid> revisions,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ForecastAccuracySnapshot> result = revisions
                .Where(pair => _snapshots.ContainsKey((pair.Key, pair.Value)))
                .Select(pair => _snapshots[(pair.Key, pair.Value)])
                .ToArray();

            return Task.FromResult(result);
        }

        public Task<EvaluationPublication?> GetPublicationAsync(
            string locationName, string stationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_publication);

        public Task<bool> PublishAsync(EvaluationPublication publication,
            Guid? expectedRevision,
            CancellationToken cancellationToken = default)
        {
            if (_publication?.Revision != expectedRevision)
            {
                return Task.FromResult(false);
            }

            _publication = publication;
            return Task.FromResult(true);
        }
    }

    private sealed class MemoryComparisonRepository : IForecastComparisonRepository
    {
        private readonly Dictionary<(DateOnly Date, int Horizon, Guid Revision),
            ForecastComparisonSnapshot> _snapshots = [];

        public int StagedCount => _snapshots.Count;

        public Task StageAsync(ForecastComparisonSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            _snapshots.Add((snapshot.WeatherDate,
                snapshot.ForecastHorizonDays, snapshot.Revision), snapshot);
            return Task.CompletedTask;
        }

        public Task<ForecastComparisonSnapshot?> GetSnapshotAsync(
            string locationName, string stationId, DateOnly weatherDate,
            int forecastHorizonDays, Guid revision,
            CancellationToken cancellationToken = default)
        {
            _snapshots.TryGetValue(
                (weatherDate, forecastHorizonDays, revision),
                out var snapshot);

            return Task.FromResult(snapshot);
        }
    }
}
