using System.Net;
using Clarus.Application.DataCollection;
using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Infrastructure.Configuration;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Infrastructure.WeatherApis.MetNorway;
using Clarus.Infrastructure.WeatherApis.OpenMeteo;
using Clarus.Infrastructure.WeatherApis.Smhi;
using Clarus.Worker.Jobs;
using Clarus.Worker.Scheduling;

var builder = Host.CreateApplicationBuilder(args);

// Avgör hur Workern ska köras
var runOnce = builder.Configuration.GetValue<bool>("run-once");

var runAsContainerJob = builder.Configuration.GetValue<bool>(
    "WeatherDataCollection:RunAsContainerJob");

// Väljer vilket insamlingsjobb som ska köras
var collectionJob = (
    builder.Configuration["WeatherDataCollection:Job"]
    ?? "forecasts").Trim().ToLowerInvariant();

if (collectionJob is not ("forecasts" or "observations" or "backfill"))
{
    throw new InvalidOperationException(
        "WeatherDataCollection:Job must be forecasts, observations or backfill.");
}

if (collectionJob == "backfill" && (!runOnce || runAsContainerJob))
{
    throw new InvalidOperationException(
        "Backfill requires run-once and cannot run as a container job.");
}

// Läser MongoDB-inställningarna från konfigurationen, exempelvis User Secrets lokalt
var mongoDbSection = builder.Configuration.GetSection(
    MongoDbOptions.SectionName);

var mongoDbOptions = new MongoDbOptions
{
    ConnectionString = mongoDbSection["ConnectionString"]
        ?? throw new InvalidOperationException(
            "MongoDB connection string is missing."),

    DatabaseName = mongoDbSection["DatabaseName"]
        ?? throw new InvalidOperationException(
            "MongoDB database name is missing.")
};

// Läser och validerar orterna innan Workern startar
var locations = builder.Configuration
    .GetSection(WeatherLocationOptions.SectionName)
    .Get<List<WeatherLocationOptions>>()
    ?? [];

if (locations.Count == 0)
{
    throw new InvalidOperationException(
        "At least one weather location must be configured.");
}

var names = new HashSet<string>(
    StringComparer.OrdinalIgnoreCase);

var coordinates = new HashSet<(
    double Latitude,
    double Longitude)>();

foreach (var location in locations)
{
    var coordinate = location.ToCoordinate();

    if (!names.Add(location.Name.Trim()))
    {
        throw new InvalidOperationException(
            $"Duplicate weather location name: {location.Name}.");
    }

    if (!coordinates.Add((
        coordinate.Latitude,
        coordinate.Longitude)))
    {
        throw new InvalidOperationException(
            $"Duplicate weather coordinates: {location.Name}.");
    }
}

// Läser och validerar SMHI:s observationsstationer
var observationStations = builder.Configuration
    .GetSection(SmhiObservationStationOptions.SectionName)
    .Get<List<SmhiObservationStationOptions>>()
    ?? [];

if (observationStations.Count == 0)
{
    throw new InvalidOperationException(
        "At least one SMHI observation station must be configured.");
}

var stationIds = new HashSet<string>(
    StringComparer.Ordinal);

var stationLocations = new HashSet<string>(
    StringComparer.OrdinalIgnoreCase);

foreach (var station in observationStations)
{
    _ = station.ToCoordinate();

    if (!names.Contains(station.Name.Trim()))
    {
        throw new InvalidOperationException(
            $"Observation station location is not configured: {station.Name}.");
    }

    if (!stationLocations.Add(station.Name.Trim()))
    {
        throw new InvalidOperationException(
            $"Duplicate observation location: {station.Name}.");
    }

    if (!stationIds.Add(station.StationId.Trim()))
    {
        throw new InvalidOperationException(
            $"Duplicate SMHI station ID: {station.StationId}.");
    }
}

if (stationLocations.Count != locations.Count)
{
    throw new InvalidOperationException(
        "Each weather location must have an observation station.");
}

// Läser MET Norways kontaktuppgift från säker konfiguration
var metNorwayUserAgent = builder.Configuration["MetNorway:UserAgent"];

// Lokalt schemaläge använder båda insamlingarna
var runsForecasts = (!runOnce && !runAsContainerJob) ||
    collectionJob == "forecasts";

if (runsForecasts &&
    string.IsNullOrWhiteSpace(metNorwayUserAgent))
{
    throw new InvalidOperationException(
        "MetNorway:UserAgent is missing.");
}

builder.Services.AddSingleton(mongoDbOptions);
builder.Services.AddSingleton<ClarusMongoDatabase>();

builder.Services.AddSingleton<
    IRawWeatherApiResponseRepository,
    MongoRawWeatherApiResponseRepository>();

builder.Services.AddSingleton<
    IForecastRepository,
    MongoForecastRepository>();

builder.Services.AddSingleton<
    IObservationRepository,
    MongoObservationRepository>();

builder.Services.AddSingleton<
    IForecastAccuracyRepository,
    MongoForecastAccuracyRepository>();

builder.Services.AddSingleton<
    IForecastComparisonRepository,
    MongoForecastComparisonRepository>();

builder.Services.AddSingleton<MongoDbIndexInitializer>();

// Registrerar SMHI som första prognoskälla
builder.Services.AddHttpClient<SmhiForecastClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddTransient<IForecastApiClient>(
    provider => provider.GetRequiredService<SmhiForecastClient>());

builder.Services.AddTransient<
    IForecastSnapshotMapper,
    SmhiForecastMapper>();

// Registrerar MET med separat HTTP-konfiguration och Gzip
builder.Services.AddHttpClient<MetNorwayForecastClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);

    if (!string.IsNullOrWhiteSpace(metNorwayUserAgent))
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            metNorwayUserAgent);
    }
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AutomaticDecompression =
        DecompressionMethods.GZip | DecompressionMethods.Deflate
});

builder.Services.AddTransient<IForecastApiClient>(
    provider => provider.GetRequiredService<MetNorwayForecastClient>());

builder.Services.AddTransient<
    IForecastSnapshotMapper,
    MetNorwayForecastMapper>();

// Registrerar DWD ICON med Open-Meteos API
builder.Services.AddHttpClient<DwdIconForecastClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddTransient<IForecastApiClient>(
    provider => provider.GetRequiredService<DwdIconForecastClient>());

builder.Services.AddTransient<
    IForecastSnapshotMapper,
    DwdIconForecastMapper>();

// Registrerar SMHI:s API för stationsobservationer
builder.Services.AddHttpClient<SmhiObservationClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddTransient<IObservationApiClient>(
    provider => provider.GetRequiredService<SmhiObservationClient>());

builder.Services.AddTransient<
    IObservationMapper,
    SmhiObservationMapper>();

builder.Services.AddTransient<CollectObservationsService>();
builder.Services.AddTransient<ForecastObservationMatchingService>();
builder.Services.AddSingleton<ForecastAccuracyScoringService>();
builder.Services.AddTransient<AccuracyHistoryService>();
builder.Services.AddTransient<ForecastComparisonService>();
builder.Services.AddTransient<ForecastEvaluationService>();

// Delad konfiguration och tidsinformation
builder.Services.AddSingleton<IReadOnlyList<WeatherLocationOptions>>(
    locations);

builder.Services.AddSingleton<
    IReadOnlyList<SmhiObservationStationOptions>>(
        observationStations);

builder.Services.AddSingleton<TimeProvider>(
    TimeProvider.System);

builder.Services.AddSingleton(
    TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));

// Registrerar insamlings- och utvärderingsjobben
builder.Services.AddSingleton<CollectForecastsJob>();
builder.Services.AddSingleton<CollectObservationsJob>();
builder.Services.AddSingleton<ForecastEvaluationJob>();
builder.Services.AddSingleton<ForecastBackfillJob>();

// Lokal schemaläggning används när inget annat körläge har valts
if (!runOnce && !runAsContainerJob)
{
    builder.Services.AddHostedService<
        WeatherDataCollectionBackgroundService>();

    builder.Services.AddHostedService<
        ObservationDataCollectionBackgroundService>();
}

using var host = builder.Build();

var logger = host.Services
    .GetRequiredService<ILoggerFactory>()
    .CreateLogger("Clarus.Worker");

// Kontrollerar att Azure har startat rätt jobb vid rätt tid
if (runAsContainerJob && !runOnce)
{
    var timeProvider = host.Services
        .GetRequiredService<TimeProvider>();

    var nowUtc = timeProvider.GetUtcNow();

    if (collectionJob == "forecasts")
    {
        var timeZone = host.Services
            .GetRequiredService<TimeZoneInfo>();

        var forecastTime = WeatherDataCollectionBackgroundService
            .GetForecastTime(builder.Configuration);

        if (!WeatherDataCollectionBackgroundService
            .IsWithinCollectionWindow(
                nowUtc,
                forecastTime,
                timeZone))
        {
            var localNow = TimeZoneInfo.ConvertTime(
                nowUtc,
                timeZone);

            logger.LogInformation(
                "Skipping scheduled forecast collection at {LocalTime} Swedish time.",
                localNow);

            return;
        }
    }
    else if (collectionJob == "observations")
    {
        var observationTimeUtc =
            ObservationDataCollectionBackgroundService
                .GetObservationTimeUtc(builder.Configuration);

        var currentUtc = nowUtc.ToUniversalTime();

        var windowStart = new DateTimeOffset(
            currentUtc.Year,
            currentUtc.Month,
            currentUtc.Day,
            observationTimeUtc.Hour,
            observationTimeUtc.Minute,
            0,
            TimeSpan.Zero);

        var windowEnd = windowStart.AddHours(1);

        if (currentUtc < windowStart ||
            currentUtc >= windowEnd)
        {
            logger.LogInformation(
                "Skipping scheduled observation collection at {NowUtc}.",
                currentUtc);

            return;
        }
    }
}

// Skapar de index som Clarus behöver innan Workern börjar arbeta
var indexInitializer =
    host.Services.GetRequiredService<MongoDbIndexInitializer>();

await indexInitializer.InitializeAsync();

if (runOnce || runAsContainerJob)
{
    if (collectionJob == "forecasts")
    {
        // Kör prognosinsamlingen direkt och avslutar processen
        var result = await host.Services
            .GetRequiredService<CollectForecastsJob>()
            .RunAsync();

        if (result.Failed > 0)
        {
            throw new InvalidOperationException(
                $"Forecast collection failed for {result.Failed} source/location combination(s).");
        }

        logger.LogInformation(
            "Forecast worker completed successfully. Collected: {Succeeded}, Skipped: {Skipped}.",
            result.Succeeded,
            result.Skipped);
    }
    else if (collectionJob == "observations")
    {
        // Kör observationsinsamling och utvärdering direkt före avslut
        var result = await host.Services
            .GetRequiredService<CollectObservationsJob>()
            .RunAsync();

        await host.Services
            .GetRequiredService<ForecastEvaluationJob>()
            .RunAfterCollectionAsync(result);

        if (result.Failed > 0)
        {
            throw new InvalidOperationException(
                $"Observation collection failed for {result.Failed} station/parameter combination(s).");
        }

        logger.LogInformation(
            "Observation worker completed successfully. Collected: {Succeeded}, Skipped: {Skipped}.",
            result.Succeeded,
            result.Skipped);
    }
    else
    {
        await host.Services
            .GetRequiredService<ForecastBackfillJob>()
            .RunAsync();
    }
}
else
{
    await host.RunAsync();
}
