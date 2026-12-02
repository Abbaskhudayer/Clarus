import { useMemo, useState } from "react";
import { HorizontalScrollArea } from "../../shared/components/HorizontalScrollArea";

import type {
  ForecastComparisonEntryResponse,
  ForecastComparisonsResponse,
  WeatherSourceKey,
} from "../../shared/types/weatherApi";

type ForecastComparisonTableProps = {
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

const numberFormatter = new Intl.NumberFormat("sv-SE", {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});

const dateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  year: "numeric",
  timeZone: "UTC",
});

const timeFormatter = new Intl.DateTimeFormat("sv-SE", {
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "Europe/Stockholm",
});

const retrievedFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "Europe/Stockholm",
});

function formatDate(date: string): string {
  return dateFormatter.format(new Date(`${date}T12:00:00Z`));
}

function formatTime(dateTime: string): string {
  return timeFormatter.format(new Date(dateTime));
}

function formatMeasurement(value: number, unit: string): string {
  return `${numberFormatter.format(value)} ${unit}`;
}

function formatDeviation(deviation: number): string {
  if (deviation > 0) {
    return `(+${numberFormatter.format(deviation)})`;
  }

  if (deviation < 0) {
    return `(−${numberFormatter.format(Math.abs(deviation))})`;
  }

  return `(${numberFormatter.format(0)})`;
}

function getTimeLabel(
  entry: ForecastComparisonEntryResponse,
  parameterId: WeatherParameterId,
): string {
  if (parameterId === 7 && entry.intervalStartUtc) {
    return `${formatTime(entry.intervalStartUtc)}–${formatTime(entry.observedAtUtc)}`;
  }

  return formatTime(entry.observedAtUtc);
}

export function ForecastComparisonTable({
  comparison,
  isLoading,
  error,
  onRetry,
}: ForecastComparisonTableProps) {
  const [parameterId, setParameterId] = useState<WeatherParameterId>(1);

  const entries = useMemo(
    () =>
      comparison?.comparisons.filter(
        (entry) => entry.parameterId === parameterId,
      ) ?? [],
    [comparison, parameterId],
  );

  const times = useMemo(
    () =>
      Array.from(new Set(entries.map((entry) => entry.observedAtUtc))).sort(
        (first, second) =>
          new Date(first).getTime() - new Date(second).getTime(),
      ),
    [entries],
  );

  const retrievedBySource = useMemo(() => {
    const retrieved = new Map<WeatherSourceKey, string>();

    for (const entry of comparison?.comparisons ?? []) {
      if (!retrieved.has(entry.sourceKey)) {
        retrieved.set(entry.sourceKey, entry.forecastRetrievedAtUtc);
      }
    }

    return retrieved;
  }, [comparison]);

  const retrievalInformation = sourceColumns
    .map((source) => {
      const retrievedAt = retrievedBySource.get(source.key);

      return retrievedAt
        ? `${source.name} ${retrievedFormatter.format(new Date(retrievedAt))}`
        : null;
    })
    .filter((value): value is string => value !== null)
    .join(" · ");

  return (
    <section
      className="forecast-comparison-panel"
      aria-labelledby="forecast-comparison-title"
    >
      <h2
        id="forecast-comparison-title"
        className="forecast-comparison-sr-only"
      >
        Prognoser jämfört med observation
      </h2>

      <div className="forecast-comparison-panel__top">
        <div
          className="forecast-comparison-parameters"
          role="group"
          aria-label="Välj väderparameter"
        >
          {parameters.map((parameter) => (
            <button
              key={parameter.id}
              type="button"
              className={`forecast-comparison-parameters__button${
                parameterId === parameter.id
                  ? " forecast-comparison-parameters__button--active"
                  : ""
              }`}
              aria-pressed={parameterId === parameter.id}
              onClick={() => setParameterId(parameter.id)}
            >
              {parameter.name}
            </button>
          ))}
        </div>

        {comparison && (
          <p className="forecast-comparison-panel__context">
            {comparison.location} · {formatDate(comparison.date)}
          </p>
        )}
      </div>

      {isLoading && (
        <p className="forecast-comparison-message" role="status">
          Hämtar prognoser och observationer...
        </p>
      )}

      {error && (
        <div className="forecast-comparison-message" role="alert">
          <span>{error}</span>
          <button type="button" onClick={onRetry}>
            Försök igen
          </button>
        </div>
      )}

      {comparison && entries.length === 0 && (
        <p className="forecast-comparison-message" role="status">
          Det finns inga jämförelser för vald väderdag, prognoshorisont och
          parameter.
        </p>
      )}

      {comparison && entries.length > 0 && (
        <>
          <HorizontalScrollArea
            className="forecast-comparison-table-wrapper"
            label="Prognoser jämfört med observation, rulla horisontellt vid behov"
          >
            <table className="forecast-comparison-table">
              <thead>
                <tr>
                  <th scope="col">{parameterId === 7 ? "Intervall" : "Tid"}</th>

                  {sourceColumns.map((source) => (
                    <th scope="col" key={source.key} data-source={source.key}>
                      {source.name}
                    </th>
                  ))}

                  <th
                    scope="col"
                    className="forecast-comparison-table__observation"
                  >
                    Observation
                  </th>
                </tr>
              </thead>

              <tbody>
                {times.map((time, index) => {
                  const rowEntries = entries.filter(
                    (entry) => entry.observedAtUtc === time,
                  );
                  const observation = rowEntries[0];

                  if (!observation) return null;

                  return (
                    <tr key={time}>
                      <th scope="row">
                        {getTimeLabel(observation, parameterId)}
                      </th>

                      {sourceColumns.map((source) => {
                        const entry = rowEntries.find(
                          (item) => item.sourceKey === source.key,
                        );

                        return (
                          <td key={source.key}>
                            {entry ? (
                              <>
                                {formatMeasurement(
                                  entry.forecastValue,
                                  entry.unit,
                                )}
                                <span className="forecast-comparison-table__deviation">
                                  {formatDeviation(entry.deviation)}
                                </span>
                              </>
                            ) : (
                              <span className="forecast-comparison-table__missing">
                                —
                              </span>
                            )}
                          </td>
                        );
                      })}

                      <td
                        className={`forecast-comparison-table__observation${
                          index === times.length - 1
                            ? " forecast-comparison-table__observation--last"
                            : ""
                        }`}
                      >
                        {formatMeasurement(
                          observation.observedValue,
                          observation.unit,
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </HorizontalScrollArea>

          <p className="forecast-comparison-panel__note">
            Värdet inom parentes visar avvikelsen (prognos minus observation).
            Tider visas i svensk tid.
          </p>

          {retrievalInformation && (
            <p className="forecast-comparison-panel__retrieved">
              Prognoser hämtade: {retrievalInformation}
            </p>
          )}
        </>
      )}
    </section>
  );
}
