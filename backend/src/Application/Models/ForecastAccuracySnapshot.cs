namespace Clarus.Application.Models;

public record ForecastAccuracySnapshot(
    string LocationName,
    string StationId,
    DateOnly WindowEndDate,
    Guid Revision,
    string MethodVersion,
    DateTimeOffset CalculatedAtUtc,
    IReadOnlyList<ForecastAccuracyResult> Results);
