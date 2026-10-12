using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Infrastructure.Configuration;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Infrastructure.WeatherApis.Smhi;
using Clarus.Worker.Jobs;
using Clarus.Worker.Scheduling;

var builder = Host.CreateApplicationBuilder(args);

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
builder.Services.AddHttpClient<
    IForecastApiClient,
    SmhiForecastClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddTransient<
    IForecastSnapshotMapper,
    SmhiForecastMapper>();

builder.Services.AddScoped<CollectForecastsService>();

// Delad konfiguration och tidsinformation
builder.Services.AddSingleton<IReadOnlyList<WeatherLocationOptions>>(
    locations);

builder.Services.AddSingleton<TimeProvider>(
    TimeProvider.System);

builder.Services.AddSingleton(
    TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));

// Registrerar insamlingsjobbet och dess schemaläggning
builder.Services.AddSingleton<CollectForecastsJob>();

builder.Services.AddHostedService<
    WeatherDataCollectionBackgroundService>();

var host = builder.Build();

// Skapar de index som Clarus behöver innan Workern börjar arbeta
var indexInitializer =
    host.Services.GetRequiredService<MongoDbIndexInitializer>();

await indexInitializer.InitializeAsync();

await host.RunAsync();
