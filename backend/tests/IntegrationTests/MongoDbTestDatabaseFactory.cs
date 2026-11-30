using Clarus.Infrastructure.Persistence.MongoDb;
using Microsoft.Extensions.Configuration;

namespace Clarus.IntegrationTests;

// Skapar en säker databasanslutning för skrivande integrationstester
internal static class MongoDbTestDatabaseFactory
{
    public static ClarusMongoDatabase CreateDatabase(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = Environment.GetEnvironmentVariable(
            "CLARUS_TEST_MONGODB_URI") ??
            configuration["MongoDb:ConnectionString"];

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "MongoDB connection string is missing from User Secrets.");
        }

        var productionDatabaseName =
            configuration["MongoDb:DatabaseName"]?.Trim();

        if (string.IsNullOrWhiteSpace(productionDatabaseName))
        {
            throw new InvalidOperationException(
                "MongoDB production database name is missing from User Secrets.");
        }

        var testDatabaseName =
            configuration["MongoDb:TestDatabaseName"]?.Trim();

        // Tillåter endast den avsedda testdatabasen
        if (string.IsNullOrWhiteSpace(testDatabaseName) ||
            !string.Equals(
                testDatabaseName,
                "clarus_test",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Integration tests must use the clarus_test database.");
        }

        // Förhindrar att tester skriver till den riktiga databasen
        if (string.Equals(
            testDatabaseName,
            productionDatabaseName,
            StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "The test database must be different from the production database.");
        }

        var options = new MongoDbOptions
        {
            ConnectionString = connectionString,
            DatabaseName = testDatabaseName
        };

        return new ClarusMongoDatabase(options);
    }
}
