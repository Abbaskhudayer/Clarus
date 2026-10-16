using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Clarus.Infrastructure.Persistence.MongoDb.Documents;

// Representerar hur ett rått väder-API-svar lagras som ett dokument i MongoDB
public class RawWeatherApiResponseDocument
{
    public const string CollectionName = "rawWeatherApiResponses";

    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; init; }

    [BsonElement("sourceKey")]
    public string SourceKey { get; init; } = string.Empty;

    [BsonElement("requestedLatitude")]
    public double RequestedLatitude { get; init; }

    [BsonElement("requestedLongitude")]
    public double RequestedLongitude { get; init; }

    [BsonElement("requestUri")]
    public string RequestUri { get; init; } = string.Empty;

    [BsonElement("retrievedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime RetrievedAtUtc { get; init; }

    [BsonElement("rawJson")]
    public string RawJson { get; init; } = string.Empty;

    [BsonElement("expiresAtUtc")]
    [BsonIgnoreIfNull]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? ExpiresAtUtc { get; init; }

    [BsonElement("lastModifiedAtUtc")]
    [BsonIgnoreIfNull]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? LastModifiedAtUtc { get; init; }
}
