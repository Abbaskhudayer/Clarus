namespace Clarus.Application.Models;

// Samlar historiska träffsäkerhetsbetyg för en ort och prognosdag
public record AccuracyHistoryResult(
    string LocationName,
    string StationId,
    int ForecastHorizonDays,
    int RollingWindowDays,
    DateOnly FirstDate,
    DateOnly LastDate,
    IReadOnlyList<AccuracyHistoryPoint> Points);

// Representerar en källas betyg för ett rullande tidsfönster
public record AccuracyHistoryPoint(
    DateOnly WindowEndDate,
    string SourceKey,
    double? TotalScore,
    string? TotalScoreUnavailableReason,
    double? TemperatureScore,
    int TemperatureComparisonCount,
    double? WindScore,
    int WindComparisonCount,
    double? PrecipitationScore,
    int PrecipitationComparisonCount);
