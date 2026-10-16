namespace Clarus.Application.Models;

public class ForecastApiResult
{
    // Representerar resultatet från en väderprognos-API-förfrågan.
    public ForecastApiResult(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        Uri requestUri,
        DateTimeOffset retrievedAtUtc,
        string rawJson,
        DateTimeOffset? expiresAtUtc = null,
        DateTimeOffset? lastModifiedAtUtc = null)
    {
        SourceKey = sourceKey;
        RequestedLatitude = requestedLatitude;
        RequestedLongitude = requestedLongitude;
        RequestUri = requestUri;
        RetrievedAtUtc = retrievedAtUtc;
        RawJson = rawJson;
        ExpiresAtUtc = expiresAtUtc;
        LastModifiedAtUtc = lastModifiedAtUtc;
    }

    public string SourceKey { get; init; }

    public double RequestedLatitude { get; init; }

    public double RequestedLongitude { get; init; }

    public Uri RequestUri { get; init; }

    public DateTimeOffset RetrievedAtUtc { get; init; }

    public string RawJson { get; init; }

    public DateTimeOffset? ExpiresAtUtc { get; init; }

    public DateTimeOffset? LastModifiedAtUtc { get; init; }
}
