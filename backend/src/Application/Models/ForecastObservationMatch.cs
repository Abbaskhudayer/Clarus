namespace Clarus.Application.Models;

public class ForecastObservationMatch
{
    // Representerar en matchning mellan ett prognosvärde och en eller flera observationer
    public ForecastObservationMatch(
        Guid forecastSnapshotId,
        IReadOnlyList<Guid> observationIds,
        string sourceKey,
        string locationName,
        string stationId,
        int parameterId,
        DateTimeOffset forecastRetrievedAtUtc,
        DateTimeOffset observedAtUtc,
        DateTimeOffset? intervalStartUtc,
        int forecastHorizonDays,
        double forecastValue,
        double observedValue)
    {
        ArgumentNullException.ThrowIfNull(observationIds);
    
        if (observationIds.Count == 0 ||
            observationIds.Any(id => id == Guid.Empty) ||
            observationIds.Distinct().Count() != observationIds.Count)
        {
            throw new ArgumentException(
                "At least one unique observation ID is required.",
                nameof(observationIds));
        }

        ForecastSnapshotId = forecastSnapshotId;
        ObservationIds = Array.AsReadOnly(observationIds.ToArray());
        SourceKey = sourceKey;
        LocationName = locationName;
        StationId = stationId;
        ParameterId = parameterId;
        ForecastRetrievedAtUtc = forecastRetrievedAtUtc;
        ObservedAtUtc = observedAtUtc;
        IntervalStartUtc = intervalStartUtc;
        ForecastHorizonDays = forecastHorizonDays;
        ForecastValue = forecastValue;
        ObservedValue = observedValue;
    }

    public Guid ForecastSnapshotId { get; init; }
    public IReadOnlyList<Guid> ObservationIds { get; init; }
    public string SourceKey { get; init; }
    public string LocationName { get; init; }
    public string StationId { get; init; }
    public int ParameterId { get; init; }
    public DateTimeOffset ForecastRetrievedAtUtc { get; init; }
    public DateTimeOffset ObservedAtUtc { get; init; }
    public DateTimeOffset? IntervalStartUtc { get; init; }
    public int ForecastHorizonDays { get; init; }
    public double ForecastValue { get; init; }
    public double ObservedValue { get; init; }
}