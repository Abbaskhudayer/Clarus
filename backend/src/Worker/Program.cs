using Clarus.Application.Interfaces.Persistence;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Worker;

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

builder.Services.AddSingleton(mongoDbOptions);
builder.Services.AddSingleton<ClarusMongoDatabase>();
builder.Services.AddSingleton<
    IRawWeatherApiResponseRepository,
    MongoRawWeatherApiResponseRepository>();
builder.Services.AddSingleton<MongoDbIndexInitializer>();

builder.Services.AddHostedService<Worker>();

var host = builder.Build();

// Skapar de index som Clarus behöver innan Workern börjar arbeta
var indexInitializer =
    host.Services.GetRequiredService<MongoDbIndexInitializer>();

await indexInitializer.InitializeAsync();

await host.RunAsync();