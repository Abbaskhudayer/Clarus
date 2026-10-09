using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb;

// Skapar och tillhandahåller åtkomst till Clarus MongoDB-databas
public class ClarusMongoDatabase
{
    private readonly IMongoDatabase _database;

    public ClarusMongoDatabase(MongoDbOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            throw new ArgumentException(
                "MongoDB connection string is required.",
                nameof(options));
        }

        if (string.IsNullOrWhiteSpace(options.DatabaseName))
        {
            throw new ArgumentException(
                "MongoDB database name is required.",
                nameof(options));
        }

        var client = new MongoClient(options.ConnectionString);
        _database = client.GetDatabase(options.DatabaseName);
    }

    // Hämtar en MongoDB-collection med angiven dokumenttyp
    public IMongoCollection<TDocument> GetCollection<TDocument>(
        string collectionName)
    {
        if (string.IsNullOrWhiteSpace(collectionName))
        {
            throw new ArgumentException(
                "Collection name is required.",
                nameof(collectionName));
        }

        return _database.GetCollection<TDocument>(collectionName);
    }
}