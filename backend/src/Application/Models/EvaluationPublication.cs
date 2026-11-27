namespace Clarus.Application.Models;

public record EvaluationPublication(
    string LocationName,
    string StationId,
    Guid Revision,
    string MethodVersion,
    IReadOnlyDictionary<DateOnly, Guid> AccuracyRevisions,
    IReadOnlyDictionary<DateOnly, Guid> ComparisonRevisions);
