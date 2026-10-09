namespace Clarus.Infrastructure.Persistence.MongoDb;

// Konfiguration för MongoDB-anslutning
public class MongoDbOptions
{
    public const string SectionName = "MongoDb";
    public string ConnectionString { get; init; } = string.Empty; 
    public string DatabaseName { get; init; } = string.Empty;
}