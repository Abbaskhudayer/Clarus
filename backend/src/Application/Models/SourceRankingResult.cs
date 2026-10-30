namespace Clarus.Application.Models;

// Samlar rankingen för en ort, prognosdag och historikperiod
public record SourceRankingResult(
    string LocationName,
    string StationId,
    int ForecastHorizonDays,
    DateOnly FirstObservationDate,
    DateOnly LastObservationDate,
    IReadOnlyList<SourceRankingEntry> Rankings);

// Representerar en enskild källas ranking och dess prognosnoggrannhet
public record SourceRankingEntry(
    int? Rank,
    ForecastAccuracyResult Accuracy);
