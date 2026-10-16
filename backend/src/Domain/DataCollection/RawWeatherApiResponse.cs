namespace Clarus.Domain.DataCollection;

// Representerar ett oförändrat råsvar från ett väder-API för en specifik plats och hämtningstidpunkt
public class RawWeatherApiResponse
{
    // Skapar en ny rådatapost med ett nytt unikt id
    public RawWeatherApiResponse(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        Uri requestUri,
        DateTimeOffset retrievedAtUtc,
        string rawJson,
        DateTimeOffset? expiresAtUtc = null,
        DateTimeOffset? lastModifiedAtUtc = null)
        : this(
            Guid.NewGuid(),
            sourceKey,
            requestedLatitude,
            requestedLongitude,
            requestUri,
            retrievedAtUtc,
            rawJson,
            expiresAtUtc,
            lastModifiedAtUtc)
    {
    }

    // Återskapar en redan befintlig rådatapost med dess ursprungliga id
    public RawWeatherApiResponse(
        Guid id,
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        Uri requestUri,
        DateTimeOffset retrievedAtUtc,
        string rawJson,
        DateTimeOffset? expiresAtUtc = null,
        DateTimeOffset? lastModifiedAtUtc = null)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Id cannot be empty.",
                nameof(id));
        }

        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            throw new ArgumentException(
                "Source key is required.",
                nameof(sourceKey));
        }

        if (IsLatitudeInvalid(requestedLatitude))
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedLatitude),
                "Latitude must be between -90 and 90.");
        }

        if (IsLongitudeInvalid(requestedLongitude))
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedLongitude),
                "Longitude must be between -180 and 180.");
        }

        ArgumentNullException.ThrowIfNull(requestUri);

        if (!requestUri.IsAbsoluteUri)
        {
            throw new ArgumentException(
                "Request URI must be absolute.",
                nameof(requestUri));
        }

        if (retrievedAtUtc == default)
        {
            throw new ArgumentException(
                "Retrieved time is required.",
                nameof(retrievedAtUtc));
        }

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            throw new ArgumentException(
                "Raw JSON is required.",
                nameof(rawJson));
        }

        Id = id;
        SourceKey = sourceKey.Trim();
        RequestedLatitude = requestedLatitude;
        RequestedLongitude = requestedLongitude;
        RequestUri = requestUri;
        RetrievedAtUtc = retrievedAtUtc.ToUniversalTime();
        RawJson = rawJson;
        ExpiresAtUtc = expiresAtUtc?.ToUniversalTime();
        LastModifiedAtUtc = lastModifiedAtUtc?.ToUniversalTime();
    }

    public Guid Id { get; init; }

    public string SourceKey { get; init; }

    public double RequestedLatitude { get; init; }

    public double RequestedLongitude { get; init; }

    public Uri RequestUri { get; init; }

    public DateTimeOffset RetrievedAtUtc { get; init; }

    public string RawJson { get; init; }

    // HTTP-cachens giltighetstid och senaste ändringstid
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    public DateTimeOffset? LastModifiedAtUtc { get; init; }

    private static bool IsLatitudeInvalid(double latitude)
    {
        return !double.IsFinite(latitude) ||
               latitude is < -90 or > 90;
    }

    private static bool IsLongitudeInvalid(double longitude)
    {
        return !double.IsFinite(longitude) ||
               longitude is < -180 or > 180;
    }
}
