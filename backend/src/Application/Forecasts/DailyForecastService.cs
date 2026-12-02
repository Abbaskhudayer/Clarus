using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.Application.Forecasts;

// Sammanställer sparade prognospunkter för sju framtida svenska kalenderdygn
public class DailyForecastService
{
    private static readonly string[] SourceKeys = ["smhi-snow", "met-norway", "dwd-icon"];

    private readonly IForecastRepository _forecasts;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public DailyForecastService(
        IForecastRepository forecasts,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone)
    {
        _forecasts = forecasts ?? throw new ArgumentNullException(nameof(forecasts));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    }

    public async Task<DailyForecastResult> GetAsync(
        string locationName,
        GeographicCoordinate coordinate,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locationName);
        ArgumentNullException.ThrowIfNull(coordinate);

        var baseDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(
            _timeProvider.GetUtcNow(), _timeZone).DateTime);

        // En fråga per källa räcker för samtliga dygn och parametrar
        var snapshotTasks = SourceKeys.Select(source => _forecasts.GetLatestAsync(
            source, coordinate.Latitude, coordinate.Longitude, cancellationToken)).ToArray();
        var snapshots = await Task.WhenAll(snapshotTasks);

        var days = new List<DailyForecastDay>(7);
        for (var horizon = 1; horizon <= 7; horizon++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var date = baseDate.AddDays(horizon);
            // Varje lokal midnatt omvandlas separat vid sommar- och vintertid
            var startUtc = ToUtc(date);
            var endUtc = ToUtc(date.AddDays(1));
            var sources = SourceKeys.Select((key, index) =>
                Summarize(key, snapshots[index], startUtc, endUtc)).ToArray();
            days.Add(new DailyForecastDay(horizon, date, sources));
        }

        return new DailyForecastResult(locationName.Trim(), baseDate, days);
    }

    private DateTimeOffset ToUtc(DateOnly date) => new(
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), _timeZone));

    private static DailyForecastSource Summarize(
        string sourceKey,
        ForecastSnapshot? snapshot,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        if (snapshot is null)
        {
            var missing = new DailyForecastParameter(null, false, "Ingen sparad prognos finns.");
            return new DailyForecastSource(sourceKey, null, false, missing, missing, missing);
        }

        var temperature = CalculatePointMean(snapshot, sourceKey, startUtc, endUtc,
            point => point.TemperatureCelsius);
        var wind = CalculatePointMean(snapshot, sourceKey, startUtc, endUtc,
            point => point.WindSpeedMetersPerSecond);
        var precipitation = CalculatePrecipitation(snapshot, startUtc, endUtc);

        return new DailyForecastSource(
            sourceKey, snapshot.RetrievedAtUtc,
            temperature.HasCoverage && wind.HasCoverage && precipitation.HasCoverage,
            temperature, wind, precipitation);
    }

    private static DailyForecastParameter CalculatePointMean(
        ForecastSnapshot snapshot,
        string sourceKey,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        Func<ForecastTimePoint, double?> selectValue)
    {
        var points = snapshot.Values;
        var cursor = startUtc;
        double weightedSum = 0;
        long coveredTicks = 0;
        var longestNormalStep = sourceKey switch
        {
            "smhi-snow" => TimeSpan.FromHours(12),
            "met-norway" => TimeSpan.FromHours(6),
            _ => TimeSpan.FromHours(1)
        };

        // Mittpunkter ger glesa och täta prognospunkter proportionell tidsvikt
        for (var index = 1; index < points.Count - 1; index++)
        {
            var previous = points[index - 1];
            var current = points[index];
            var next = points[index + 1];
            var cellStart = Midpoint(previous.ValidAtUtc, current.ValidAtUtc);
            var cellEnd = Midpoint(current.ValidAtUtc, next.ValidAtUtc);
            if (cellEnd <= startUtc || cellStart >= endUtc) continue;

            var clippedStart = cellStart > startUtc ? cellStart : startUtc;
            var clippedEnd = cellEnd < endUtc ? cellEnd : endUtc;
            var value = selectValue(current);
            if (clippedStart != cursor || !value.HasValue ||
                current.ValidAtUtc - previous.ValidAtUtc > longestNormalStep ||
                next.ValidAtUtc - current.ValidAtUtc > longestNormalStep)
            {
                return new DailyForecastParameter(null, false,
                    "Prognospunkter saknas för delar av dygnet.");
            }

            var ticks = (clippedEnd - clippedStart).Ticks;
            weightedSum += value.Value * ticks;
            coveredTicks += ticks;
            cursor = clippedEnd;
        }

        if (cursor != endUtc || coveredTicks != (endUtc - startUtc).Ticks)
        {
            return new DailyForecastParameter(null, false,
                "Prognospunkter saknas vid dygnets gräns.");
        }

        return new DailyForecastParameter(weightedSum / coveredTicks, true, null);
    }

    private static DateTimeOffset Midpoint(DateTimeOffset first, DateTimeOffset second) =>
        first.AddTicks((second - first).Ticks / 2);

    private static DailyForecastParameter CalculatePrecipitation(
        ForecastSnapshot snapshot,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        var intervals = snapshot.Values
            .Where(point => point.PrecipitationMillimeters.HasValue &&
                point.PrecipitationIntervalStartUtc.HasValue &&
                point.PrecipitationIntervalStartUtc.Value < endUtc &&
                point.ValidAtUtc > startUtc)
            .OrderBy(point => point.PrecipitationIntervalStartUtc)
            .ToArray();

        var cursor = startUtc;
        var sum = 0.0;
        var crossesWithPositiveAmount = false;
        foreach (var interval in intervals)
        {
            var intervalStart = interval.PrecipitationIntervalStartUtc!.Value;
            var clippedStart = intervalStart > startUtc ? intervalStart : startUtc;
            var clippedEnd = interval.ValidAtUtc < endUtc ? interval.ValidAtUtc : endUtc;
            // Sammanhängande intervall krävs; överlapp får aldrig dubbelräknas
            if (clippedStart != cursor || clippedEnd <= clippedStart)
            {
                return new DailyForecastParameter(null, false,
                    "Nederbördsintervall saknas eller överlappar.");
            }

            if (interval.PrecipitationMillimeters!.Value > 0 &&
                (intervalStart < startUtc || interval.ValidAtUtc > endUtc))
            {
                crossesWithPositiveAmount = true;
            }
            else
            {
                sum += interval.PrecipitationMillimeters.Value;
            }

            cursor = clippedEnd;
        }

        if (cursor != endUtc)
        {
            return new DailyForecastParameter(null, false,
                "Nederbördsintervall saknas för delar av dygnet.");
        }

        return crossesWithPositiveAmount
            ? new DailyForecastParameter(null, true,
                "Ett nederbördsintervall med positiv mängd passerar midnatt.")
            : new DailyForecastParameter(sum, true, null);
    }
}

public record DailyForecastResult(
    string Location,
    DateOnly BaseDate,
    IReadOnlyList<DailyForecastDay> Days);

public record DailyForecastDay(
    int HorizonDays,
    DateOnly Date,
    IReadOnlyList<DailyForecastSource> Sources);

public record DailyForecastSource(
    string SourceKey,
    DateTimeOffset? RetrievedAtUtc,
    bool HasSufficientCoverage,
    DailyForecastParameter Temperature,
    DailyForecastParameter Wind,
    DailyForecastParameter Precipitation);

public record DailyForecastParameter(
    double? Value,
    bool HasCoverage,
    string? UnavailableReason);
