using System.Net;
using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Infrastructure.Configuration;
using Clarus.Infrastructure.WeatherApis.MetNorway;
using Clarus.Worker.Scheduling;

namespace Clarus.Worker.Jobs;

// Kör prognosinsamling för konfigurerade orter
public class CollectForecastsJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<CollectForecastsJob> _logger;
    private readonly TimeOnly _forecastTime;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly SemaphoreSlim _runGate = new(1, 1);

    public CollectForecastsJob(
        IServiceScopeFactory scopeFactory,
        IReadOnlyList<WeatherLocationOptions> locations,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        ILogger<CollectForecastsJob> logger,
        IConfiguration configuration,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        _scopeFactory = scopeFactory;
        _locations = locations;
        _timeProvider = timeProvider;
        _timeZone = timeZone;
        _logger = logger;

        _forecastTime =
            WeatherDataCollectionBackgroundService.GetForecastTime(
                configuration);

        // Här initieras fördröjningsfunktionen, om den inte tillhandahålls av anroparen
        _delayAsync = delayAsync
            ?? ((delay, cancellationToken) =>
                Task.Delay(delay, _timeProvider, cancellationToken));
    }

    // Samlar in prognoser utan att en felande ort stoppar övriga
    public async Task<(int Succeeded, int Failed, int Skipped)> RunAsync(
        CancellationToken cancellationToken = default)
    {
        // Förhindrar överlappande körningar i samma Worker-instans
        if (!await _runGate.WaitAsync(0, cancellationToken))
        {
            _logger.LogWarning(
                "Forecast collection is already running.");

            using var skippedScope = _scopeFactory.CreateScope();

            var sourceCount = skippedScope.ServiceProvider
                .GetServices<IForecastApiClient>()
                .Count();

            return (0, 0, _locations.Count * sourceCount);
        }

        var succeeded = 0;
        var failed = 0;
        var skipped = 0;

        try
        {
            var collectionDate = TimeZoneInfo.ConvertTime(
                _timeProvider.GetUtcNow(),
                _timeZone).Date;

            using var scope = _scopeFactory.CreateScope();

            var apiClients = scope.ServiceProvider
                .GetServices<IForecastApiClient>()
                .ToArray();

            var mappers = scope.ServiceProvider
                .GetServices<IForecastSnapshotMapper>()
                .ToArray();

            var rawRepository = scope.ServiceProvider
                .GetRequiredService<IRawWeatherApiResponseRepository>();

            var forecastRepository = scope.ServiceProvider
                .GetRequiredService<IForecastRepository>();

            if (apiClients.Length == 0)
            {
                throw new InvalidOperationException(
                    "No forecast API clients are registered.");
            }

            // Varje prognoskälla måste ha en unik identifierare
            if (apiClients
                .GroupBy(client => client.SourceKey, StringComparer.Ordinal)
                .Any(group => group.Count() > 1))
            {
                throw new InvalidOperationException(
                    "Duplicate forecast source keys are registered.");
            }

            // Förhindrar fler anrop till en källa som svarat med 429
            var throttledSources = new HashSet<string>(
                StringComparer.Ordinal);

            // Endast anrop som får HTTP 503 får ett extra försök
            var retryCandidates = new List<(
                WeatherLocationOptions Location,
                IForecastApiClient Client)>();

            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (attempt == 1)
                {
                    if (retryCandidates.Count == 0)
                    {
                        break;
                    }

                    var nowUtc = _timeProvider.GetUtcNow();

                    var localDate = TimeZoneInfo.ConvertTime(
                        nowUtc,
                        _timeZone).Date;

                    var retryLocalTime = DateTime.SpecifyKind(
                        localDate
                            .Add(_forecastTime.ToTimeSpan())
                            .AddMinutes(5),
                        DateTimeKind.Unspecified);

                    var retryAtUtc = new DateTimeOffset(
                        TimeZoneInfo.ConvertTimeToUtc(
                            retryLocalTime,
                            _timeZone));

                    var delay = retryAtUtc - nowUtc;

                    // Väntar till 06:35 vid ordinarie hämtning 06:30
                    if (delay > TimeSpan.Zero)
                    {
                        _logger.LogInformation(
                            "Waiting until {RetryAtUtc} to retry HTTP 503 forecasts.",
                            retryAtUtc);

                        await _delayAsync(delay, cancellationToken);
                    }
                }

                IEnumerable<(
                    WeatherLocationOptions Location,
                    IForecastApiClient Client)> requests =
                    attempt == 0
                        ? _locations.SelectMany(
                            location => apiClients.Select(
                                apiClient => (
                                    Location: location,
                                    Client: apiClient)))
                        : retryCandidates;

                foreach (var (location, apiClient) in requests)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (throttledSources.Contains(apiClient.SourceKey))
                    {
                        // Ett tidigare 503 räknas som misslyckat vid 429
                        if (attempt == 1)
                        {
                            failed++;
                        }
                        else
                        {
                            skipped++;
                        }

                        continue;
                    }

                    try
                    {
                        var coordinate = location.ToCoordinate();

                        var mapper = mappers.SingleOrDefault(
                            item => string.Equals(
                                item.SourceKey,
                                apiClient.SourceKey,
                                StringComparison.Ordinal));

                        if (mapper is null)
                        {
                            throw new InvalidOperationException(
                                $"No mapper registered for {apiClient.SourceKey}.");
                        }

                        // Undviker en ny insamling om dagens snapshot redan finns
                        var latest = await forecastRepository.GetLatestAsync(
                            apiClient.SourceKey,
                            coordinate.Latitude,
                            coordinate.Longitude,
                            cancellationToken);

                        if (latest is not null &&
                            TimeZoneInfo.ConvertTime(
                                latest.RetrievedAtUtc,
                                _timeZone).Date == collectionDate)
                        {
                            skipped++;

                            _logger.LogInformation(
                                "Forecast already collected today for {Location} from {Source}.",
                                location.Name,
                                apiClient.SourceKey);

                            continue;
                        }

                        var collectionService = new CollectForecastsService(
                            apiClient,
                            rawRepository,
                            mapper,
                            forecastRepository);

                        if (apiClient is MetNorwayForecastClient metClient)
                        {
                            // Läser den senaste cachade prognosen för samma ort
                            var cachedResponse = await rawRepository.GetLatestAsync(
                                apiClient.SourceKey,
                                coordinate.Latitude,
                                coordinate.Longitude,
                                cancellationToken);

                            var nowUtc = _timeProvider.GetUtcNow();

                            if (cachedResponse?.ExpiresAtUtc is { } expires &&
                                expires > nowUtc)
                            {
                                skipped++;

                                _logger.LogInformation(
                                    "MET Norway cache is valid until {ExpiresAtUtc} for {Location}.",
                                    expires,
                                    location.Name);

                                continue;
                            }

                            var result = await metClient.GetForecastIfModifiedAsync(
                                coordinate.Latitude,
                                coordinate.Longitude,
                                cachedResponse?.LastModifiedAtUtc,
                                cancellationToken);

                            if (result.Forecast is null)
                            {
                                if (cachedResponse is null)
                                {
                                    throw new InvalidDataException(
                                        "MET Norway returned 304 without cached data.");
                                }

                                // Bevarar tidigare JSON och uppdaterar endast cachetiden
                                if (result.ExpiresAtUtc is { } newExpiration)
                                {
                                    await rawRepository.UpdateExpiresAtUtcAsync(
                                        cachedResponse.Id,
                                        newExpiration,
                                        cancellationToken);
                                }

                                skipped++;

                                _logger.LogInformation(
                                    "MET Norway forecast has not changed for {Location}.",
                                    location.Name);

                                continue;
                            }

                            var metResponse = await collectionService.SaveResultAsync(
                                result.Forecast,
                                cancellationToken);

                            succeeded++;

                            _logger.LogInformation(
                                "Forecast collected for {Location} from {Source}. Raw response ID: {RawResponseId}.",
                                location.Name,
                                metResponse.SourceKey,
                                metResponse.Id);
                        }
                        else
                        {
                            var response = await collectionService.CollectAsync(
                                coordinate.Latitude,
                                coordinate.Longitude,
                                cancellationToken);

                            succeeded++;

                            _logger.LogInformation(
                                "Forecast collected for {Location} from {Source}. Raw response ID: {RawResponseId}.",
                                location.Name,
                                response.SourceKey,
                                response.Id);
                        }
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (HttpRequestException exception)
                        when (exception.StatusCode ==
                              HttpStatusCode.ServiceUnavailable &&
                              attempt == 0)
                    {
                        retryCandidates.Add((location, apiClient));

                        _logger.LogWarning(
                            exception,
                            "Forecast source {Source} returned HTTP 503 for {Location}. One retry is scheduled.",
                            apiClient.SourceKey,
                            location.Name);
                    }
                    catch (HttpRequestException exception)
                        when (exception.StatusCode == HttpStatusCode.TooManyRequests)
                    {
                        failed++;
                        throttledSources.Add(apiClient.SourceKey);

                        _logger.LogWarning(
                            exception,
                            "Forecast source {Source} returned HTTP 429 for {Location}. Further requests are paused.",
                            apiClient.SourceKey,
                            location.Name);
                    }
                    catch (Exception exception)
                    {
                        failed++;

                        _logger.LogError(
                            exception,
                            "Forecast collection failed for {Location} from {Source}.",
                            location.Name,
                            apiClient.SourceKey);
                    }
                }
            }

            _logger.LogInformation(
                "Forecast collection completed. Succeeded: {Succeeded}, Failed: {Failed}, Skipped: {Skipped}.",
                succeeded,
                failed,
                skipped);

            return (succeeded, failed, skipped);
        }
        finally
        {
            _runGate.Release();
        }
    }
}
