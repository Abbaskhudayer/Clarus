namespace Clarus.Application.Models;

// Representerar träffsäkerhet för temperatur eller vindhastighet
public class ForecastParameterAccuracyResult
{
    // 1 = temperatur, 4 = vindhastighet
    public required int ParameterId { get; init; }
    public required int ComparisonCount { get; init; }
    public required int MinimumRequiredComparisons { get; init; }
    public required int HitCount { get; init; }

    // Andelen träffar anges mellan 0 och 1
    public required double? HitRate { get; init; }

    // Toleransen anges i °C eller m/s beroende på parameter
    public required double Tolerance { get; init; }

    // Genomsnittligt absolutfel i °C eller m/s
    public required double? MeanAbsoluteError { get; init; }

    // Null innebär att antalet giltiga jämförelser är otillräckligt
    public required double? AccuracyScore { get; init; }
    public required string? AccuracyScoreUnavailableReason { get; init; }
}
