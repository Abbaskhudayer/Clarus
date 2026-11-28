using Clarus.Domain.Locations;

namespace Clarus.Application.Models;

public record ForecastEvaluationLocation(
    string LocationName,
    string StationId,
    GeographicCoordinate RequestedCoordinate);
