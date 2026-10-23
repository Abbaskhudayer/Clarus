namespace Clarus.Application.Models;

// Representerar träffsäkerhet för nederbörd över gemensamma tidsperioder
public class ForecastPrecipitationAccuracyResult
{
    public required int ComparisonCount { get; init; }
    public required int MinimumRequiredComparisons { get; init; }

    // Sammanlagd tidsmässig täckning för de jämförda perioderna
    public required int ComparedHours { get; init; }
    public required int AmountHitCount { get; init; }
    public required double? AmountHitRate { get; init; }

    // Tolerans och tröskelvärden uttryckta per timme
    public required double AmountToleranceMillimetersPerHour { get; init; }
    public required double RainThresholdMillimetersPerHour { get; init; }

    // Genomsnittligt absolutfel per gemensam period
    public required double? MeanAbsoluteErrorMillimeters { get; init; }

    // Genomsnittligt absolutfel normaliserat per timme
    public required double? MeanAbsoluteErrorMillimetersPerHour { get; init; }

    // Regn/uppehåll enligt prognos och observation
    public required int TruePositiveCount { get; init; }
    public required int TrueNegativeCount { get; init; }
    public required int FalsePositiveCount { get; init; }
    public required int FalseNegativeCount { get; init; }
    public required double? Sensitivity { get; init; }
    public required double? Specificity { get; init; }
    public required double? BalancedAccuracy { get; init; }

    // Andelen falsklarm av samtliga prognostiserade regntillfällen
    public required double? FalseAlarmRatio { get; init; }

    // Null innebär otillräckligt underlag eller att Balanced Accuracy inte kan beräknas
    public required double? AccuracyScore { get; init; }
    public required string? AccuracyScoreUnavailableReason { get; init; }
}
