using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Clarus.Infrastructure.Persistence.MongoDb.Documents;

public class EvaluationPublicationDocument
{
    public const string PublicationType = "publication";

    [BsonId]
    public string Id { get; init; } = string.Empty;

    [BsonElement("documentType")]
    public string DocumentType { get; init; } = PublicationType;

    [BsonElement("locationName")]
    public string LocationName { get; init; } = string.Empty;

    [BsonElement("stationId")]
    public string StationId { get; init; } = string.Empty;

    [BsonElement("revision")]
    [BsonGuidRepresentation(GuidRepresentation.Standard)]
    public Guid Revision { get; init; }

    [BsonElement("methodVersion")]
    public string MethodVersion { get; init; } = string.Empty;

    [BsonElement("accuracyRevisions")]
    public Dictionary<string, string> AccuracyRevisions { get; init; } = [];

    [BsonElement("comparisonRevisions")]
    public Dictionary<string, string> ComparisonRevisions { get; init; } = [];

    [BsonElement("contextRevisions")]
    [BsonIgnoreIfNull]
    public Dictionary<string, string>? ContextRevisions { get; init; }

    [BsonElement("previousContextRevisions")]
    [BsonIgnoreIfNull]
    public Dictionary<string, string>? PreviousContextRevisions { get; init; }
}
