import type {
  WeatherLocationResponse,
} from "../../shared/types/weatherApi";

type OverviewHeaderProps = {
  locations: readonly WeatherLocationResponse[];
  selectedLocation: string;
  lastObservationDate: string | null;
  isLoadingLocations: boolean;
  onLocationChange: (location: string) => void;
};

function formatDate(date: string): string {
  return new Intl.DateTimeFormat("sv-SE", {
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  }).format(new Date(`${date}T12:00:00Z`));
}

export function OverviewHeader({
  locations,
  selectedLocation,
  lastObservationDate,
  isLoadingLocations,
  onLocationChange,
}: OverviewHeaderProps) {
  return (
    <header className="overview-header">
      <div className="overview-header__top">
        <div className="overview-header__heading">
          <h1>Översikt</h1>
          <p>Prognosanalys och träffsäkerhet för väderprognoser</p>
        </div>

        <div className="overview-header__right">
          <div className="overview-header__controls">
            <label className="overview-header__control overview-header__control--location">
              <span className="visually-hidden">Välj ort</span>

              <select
                name="location"
                value={selectedLocation}
                disabled={isLoadingLocations || locations.length === 0}
                onChange={(event) => onLocationChange(event.target.value)}
              >
                {locations.length === 0 && (
                  <option value="">Inga orter tillgängliga</option>
                )}

                {locations.map((location) => (
                  <option key={location.name} value={location.name}>
                    {location.name}
                  </option>
                ))}
              </select>
            </label>

          </div>

          {lastObservationDate && (
            <p className="overview-header__updated">
              Senast utvärderade väderdag:{" "}
              <time dateTime={lastObservationDate}>
                {formatDate(lastObservationDate)}
              </time>
            </p>
          )}
        </div>
      </div>
    </header>
  );
}
