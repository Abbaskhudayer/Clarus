namespace Clarus.Application.Models;

// Samlar träffsäkerhetsresultatet för en källa, ort och prognoshorisont
public class ForecastAccuracyResult
{
    public required string SourceKey { get; init; }
    public required string LocationName { get; init; }
    public required string StationId { get; init; }
    public required int ForecastHorizonDays { get; init; }

    // Historikperiodens datum anges i svensk tid
    public required DateOnly FirstObservationDate { get; init; }
    public required DateOnly LastObservationDate { get; init; }
    public required ForecastParameterAccuracyResult Temperature { get; init; }
    public required ForecastParameterAccuracyResult Wind { get; init; }
    public required ForecastPrecipitationAccuracyResult Precipitation { get; init; }

    // Null innebär att en eller flera nödvändiga delpoäng inte kan beräknas
    public required double? TotalScore { get; init; }
    public required string? TotalScoreUnavailableReason { get; init; }
}
