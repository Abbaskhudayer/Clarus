using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Clarus.Infrastructure.Persistence.MongoDb.Documents;

public class ForecastComparisonDocument
{
    public const string CollectionName = "forecastComparisons";

    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; init; }

    [BsonElement("locationName")]
    public string LocationName { get; init; } = string.Empty;

    [BsonElement("stationId")]
    public string StationId { get; init; } = string.Empty;

    [BsonElement("weatherDate")]
    public string WeatherDate { get; init; } = string.Empty;

    [BsonElement("forecastHorizonDays")]
    public int ForecastHorizonDays { get; init; }

    [BsonElement("revision")]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Revision { get; init; }

    [BsonElement("methodVersion")]
    public string MethodVersion { get; init; } = string.Empty;

    [BsonElement("calculatedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CalculatedAtUtc { get; init; }

    [BsonElement("retiredAtUtc")]
    [BsonIgnoreIfNull]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? RetiredAtUtc { get; init; }

    [BsonElement("matches")]
    public List<ForecastComparisonEntryDocument> Matches { get; init; } = [];
}

public class ForecastComparisonEntryDocument
{
    [BsonElement("forecastSnapshotId")]
    public string ForecastSnapshotId { get; init; } = string.Empty;

    [BsonElement("observationIds")]
    public List<string> ObservationIds { get; init; } = [];

    [BsonElement("sourceKey")]
    public string SourceKey { get; init; } = string.Empty;

    [BsonElement("parameterId")]
    public int ParameterId { get; init; }

    [BsonElement("forecastRetrievedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime ForecastRetrievedAtUtc { get; init; }

    [BsonElement("observedAtUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime ObservedAtUtc { get; init; }

    [BsonElement("intervalStartUtc")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? IntervalStartUtc { get; init; }

    [BsonElement("forecastValue")]
    public double ForecastValue { get; init; }

    [BsonElement("observedValue")]
    public double ObservedValue { get; init; }
}
