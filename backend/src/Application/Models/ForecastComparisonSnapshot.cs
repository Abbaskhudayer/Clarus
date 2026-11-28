namespace Clarus.Application.Models;

public record ForecastComparisonSnapshot(
    string LocationName,
    string StationId,
    DateOnly WeatherDate,
    int ForecastHorizonDays,
    Guid Revision,
    string MethodVersion,
    DateTimeOffset CalculatedAtUtc,
    IReadOnlyList<ForecastObservationMatch> Matches);
