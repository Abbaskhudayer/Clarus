using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Clarus.Infrastructure.Persistence.MongoDb.Documents;

// Representerar ett uppmätt vädervärde i MongoDB
public class WeatherObservationDocument
{
    public const string CollectionName = "weatherObservations";

    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; init; }

    [BsonElement("rawWeatherApiResponseId")]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid RawWeatherApiResponseId { get; init; }

    [BsonElement("sourceKey")]
    public string SourceKey { get; init; } = string.Empty;

    [BsonElement("locationName")]
    public string LocationName { get; init; } = string.Empty;

    [BsonElement("stationId")]
    public string StationId { get; init; } = string.Empty;

    [BsonElement("stationName")]
    public string StationName { get; init; } = string.Empty;

    [BsonElement("stationLatitude")]
    public double StationLatitude { get; init; }

    [BsonElement("stationLongitude")]
    public double StationLongitude { get; init; }

    [BsonElement("parameterId")]
    public int ParameterId { get; init; }

    [BsonElement("observedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime ObservedAtUtc { get; init; }

    [BsonElement("intervalStartUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? IntervalStartUtc { get; init; }

    [BsonElement("value")]
    public double Value { get; init; }

    [BsonElement("unit")]
    public string Unit { get; init; } = string.Empty;

    [BsonElement("quality")]
    public string Quality { get; init; } = string.Empty;

    [BsonElement("retrievedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime RetrievedAtUtc { get; init; }
}
