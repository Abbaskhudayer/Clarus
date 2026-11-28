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
        if (horizonDays is < MinForecastHorizonDays or > MaxForecastHorizonDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonDays),
                "Forecast horizon must be between 1 and 7.");
        }

        var results = await GetAllRankingsAsync(
            locationName, stationId, requestedCoordinate, cancellationToken);
        return results.Single(result => result.ForecastHorizonDays == horizonDays);
    }

    public async Task<IReadOnlyList<SourceRankingResult>> GetAllRankingsAsync(
        string locationName,
        string stationId,
        GeographicCoordinate requestedCoordinate,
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

        return RankAccuracyResults(accuracyResults, locationName, stationId, cancellationToken);
    }

    // Rangordnar redan beräknade betyg utan att hämta historisk data
    public IReadOnlyList<SourceRankingResult> RankAccuracyResults(
        IReadOnlyList<ForecastAccuracyResult> accuracyResults,
        string locationName,
        string stationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accuracyResults);

        if (string.IsNullOrWhiteSpace(locationName) ||
            string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException("Location name and station ID are required.");
        }

        locationName = locationName.Trim();
        stationId = stationId.Trim();

        return accuracyResults
            .GroupBy(result => result.ForecastHorizonDays)
            .OrderBy(group => group.Key)
            .Select(group => RankHorizon(locationName, stationId, group, cancellationToken))
            .ToArray();
    }

    private static SourceRankingResult RankHorizon(
        string locationName,
        string stationId,
        IGrouping<int, ForecastAccuracyResult> horizon,
        CancellationToken cancellationToken)
    {
        // Giltiga totalbetyg sorteras högst, därefter saknade betyg
        var sortedResults = horizon
            .OrderByDescending(result => result.TotalScore)
            .ThenBy(
                result => result.SourceKey,
                StringComparer.Ordinal)
            .ToArray();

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
            horizon.Key,
            sortedResults[0].FirstObservationDate,
            sortedResults[0].LastObservationDate,
            rankings.AsReadOnly());
    }
}
