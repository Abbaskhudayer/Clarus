import type {
  ForecastHorizonDays,
  WeatherLocationResponse,
} from "../../shared/types/weatherApi";

type OverviewHeaderProps = {
  locations: readonly WeatherLocationResponse[];
  selectedLocation: string;
  horizonDays: ForecastHorizonDays;
  lastObservationDate: string | null;
  isLoadingLocations: boolean;
  onLocationChange: (location: string) => void;
  onHorizonChange: (days: ForecastHorizonDays) => void;
};

const horizonOptions: readonly ForecastHorizonDays[] = [1, 2, 3, 4, 5, 6, 7];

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
  horizonDays,
  lastObservationDate,
  isLoadingLocations,
  onLocationChange,
  onHorizonChange,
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
            <label className="overview-header__control">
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

            <label className="overview-header__control">
              <span className="visually-hidden">Välj prognoshorisont</span>

              <select
                name="horizonDays"
                value={horizonDays}
                onChange={(event) =>
                  onHorizonChange(
                    Number(event.target.value) as ForecastHorizonDays,
                  )
                }
              >
                {horizonOptions.map((days) => (
                  <option key={days} value={days}>
                    {days} {days === 1 ? "dag" : "dagar"} framåt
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
