namespace Clarus.Application.Models;

public record EvaluationPublication(
    string LocationName,
    string StationId,
    Guid Revision,
    string MethodVersion,
    IReadOnlyDictionary<DateOnly, Guid> AccuracyRevisions,
    IReadOnlyDictionary<DateOnly, Guid> ComparisonRevisions)
{
    public IReadOnlyDictionary<string, Guid> ContextRevisions { get; init; } =
        new Dictionary<string, Guid>();

    public IReadOnlyDictionary<string, Guid> PreviousContextRevisions { get; init; } =
        new Dictionary<string, Guid>();
}
