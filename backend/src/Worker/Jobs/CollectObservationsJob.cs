using Clarus.Application.DataCollection;
using Clarus.Infrastructure.Configuration;

namespace Clarus.Worker.Jobs;

// Kör observationsinsamling för konfigurerade SMHI-stationer
public class CollectObservationsJob
{
    private static readonly int[] ParameterIds = [1, 7, 4];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IReadOnlyList<SmhiObservationStationOptions> _stations;
    private readonly ILogger<CollectObservationsJob> _logger;
    private readonly SemaphoreSlim _runGate = new(1, 1);

    public CollectObservationsJob(
        IServiceScopeFactory scopeFactory,
        IReadOnlyList<SmhiObservationStationOptions> stations,
        ILogger<CollectObservationsJob> logger)
    {
        _scopeFactory = scopeFactory
            ?? throw new ArgumentNullException(nameof(scopeFactory));

        _stations = stations
            ?? throw new ArgumentNullException(nameof(stations));

        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));
    }

    // Samlar in observationer utan att en felande parameter stoppar övriga
    public async Task<(int Succeeded, int Failed, int Skipped)> RunAsync(
        CancellationToken cancellationToken = default)
    {
        // Förhindrar överlappande körningar i samma Worker-instans
        if (!await _runGate.WaitAsync(0, cancellationToken))
        {
            _logger.LogWarning(
                "Observation collection is already running.");

            return (0, 0, _stations.Count * ParameterIds.Length);
        }

        var succeeded = 0;
        var failed = 0;

        try
        {
            using var scope = _scopeFactory.CreateScope();

            var collectionService = scope.ServiceProvider
                .GetRequiredService<CollectObservationsService>();

            foreach (var station in _stations)
            {
                var coordinate = station.ToCoordinate();

                foreach (var parameterId in ParameterIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        var response =
                            await collectionService.CollectAsync(
                                station.Name,
                                station.StationId,
                                parameterId,
                                coordinate.Latitude,
                                coordinate.Longitude,
                                cancellationToken);

                        succeeded++;

                        _logger.LogInformation(
                            "Observations collected for {Location}, station {StationId}, parameter {ParameterId}. Raw response ID: {RawResponseId}.",
                            station.Name,
                            station.StationId,
                            parameterId,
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
                            "Observation collection failed for {Location}, station {StationId}, parameter {ParameterId}.",
                            station.Name,
                            station.StationId,
                            parameterId);
                    }
                }
            }

            _logger.LogInformation(
                "Observation collection completed. Succeeded: {Succeeded}, Failed: {Failed}.",
                succeeded,
                failed);

            return (succeeded, failed, 0);
        }
        finally
        {
            _runGate.Release();
        }
    }
}
