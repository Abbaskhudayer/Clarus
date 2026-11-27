using System.Globalization;
using Clarus.Worker.Jobs;

namespace Clarus.Worker.Scheduling;

// Schemalägger daglig observationsinsamling i UTC
public class ObservationDataCollectionBackgroundService : BackgroundService
{
    private readonly CollectObservationsJob _observationJob;
    private readonly ForecastEvaluationJob _evaluationJob;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ObservationDataCollectionBackgroundService>
        _logger;
    private readonly TimeOnly _observationTimeUtc;

    public ObservationDataCollectionBackgroundService(
        CollectObservationsJob observationJob,
        ForecastEvaluationJob evaluationJob,
        TimeProvider timeProvider,
        IConfiguration configuration,
        ILogger<ObservationDataCollectionBackgroundService> logger)
    {
        _observationJob = observationJob;
        _evaluationJob = evaluationJob;
        _timeProvider = timeProvider;
        _logger = logger;
        _observationTimeUtc = GetObservationTimeUtc(configuration);
    }

    // Läser och validerar observationernas körtid i UTC
    public static TimeOnly GetObservationTimeUtc(
        IConfiguration configuration)
    {
        var configuredTime =
            configuration["WeatherDataCollection:ObservationTimeUtc"];

        if (!TimeOnly.TryParseExact(
            configuredTime,
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var observationTimeUtc))
        {
            throw new InvalidOperationException(
                "WeatherDataCollection:ObservationTimeUtc must use HH:mm.");
        }

        return observationTimeUtc;
    }

    // Beräknar nästa dagliga körtid utan påverkan av sommartid
    public static DateTimeOffset GetNextRunUtc(
        DateTimeOffset nowUtc,
        TimeOnly collectionTimeUtc)
    {
        var currentUtc = nowUtc.ToUniversalTime();

        var nextRunUtc = new DateTimeOffset(
            currentUtc.Year,
            currentUtc.Month,
            currentUtc.Day,
            collectionTimeUtc.Hour,
            collectionTimeUtc.Minute,
            0,
            TimeSpan.Zero);

        if (nextRunUtc <= currentUtc)
        {
            nextRunUtc = nextRunUtc.AddDays(1);
        }

        return nextRunUtc;
    }

    // Startar observationsinsamlingen vid nästa schemalagda tid
    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Observation collection scheduler started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var nowUtc = _timeProvider.GetUtcNow();

                var nextRunUtc = GetNextRunUtc(
                    nowUtc,
                    _observationTimeUtc);

                _logger.LogInformation(
                    "Next observation collection scheduled at {NextRunUtc}.",
                    nextRunUtc);

                await Task.Delay(
                    nextRunUtc - nowUtc,
                    _timeProvider,
                    stoppingToken);

                _logger.LogInformation(
                    "Starting scheduled observation collection.");

                var result = await _observationJob.RunAsync(
                    stoppingToken);

                await _evaluationJob.RunAfterCollectionAsync(
                    result,
                    stoppingToken);

                if (result.Failed > 0)
                {
                    _logger.LogWarning(
                        "Observation collection finished with {Failed} failed request(s).",
                        result.Failed);
                }
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "An unexpected error occurred in the observation scheduler.");
            }
        }

        _logger.LogInformation(
            "Observation collection scheduler stopped.");
    }
}
