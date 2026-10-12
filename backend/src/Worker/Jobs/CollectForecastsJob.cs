using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Infrastructure.Configuration;

namespace Clarus.Worker.Jobs;

// Kör prognosinsamling för konfigurerade orter
public class CollectForecastsJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<CollectForecastsJob> _logger;
    private readonly SemaphoreSlim _runGate = new(1, 1);

    public CollectForecastsJob(
        IServiceScopeFactory scopeFactory,
        IReadOnlyList<WeatherLocationOptions> locations,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        ILogger<CollectForecastsJob> logger)
    {
        _scopeFactory = scopeFactory;
        _locations = locations;
        _timeProvider = timeProvider;
        _timeZone = timeZone;
        _logger = logger;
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

            return (0, 0, _locations.Count);
        }

        var succeeded = 0;
        var failed = 0;
        var skipped = 0;

        try
        {
            var collectionDate = TimeZoneInfo.ConvertTime(
                _timeProvider.GetUtcNow(),
                _timeZone).Date;

            foreach (var location in _locations)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var coordinate = location.ToCoordinate();

                    using var scope = _scopeFactory.CreateScope();

                    var apiClient = scope.ServiceProvider
                        .GetRequiredService<IForecastApiClient>();

                    var forecastRepository = scope.ServiceProvider
                        .GetRequiredService<IForecastRepository>();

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

                    var collectionService = scope.ServiceProvider
                        .GetRequiredService<CollectForecastsService>();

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
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failed++;

                    _logger.LogError(
                        exception,
                        "Forecast collection failed for {Location}.",
                        location.Name);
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
