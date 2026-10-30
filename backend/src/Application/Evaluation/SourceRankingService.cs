using Clarus.Application.Models;
using Clarus.Domain.Locations;

namespace Clarus.Application.Evaluation;

// Samordnar träffsäkerhetsberäkning och rangordning av prognoskällor
public class SourceRankingService
{
    private const int MinForecastHorizonDays = 1;
    private const int MaxForecastHorizonDays = 7;

    private readonly ForecastObservationMatchingService _matchingService;
    private readonly ForecastAccuracyScoringService _scoringService;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public SourceRankingService(
        ForecastObservationMatchingService matchingService,
        ForecastAccuracyScoringService scoringService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone)
    {
        _matchingService = matchingService
            ?? throw new ArgumentNullException(nameof(matchingService));

        _scoringService = scoringService
            ?? throw new ArgumentNullException(nameof(scoringService));

        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));

        _timeZone = timeZone
            ?? throw new ArgumentNullException(nameof(timeZone));
    }

    // Hämtar jämförelseunderlag och rankar källorna för vald prognosdag
    public async Task<SourceRankingResult> GetRankingsAsync(
        string locationName,
        string stationId,
        GeographicCoordinate requestedCoordinate,
        int horizonDays,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(locationName))
        {
            throw new ArgumentException(
                "Location name is required.",
                nameof(locationName));
        }

        if (string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException(
                "Station ID is required.",
                nameof(stationId));
        }

        ArgumentNullException.ThrowIfNull(requestedCoordinate);

        if (horizonDays is < MinForecastHorizonDays or > MaxForecastHorizonDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonDays),
                "Forecast horizon must be between 1 and 7.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        locationName = locationName.Trim();
        stationId = stationId.Trim();

        // Använder senaste avslutade kalenderdagen i svensk tid
        var swedishNow = TimeZoneInfo.ConvertTime(
            _timeProvider.GetUtcNow(),
            _timeZone);

        var lastObservationDate = DateOnly
            .FromDateTime(swedishNow.DateTime)
            .AddDays(-1);

        // Hämtar matchande observationer för den senaste avslutade dagen
        var matches = await _matchingService.GetMatchesAsync(
            locationName,
            stationId,
            requestedCoordinate.Latitude,
            requestedCoordinate.Longitude,
            lastObservationDate,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        // Återanvänder den befintliga poängberäkningen för att ranka källorna
        var accuracyResults = _scoringService.Calculate(
            matches,
            locationName,
            stationId,
            lastObservationDate);

        // Giltiga totalbetyg sorteras högst, därefter saknade betyg
        var sortedResults = accuracyResults
            .Where(result =>
                result.ForecastHorizonDays == horizonDays)
            .OrderByDescending(result => result.TotalScore)
            .ThenBy(
                result => result.SourceKey,
                StringComparer.Ordinal)
            .ToArray();

        if (sortedResults.Length == 0)
        {
            throw new InvalidOperationException(
                "No forecast sources were available for ranking.");
        }

        var rankings = new List<SourceRankingEntry>(
            sortedResults.Length);

        double? previousScore = null;
        int? previousRank = null;

        for (var index = 0; index < sortedResults.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var accuracy = sortedResults[index];
            int? rank = null;

            if (accuracy.TotalScore is double score)
            {
                // Lika totalbetyg ger samma placering
                rank = previousScore == score
                    ? previousRank
                    : index + 1;

                previousScore = score;
                previousRank = rank;
            }

            // En källa som saknar totalbetyg kan inte få någon placering
            rankings.Add(new SourceRankingEntry(
                rank,
                accuracy));
        }

        return new SourceRankingResult(
            locationName,
            stationId,
            horizonDays,
            sortedResults[0].FirstObservationDate,
            sortedResults[0].LastObservationDate,
            rankings.AsReadOnly());
    }
}
