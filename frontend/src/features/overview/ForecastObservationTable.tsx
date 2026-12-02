import { useState } from "react";
import { Link } from "react-router";
import { HorizontalScrollArea } from "../../shared/components/HorizontalScrollArea";

import type {
  ForecastComparisonEntryResponse,
  ForecastComparisonsResponse,
  WeatherSourceKey,
} from "../../shared/types/weatherApi";

type ForecastObservationTableProps = {
  comparison: ForecastComparisonsResponse | null;
  isLoading: boolean;
  error: string | null;
  onRetry: () => void;
};

type WeatherParameterId = 1 | 4 | 7;

const sourceColumns: {
  key: WeatherSourceKey;
  name: string;
}[] = [
  { key: "dwd-icon", name: "DWD ICON" },
  { key: "smhi-snow", name: "SMHI SNOW" },
  { key: "met-norway", name: "MET Norway" },
];

const parameters: {
  id: WeatherParameterId;
  name: string;
}[] = [
  { id: 1, name: "Temperatur" },
  { id: 4, name: "Vind" },
  { id: 7, name: "Nederbörd" },
];

const dateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  year: "numeric",
  timeZone: "UTC",
});

const localDateFormatter = new Intl.DateTimeFormat("sv-SE", {
  year: "numeric",
  month: "2-digit",
  day: "2-digit",
  timeZone: "Europe/Stockholm",
});

const timeFormatter = new Intl.DateTimeFormat("sv-SE", {
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "Europe/Stockholm",
});

const shortDateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  timeZone: "Europe/Stockholm",
});

const retrievedFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "Europe/Stockholm",
});

const numberFormatter = new Intl.NumberFormat("sv-SE", {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});

function formatDate(date: string): string {
  return dateFormatter.format(new Date(`${date}T12:00:00Z`));
}

function formatTime(dateTime: string): string {
  return timeFormatter.format(new Date(dateTime));
}

function formatTimeOption(dateTime: string, comparisonDate: string): string {
  const date = new Date(dateTime);
  const time = formatTime(dateTime);

  return localDateFormatter.format(date) === comparisonDate
    ? `kl. ${time}`
    : `kl. ${time} (${shortDateFormatter.format(date)})`;
}

function formatMeasurement(
  entry: ForecastComparisonEntryResponse | undefined,
  observed: boolean,
): string {
  if (!entry) return "—";

  const value = observed
    ? entry.observedValue
    : entry.forecastValue;

  return `${numberFormatter.format(value)} ${entry.unit}`;
}

function getEntry(
  entries: readonly ForecastComparisonEntryResponse[],
  parameterId: WeatherParameterId,
  sourceKey: WeatherSourceKey,
): ForecastComparisonEntryResponse | undefined {
  return entries.find(
    (entry) =>
      entry.parameterId === parameterId &&
      entry.sourceKey === sourceKey,
  );
}

function getPrecipitationPeriod(
  entries: readonly ForecastComparisonEntryResponse[],
): string | null {
  const precipitation = entries.find(
    (entry) =>
      entry.parameterId === 7 &&
      entry.intervalStartUtc !== null,
  );

  if (!precipitation?.intervalStartUtc) {
    return null;
  }

  return (
    `${formatTime(precipitation.intervalStartUtc)}` +
    `–${formatTime(precipitation.observedAtUtc)}`
  );
}

// Använder faktiska observationstider, inte fördefinierade klockslag.
// Inkluderar även tider med bara nederbörd.
function getAvailableTimes(
  comparison: ForecastComparisonsResponse,
): string[] {
  return Array.from(
    new Set(comparison.comparisons.map((entry) => entry.observedAtUtc)),
  ).sort(
    (first, second) =>
      new Date(first).getTime() - new Date(second).getTime(),
  );
}

function getPreferredTime(
  comparison: ForecastComparisonsResponse,
  availableTimes: readonly string[],
): string | null {
  const hourlyTimes = availableTimes.filter((time) =>
    comparison.comparisons.some(
      (entry) =>
        entry.observedAtUtc === time &&
        (entry.parameterId === 1 || entry.parameterId === 4) &&
        localDateFormatter.format(new Date(time)) === comparison.date,
    ),
  );

  if (hourlyTimes.length === 0) return availableTimes[availableTimes.length - 1] ?? null;
  const candidates = hourlyTimes;

  const currentTime = timeFormatter.format(new Date());
  const [currentHour, currentMinute] = currentTime.split(":").map(Number);
  const currentMinutes = currentHour * 60 + currentMinute;

  return candidates.reduce((closest, time) => {
    const [hour, minute] = formatTime(time).split(":").map(Number);
    const [closestHour, closestMinute] = formatTime(closest).split(":").map(Number);
    const distance = Math.abs(hour * 60 + minute - currentMinutes);
    const closestDistance = Math.abs(closestHour * 60 + closestMinute - currentMinutes);
    return distance < closestDistance || (distance === closestDistance && time > closest)
      ? time
      : closest;
  });
}

export function ForecastObservationTable({
  comparison,
  isLoading,
  error,
  onRetry,
}: ForecastObservationTableProps) {
  const [requestedTime, setRequestedTime] =
    useState<string | null>(null);

  const availableTimes = comparison
    ? getAvailableTimes(comparison)
    : [];

  const selectedTime =
    requestedTime && availableTimes.includes(requestedTime)
      ? requestedTime
      : comparison
        ? getPreferredTime(comparison, availableTimes)
        : null;

  const selectedTimeHasDifferentDate =
    comparison !== null &&
    selectedTime !== null &&
    localDateFormatter.format(new Date(selectedTime)) !== comparison.date;

  const selectedEntries =
    comparison && selectedTime
      ? comparison.comparisons.filter(
          (entry) => entry.observedAtUtc === selectedTime,
        )
      : [];

  const precipitationPeriod =
    getPrecipitationPeriod(selectedEntries);

  const retrievalInformation = sourceColumns
    .map((source) => {
      const entry = selectedEntries.find(
        (item) => item.sourceKey === source.key,
      );

      if (!entry) return null;

      return `${source.name}: ${retrievedFormatter.format(
        new Date(entry.forecastRetrievedAtUtc),
      )}`;
    })
    .filter((value): value is string => value !== null)
    .join(" · ");

  return (
    <section
      className="overview-panel overview-comparison"
      aria-labelledby="overview-comparison-title"
    >
      <div className="overview-comparison__top">
        <h2 id="overview-comparison-title">
          Prognos mot observation
        </h2>

        <div className="overview-comparison__controls">
          {comparison && (
            <span className="overview-comparison__date">
              {comparison.location} · {formatDate(comparison.date)}
            </span>
          )}

          <label
            className={
              selectedTimeHasDifferentDate
                ? "overview-comparison__time overview-comparison__time--dated"
                : "overview-comparison__time"
            }
          >
            <span className="visually-hidden">
              Välj observationstid
            </span>

            <select
              name="observationTime"
              value={selectedTime ?? ""}
              disabled={availableTimes.length === 0}
              onChange={(event) =>
                setRequestedTime(event.target.value)
              }
            >
              {availableTimes.length === 0 ? (
                <option value="">Inga tider</option>
              ) : (
                availableTimes.map((time) => (
                  <option key={time} value={time}>
                    {formatTimeOption(time, comparison?.date ?? "")}
                  </option>
                ))
              )}
            </select>
          </label>
        </div>
      </div>

      {isLoading && (
        <p className="overview-message" role="status">
          Hämtar prognoser och observationer...
        </p>
      )}

      {error && (
        <div className="overview-message" role="alert">
          <span>{error}</span>
          <button type="button" onClick={onRetry}>
            Försök igen
          </button>
        </div>
      )}

      {comparison && availableTimes.length === 0 && (
        <p className="overview-message" role="status">
          Det finns inga fullständiga prognosjämförelser
          för den valda väderdagen och prognoshorisonten.
        </p>
      )}

      {comparison && selectedTime && (
        <>
          <HorizontalScrollArea
            className="overview-comparison__table-wrapper"
            label="Prognos mot observation, rulla horisontellt vid behov"
          >
            <table className="overview-comparison__table">
              <thead>
                <tr>
                  <th scope="col">Parameter</th>

                  {sourceColumns.map((source) => (
                    <th scope="col" key={source.key} data-source={source.key}>
                      {source.name}
                    </th>
                  ))}

                  <th
                    scope="col"
                    className="overview-comparison__observation"
                  >
                    Observation
                  </th>
                </tr>
              </thead>

              <tbody>
                {parameters.map((parameter) => {
                  const observedEntry = selectedEntries.find(
                    (entry) =>
                      entry.parameterId === parameter.id,
                  );

                  return (
                    <tr key={parameter.id}>
                      <th scope="row">
                        <span>{parameter.name}</span>

                        {parameter.id === 7 &&
                          precipitationPeriod && (
                            <small>
                              {precipitationPeriod}
                            </small>
                          )}
                      </th>

                      {sourceColumns.map((source) => (
                        <td key={source.key}>
                          {formatMeasurement(
                            getEntry(
                              selectedEntries,
                              parameter.id,
                              source.key,
                            ),
                            false,
                          )}
                        </td>
                      ))}

                      <td className="overview-comparison__observation">
                        {formatMeasurement(
                          observedEntry,
                          true,
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </HorizontalScrollArea>

          <div className="overview-comparison__bottom">
            <p className="overview-comparison__note">
              {retrievalInformation &&
                `Prognoserna hämtades: ${retrievalInformation}. `}
              Tider i svensk tid.
            </p>

            <Link
              to="/jamforelser"
              className="overview-comparison__link"
            >
              Se alla jämförelser
              <span aria-hidden="true"> →</span>
            </Link>
          </div>
        </>
      )}
    </section>
  );
}
