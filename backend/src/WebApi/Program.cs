using Clarus.Application.Evaluation;
using Clarus.Application.Forecasts;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Infrastructure.Configuration;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

var builder = WebApplication.CreateBuilder(args);

// Konfiguration av väderorter och observationsstationer
// Läser och validerar konfigurerade väderorter
var locations = builder.Configuration
    .GetSection(WeatherLocationOptions.SectionName)
    .Get<List<WeatherLocationOptions>>()
    ?? [];

if (locations.Count == 0)
{
    throw new InvalidOperationException(
        "At least one weather location must be configured.");
}

var locationNames = new HashSet<string>(
    StringComparer.OrdinalIgnoreCase);

var locationCoordinates = new HashSet<(
    double Latitude,
    double Longitude)>();

foreach (var location in locations)
{
    var coordinate = location.ToCoordinate();

    if (!locationNames.Add(location.Name.Trim()))
    {
        throw new InvalidOperationException(
            $"Duplicate weather location name: {location.Name}.");
    }

    if (!locationCoordinates.Add((
        coordinate.Latitude,
        coordinate.Longitude)))
    {
        throw new InvalidOperationException(
            $"Duplicate weather coordinates: {location.Name}.");
    }
}

// Läser och validerar tillhörande observationsstationer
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

    if (!locationNames.Contains(station.Name.Trim()))
    {
        throw new InvalidOperationException(
            $"Observation location is not configured: {station.Name}.");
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

// Delar orter och stationer med API:ets controllers
builder.Services.AddSingleton<IReadOnlyList<WeatherLocationOptions>>(
    locations.AsReadOnly());

builder.Services.AddSingleton<
    IReadOnlyList<SmhiObservationStationOptions>>(
        observationStations.AsReadOnly());

// Registrerar databasanslutningen först när den behövs
builder.Services.AddSingleton<MongoDbOptions>(provider =>
{
    var configuration =
        provider.GetRequiredService<IConfiguration>();

    var section = configuration.GetSection(
        MongoDbOptions.SectionName);

    return new MongoDbOptions
    {
        ConnectionString = section["ConnectionString"]
            ?? throw new InvalidOperationException(
                "MongoDb:ConnectionString is missing."),

        DatabaseName = section["DatabaseName"]
            ?? throw new InvalidOperationException(
                "MongoDb:DatabaseName is missing.")
    };
});

builder.Services.AddSingleton<ClarusMongoDatabase>();


// Repositories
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

// Registrering av tjänster
builder.Services.AddTransient<ForecastObservationMatchingService>();
builder.Services.AddSingleton<ForecastAccuracyScoringService>();
builder.Services.AddTransient<SourceRankingService>();
builder.Services.AddTransient<AccuracyHistoryService>();
builder.Services.AddTransient<ForecastComparisonService>();
builder.Services.AddTransient<DailyForecastService>();
builder.Services.AddTransient<PublishedEvaluationReader>();
builder.Services.AddTransient(provider =>
    new Lazy<PublishedEvaluationReader>(
        () => provider.GetRequiredService<PublishedEvaluationReader>()));


builder.Services.AddSingleton<TimeProvider>(
    TimeProvider.System);

builder.Services.AddSingleton(
    TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));

// Konfigurerar tillåtna frontend-adresser
var allowedOrigins = builder.Configuration
    .GetSection("Frontend:AllowedOrigins")
    .Get<string[]>()
    ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});


// Registrerar controllers och API-dokumentation
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Swagger
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors("Frontend");
app.MapControllers();

// Kontrollerar att WebApi körs och svarar
app.MapGet("/health", () =>
    Results.Ok(new
    {
        status = "ok"
    }))
    .WithName("Health")
    .WithTags("Health")
    .Produces(StatusCodes.Status200OK);

// Kontrollerar MongoDB via den befintliga databasanslutningen
app.MapGet("/health/mongodb", async (
    IServiceProvider services,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    using var timeout = CancellationTokenSource
        .CreateLinkedTokenSource(cancellationToken);

    timeout.CancelAfter(TimeSpan.FromSeconds(5));

    try
    {
        var database = services
            .GetRequiredService<ClarusMongoDatabase>();

        var collection =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);

        await collection.Database.RunCommandAsync<BsonDocument>(
            new BsonDocument("ping", 1),
            cancellationToken: timeout.Token);

        return Results.Ok(new
        {
            status = "ok"
        });
    }
    catch (OperationCanceledException)
        when (cancellationToken.IsCancellationRequested)
    {
        throw;
    }
    catch (Exception exception)
    {
        logger.LogError(
            exception,
            "MongoDB health check failed.");

        return Results.Problem(
            title: "MongoDB connection failed",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
})
.WithName("MongoDbHealth")
.WithTags("Health")
.Produces(StatusCodes.Status200OK)
.ProducesProblem(StatusCodes.Status503ServiceUnavailable);

app.Run();

// Gör det möjligt för integrationstester att starta WebApi
public partial class Program
{
}
