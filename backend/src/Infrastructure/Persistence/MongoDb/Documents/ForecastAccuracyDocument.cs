using Clarus.Application.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Clarus.Infrastructure.Persistence.MongoDb.Documents;

public class ForecastAccuracyDocument
{
    public const string CollectionName = "forecastAccuracy";
    public const string ResultType = "result";

    [BsonId]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Id { get; init; }

    [BsonElement("documentType")]
    public string DocumentType { get; init; } = ResultType;

    [BsonElement("locationName")]
    public string LocationName { get; init; } = string.Empty;

    [BsonElement("stationId")]
    public string StationId { get; init; } = string.Empty;

    [BsonElement("windowEndDate")]
    public string WindowEndDate { get; init; } = string.Empty;

    [BsonElement("context")]
    [BsonIgnoreIfNull]
    public string? Context { get; init; }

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

    [BsonElement("results")]
    public List<ForecastAccuracyEntryDocument> Results { get; init; } = [];
}

public class ForecastAccuracyEntryDocument
{
    [BsonElement("windowEndDate")]
    [BsonIgnoreIfNull]
    public string? WindowEndDate { get; init; }

    [BsonElement("sourceKey")]
    public string SourceKey { get; init; } = string.Empty;

    [BsonElement("forecastHorizonDays")]
    public int ForecastHorizonDays { get; init; }

    [BsonElement("temperature")]
    public ForecastParameterAccuracyResult Temperature { get; init; } = null!;

    [BsonElement("wind")]
    public ForecastParameterAccuracyResult Wind { get; init; } = null!;

    [BsonElement("precipitation")]
    public ForecastPrecipitationAccuracyResult Precipitation { get; init; } = null!;

    [BsonElement("totalScore")]
    public double? TotalScore { get; init; }

    [BsonElement("totalScoreUnavailableReason")]
    public string? TotalScoreUnavailableReason { get; init; }
}
