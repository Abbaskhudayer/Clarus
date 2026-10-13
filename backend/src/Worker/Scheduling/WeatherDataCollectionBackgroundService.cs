
using System.Globalization;
using Clarus.Worker.Jobs;

namespace Clarus.Worker.Scheduling;

// Schemalägger återkommande insamling av väderdata
public class WeatherDataCollectionBackgroundService : BackgroundService
{
    private readonly CollectForecastsJob _forecastJob;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<WeatherDataCollectionBackgroundService> _logger;
    private readonly TimeOnly _forecastTime;

    public WeatherDataCollectionBackgroundService(
        CollectForecastsJob forecastJob,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IConfiguration configuration,
        ILogger<WeatherDataCollectionBackgroundService> logger)
    {
        _forecastJob = forecastJob;
        _timeProvider = timeProvider;
        _timeZone = timeZone;
        _logger = logger;

        _forecastTime = GetForecastTime(configuration);
    }

    // Läser och validerar tiden för prognosinsamling
    public static TimeOnly GetForecastTime(
        IConfiguration configuration)
    {
        var configuredTime =
            configuration["WeatherDataCollection:ForecastTime"];

        if (!TimeOnly.TryParseExact(
            configuredTime,
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var forecastTime))
        {
            throw new InvalidOperationException(
                "WeatherDataCollection:ForecastTime must use HH:mm.");
        }

        return forecastTime;
    }

    // Kontrollerar om Azure har startat jobbet vid rätt svensk tid
    public static bool IsWithinCollectionWindow(
        DateTimeOffset nowUtc,
        TimeOnly collectionTime,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);

        var localNow = TimeZoneInfo.ConvertTime(
            nowUtc,
            timeZone);

        var windowStart = localNow.Date
            .Add(collectionTime.ToTimeSpan());

        var windowEnd = windowStart.AddHours(1);

        return localNow.DateTime >= windowStart &&
               localNow.DateTime < windowEnd;
    }

    // Väntar till nästa schemalagda tid och startar insamlingen
    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Weather data collection scheduler started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var nowUtc = _timeProvider.GetUtcNow();

                var nextRunUtc = GetNextRunUtc(
                    nowUtc,
                    _forecastTime,
                    _timeZone);

                var delay = nextRunUtc - nowUtc;

                _logger.LogInformation(
                    "Next forecast collection scheduled at {NextRunUtc}.",
                    nextRunUtc);

                await Task.Delay(
                    delay,
                    _timeProvider,
                    stoppingToken);

                _logger.LogInformation(
                    "Starting scheduled forecast collection.");

                await _forecastJob.RunAsync(stoppingToken);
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
                    "An unexpected error occurred in the forecast scheduler.");
            }
        }

        _logger.LogInformation(
            "Weather data collection scheduler stopped.");
    }

    // Beräknar nästa dagliga körtid med hänsyn till svensk tidszon
    public static DateTimeOffset GetNextRunUtc(
        DateTimeOffset nowUtc,
        TimeOnly collectionTime,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);

        var localNow = TimeZoneInfo.ConvertTime(
            nowUtc,
            timeZone);

        var nextLocalRun = localNow.Date
            .Add(collectionTime.ToTimeSpan());

        if (nextLocalRun <= localNow.DateTime)
        {
            nextLocalRun = nextLocalRun.AddDays(1);
        }

        // Anpassar körningen vid övergång mellan sommar- och vintertid
        while (timeZone.IsInvalidTime(nextLocalRun))
        {
            nextLocalRun = nextLocalRun.AddMinutes(1);
        }

        var nextRunUtc = TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(
                nextLocalRun,
                DateTimeKind.Unspecified),
            timeZone);

        return new DateTimeOffset(nextRunUtc);
    }
}
