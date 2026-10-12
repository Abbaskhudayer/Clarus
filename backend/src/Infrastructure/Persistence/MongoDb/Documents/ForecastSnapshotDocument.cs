using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Clarus.Infrastructure.Persistence.MongoDb.Documents;

// Representerar ett prognossnapshot i MongoDB
public class ForecastSnapshotDocument
{
    public const string CollectionName = "forecastSnapshots";

    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; init; }

    [BsonElement("rawWeatherApiResponseId")]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid RawWeatherApiResponseId { get; init; }

    [BsonElement("sourceKey")]
    public string SourceKey { get; init; } = string.Empty;

    [BsonElement("requestedLatitude")]
    public double RequestedLatitude { get; init; }

    [BsonElement("requestedLongitude")]
    public double RequestedLongitude { get; init; }

    [BsonElement("forecastLatitude")]
    public double ForecastLatitude { get; init; }

    [BsonElement("forecastLongitude")]
    public double ForecastLongitude { get; init; }

    [BsonElement("retrievedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime RetrievedAtUtc { get; init; }

    [BsonElement("forecastCreatedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? ForecastCreatedAtUtc { get; init; }

    [BsonElement("forecastReferenceTimeUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? ForecastReferenceTimeUtc { get; init; }

    // Samtliga prognostidpunkter sparas i samma dokument
    [BsonElement("values")]
    public List<ForecastTimePointDocument> Values { get; init; } = [];
}

// Representerar en prognostidpunkt inuti ett snapshotdokument
public class ForecastTimePointDocument
{
    [BsonElement("validAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime ValidAtUtc { get; init; }

    [BsonElement("precipitationIntervalStartUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? PrecipitationIntervalStartUtc { get; init; }

    [BsonElement("temperatureCelsius")]
    public double? TemperatureCelsius { get; init; }

    [BsonElement("windSpeedMetersPerSecond")]
    public double? WindSpeedMetersPerSecond { get; init; }

    [BsonElement("precipitationMillimeters")]
    public double? PrecipitationMillimeters { get; init; }
}
