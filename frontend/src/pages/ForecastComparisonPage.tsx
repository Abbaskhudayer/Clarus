import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";

import { ForecastComparisonTable } from "../features/forecast-comparison/ForecastComparisonTable";
import { weatherQueries } from "../shared/api/weatherQueries";

import type {
  ForecastHorizonDays,
  WeatherLocationResponse,
} from "../shared/types/weatherApi";

import "../shared/styles/forecastComparison.css";

type LocationsResult = {
  data: WeatherLocationResponse[];
  error: string | null;
};

const horizonOptions: readonly ForecastHorizonDays[] = [1, 2, 3, 4, 5, 6, 7];

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Ett oväntat fel inträffade.";
}

export function ForecastComparisonPage() {
  const queryClient = useQueryClient();
  const [locationChoice, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);
  const [comparisonDate, setComparisonDate] = useState("");

  const locationsQuery = useQuery(weatherQueries.locations());
  const locations = locationsQuery.data ?? [];
  const selectedLocation = locations.some(
    (item) => item.name === locationChoice,
  )
    ? locationChoice
    : (locations[0]?.name ?? "");
  const locationsResult: LocationsResult | null = locationsQuery.data
    ? { data: locationsQuery.data, error: null }
    : locationsQuery.isError && !locationsQuery.isFetching
      ? { data: [], error: getErrorMessage(locationsQuery.error) }
      : null;

  const latestComparisonQuery = useQuery({
    ...weatherQueries.comparisons(selectedLocation, horizonDays),
    enabled: Boolean(selectedLocation),
  });

  const latestAvailableDate = latestComparisonQuery.data?.date ?? "";

  const selectedComparisonDate =
    comparisonDate && comparisonDate !== latestAvailableDate
      ? comparisonDate
      : "";

  const selectedComparisonQuery = useQuery({
    ...weatherQueries.comparisons(
      selectedLocation,
      horizonDays,
      selectedComparisonDate || undefined,
    ),
    enabled: Boolean(selectedLocation && selectedComparisonDate),
  });

  const comparison = selectedComparisonDate
    ? (selectedComparisonQuery.data ?? null)
    : (latestComparisonQuery.data ?? null);

  const isComparisonLoading = selectedComparisonDate
    ? selectedComparisonQuery.isFetching && !selectedComparisonQuery.data
    : latestComparisonQuery.isFetching && !latestComparisonQuery.data;

  const comparisonError = selectedComparisonDate
    ? selectedComparisonQuery.isError &&
      !selectedComparisonQuery.data &&
      !selectedComparisonQuery.isFetching
      ? getErrorMessage(selectedComparisonQuery.error)
      : null
    : latestComparisonQuery.isError &&
        !latestComparisonQuery.data &&
        !latestComparisonQuery.isFetching
      ? getErrorMessage(latestComparisonQuery.error)
      : null;

  const displayedDate = comparisonDate || latestAvailableDate;
  const formattedDate = displayedDate
    ? new Intl.DateTimeFormat("sv-SE", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" }).format(new Date(`${displayedDate}T12:00:00Z`))
    : "Välj datum";

  const retry = () => {
    void queryClient.invalidateQueries({ queryKey: ["weather"] });
  };

  return (
    <div className="forecast-comparison-page">
      <header className="forecast-comparison-header">
        <div className="forecast-comparison-header__heading">
          <h1>Jämförelser</h1>
          <p>Se vad varje källa förutsade och vad som faktiskt uppmättes.</p>
        </div>

        <div className="forecast-comparison-header__controls">
          <label className="forecast-comparison-control forecast-comparison-control--location">
            <span className="forecast-comparison-sr-only">Välj ort</span>
            <svg
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.7"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="M20 10c0 5-8 11-8 11S4 15 4 10a8 8 0 1 1 16 0Z" />
              <circle cx="12" cy="10" r="2.5" />
            </svg>
            <select
              name="comparisonLocation"
              value={selectedLocation}
              disabled={!locationsResult?.data.length}
              onChange={(event) => {
                setSelectedLocation(event.target.value);
                setComparisonDate("");
              }}
            >
              {locationsResult?.data.length ? (
                locationsResult.data.map((location) => (
                  <option key={location.name} value={location.name}>
                    {location.name}
                  </option>
                ))
              ) : (
                <option value="">
                  {locationsResult === null ? "Hämtar orter..." : "Inga orter"}
                </option>
              )}
            </select>
            <svg
              className="forecast-comparison-control__chevron"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="m7 10 5 5 5-5" />
            </svg>
          </label>

          <label className="forecast-comparison-control forecast-comparison-control--horizon">
            <span className="forecast-comparison-sr-only">
              Välj prognoshorisont
            </span>
            <svg
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.7"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <rect x="3" y="5" width="18" height="16" rx="2" />
              <path d="M7 3v4M17 3v4M3 10h18" />
            </svg>
            <select
              name="comparisonHorizon"
              value={horizonDays}
              onChange={(event) => {
                setHorizonDays(
                  Number(event.target.value) as ForecastHorizonDays,
                );
                setComparisonDate("");
              }}
            >
              {horizonOptions.map((days) => (
                <option key={days} value={days}>
                  {days} {days === 1 ? "dag" : "dagar"} framåt
                </option>
              ))}
            </select>
            <svg
              className="forecast-comparison-control__chevron"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="m7 10 5 5 5-5" />
            </svg>
          </label>

          <div className="forecast-comparison-date-field">
            <label className="forecast-comparison-control forecast-comparison-control--date">
              <span className="forecast-comparison-sr-only">Välj väderdag</span>
              <svg
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="1.7"
                strokeLinecap="round"
                strokeLinejoin="round"
                aria-hidden="true"
              >
                <rect x="3" y="5" width="18" height="16" rx="2" />
                <path d="M7 3v4M17 3v4M3 10h18" />
              </svg>
              <span className="forecast-comparison-control__date-value" aria-hidden="true">{formattedDate}</span>
              <input
                type="date"
                name="comparisonDate"
                aria-label="Välj väderdag"
                value={displayedDate}
                max={latestAvailableDate || undefined}
                disabled={!latestAvailableDate}
                onClick={(event) => event.currentTarget.showPicker?.()}
                onChange={(event) => {
                  const selectedDate = event.target.value;

                  if (
                    latestAvailableDate &&
                    selectedDate > latestAvailableDate
                  ) {
                    return;
                  }

                  setComparisonDate(selectedDate);
                }}
              />
              <svg className="forecast-comparison-control__chevron" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                <path d="m7 10 5 5 5-5" />
              </svg>
            </label>
          </div>
        </div>
      </header>

      {locationsResult?.error && (
        <div className="forecast-comparison-message" role="alert">
          <span>{locationsResult.error}</span>
          <button type="button" onClick={retry}>
            Försök igen
          </button>
        </div>
      )}

      {locationsResult &&
        !locationsResult.error &&
        locationsResult.data.length === 0 && (
          <p className="forecast-comparison-message" role="status">
            Inga orter finns tillgängliga.
          </p>
        )}

      <ForecastComparisonTable
        comparison={comparison}
        isLoading={isComparisonLoading}
        error={comparisonError}
        onRetry={retry}
      />

      <footer className="forecast-comparison-footer">
        Datakällor: SMHI, MET Norway och DWD ICON via Open-Meteo. Observationer:
        SMHI.
      </footer>
    </div>
  );
}
