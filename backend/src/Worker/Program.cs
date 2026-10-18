using System.Net;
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

// Läser MongoDB-inställningarna från konfigurationen, exempelvis User Secrets lokalt
var mongoDbSection = builder.Configuration.GetSection(MongoDbOptions.SectionName);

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

var coordinates = new HashSet<(double Latitude, double Longitude)>();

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

// Läser MET Norways kontaktuppgift från säker konfiguration
var metNorwayUserAgent = builder.Configuration["MetNorway:UserAgent"];

if (string.IsNullOrWhiteSpace(metNorwayUserAgent))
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

    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        metNorwayUserAgent);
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

// Delad konfiguration och tidsinformation
builder.Services.AddSingleton<IReadOnlyList<WeatherLocationOptions>>(
    locations);

builder.Services.AddSingleton<TimeProvider>(
    TimeProvider.System);

builder.Services.AddSingleton(
    TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));

// Registrerar insamlingsjobbet och dess schemaläggning
builder.Services.AddSingleton<CollectForecastsJob>();

// Lokal schemaläggning används när inget annat körläge har valts
if (!runOnce && !runAsContainerJob)
{
    builder.Services.AddHostedService<
        WeatherDataCollectionBackgroundService>();
}

using var host = builder.Build();

var logger = host.Services
    .GetRequiredService<ILoggerFactory>()
    .CreateLogger("Clarus.Worker");

// Kontrollerar att Azures schemalagda start motsvarar rätt svensk tid
if (runAsContainerJob && !runOnce)
{
    var timeProvider = host.Services
        .GetRequiredService<TimeProvider>();

    var timeZone = host.Services
        .GetRequiredService<TimeZoneInfo>();

    var forecastTime = WeatherDataCollectionBackgroundService
        .GetForecastTime(builder.Configuration);

    var nowUtc = timeProvider.GetUtcNow();

    if (!WeatherDataCollectionBackgroundService
        .IsWithinCollectionWindow(nowUtc, forecastTime, timeZone))
    {
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, timeZone);

        logger.LogInformation(
            "Skipping scheduled collection at {LocalTime} Swedish time.",
            localNow);

        return;
    }
}

// Skapar de index som Clarus behöver innan Workern börjar arbeta
var indexInitializer =
    host.Services.GetRequiredService<MongoDbIndexInitializer>();

await indexInitializer.InitializeAsync();

if (runOnce || runAsContainerJob)
{
    // Kör insamlingen direkt och avslutar processen
    var result = await host.Services
        .GetRequiredService<CollectForecastsJob>()
        .RunAsync();

    if (result.Failed > 0)
    {
        throw new InvalidOperationException(
            $"Forecast collection failed for {result.Failed} source/location combination(s).");
    }

    logger.LogInformation(
        "Worker completed successfully. Collected: {Succeeded}, Skipped: {Skipped}.",
        result.Succeeded,
        result.Skipped);
}
else
{
    await host.RunAsync();
}
