using System.Globalization;
using Clarus.Application.Evaluation;
using Clarus.Application.Models;

namespace Clarus.Worker.Jobs;

// Bearbetar redan lagrad historik i begränsade datumblock
public class ForecastBackfillJob
{
    private const int BatchDays = 7;

    private readonly ForecastEvaluationService _evaluationService;
    private readonly IReadOnlyList<ForecastEvaluationLocation> _locations;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ForecastBackfillJob> _logger;

    public ForecastBackfillJob(
        ForecastEvaluationService evaluationService,
        ForecastEvaluationJob evaluationJob,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IConfiguration configuration,
        ILogger<ForecastBackfillJob> logger)
    {
        _evaluationService = evaluationService
            ?? throw new ArgumentNullException(nameof(evaluationService));
        _locations = evaluationJob?.Locations
            ?? throw new ArgumentNullException(nameof(evaluationJob));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
        _timeZone = timeZone
            ?? throw new ArgumentNullException(nameof(timeZone));
        _configuration = configuration
            ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var firstDate = ReadDate("Backfill:FirstDate");
        var lastDate = ReadDate("Backfill:LastDate");

        var swedishNow = TimeZoneInfo.ConvertTime(
            _timeProvider.GetUtcNow(), _timeZone);

        var lastCompletedDate = DateOnly
            .FromDateTime(swedishNow.DateTime)
            .AddDays(-1);

        if (firstDate > lastDate || lastDate > lastCompletedDate)
        {
            throw new ArgumentException(
                "Backfill dates must be completed Swedish calendar days in ascending order.");
        }

        var selectedLocations = SelectLocations();

        _logger.LogInformation(
            "Starting backfill for {LocationCount} location(s), {FirstDate} through {LastDate}.",
            selectedLocations.Count, firstDate, lastDate);

        for (var batchStart = firstDate;
            batchStart <= lastDate;)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var remainingDays = lastDate.DayNumber - batchStart.DayNumber;
            var batchEnd = batchStart.AddDays(Math.Min(BatchDays - 1, remainingDays));

            await _evaluationService.EvaluateAsync(
                selectedLocations,
                batchStart,
                batchEnd,
                lastCompletedDate,
                cancellationToken);

            _logger.LogInformation(
                "Backfill completed through {LastDate}.", batchEnd);

            if (batchEnd == lastDate)
            {
                break;
            }

            batchStart = batchEnd.AddDays(1);
        }

        _logger.LogInformation("Backfill completed successfully.");
    }

    private DateOnly ReadDate(string key)
    {
        if (!DateOnly.TryParseExact(
            _configuration[key],
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date))
        {
            throw new ArgumentException($"{key} must use yyyy-MM-dd.");
        }

        return date;
    }

    private IReadOnlyList<ForecastEvaluationLocation> SelectLocations()
    {
        var configured = _configuration["Backfill:Locations"];

        if (string.IsNullOrWhiteSpace(configured))
        {
            return _locations;
        }

        var requestedNames = configured.Split(
            ',', StringSplitOptions.TrimEntries |
                 StringSplitOptions.RemoveEmptyEntries);

        if (requestedNames.Length == 0 ||
            requestedNames.Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != requestedNames.Length)
        {
            throw new ArgumentException(
                "Backfill locations must be unique and nonempty.");
        }

        var selected = _locations.Where(location =>
            requestedNames.Contains(
                location.LocationName, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        if (selected.Length != requestedNames.Length)
        {
            throw new ArgumentException(
                "Backfill contains an unknown location.");
        }

        return selected;
    }
}
