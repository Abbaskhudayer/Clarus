import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";

import { AccuracyHistoryChart } from "../features/accuracy-history/AccuracyHistoryChart";
import { AccuracyHistorySummary } from "../features/accuracy-history/AccuracyHistorySummary";
import { weatherQueries } from "../shared/api/weatherQueries";

import type {
  ForecastHorizonDays,
  HistoryPeriodDays,
  WeatherLocationResponse,
} from "../shared/types/weatherApi";

import "../shared/styles/overview.css";
import "../shared/styles/accuracyHistory.css";

type LocationsResult = {
  data: WeatherLocationResponse[];
  error: string | null;
};

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Ett oväntat fel inträffade.";
}

export function AccuracyHistoryPage() {
  const queryClient = useQueryClient();
  const [locationChoice, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);
  const [historyDays, setHistoryDays] = useState<HistoryPeriodDays>(7);

  const locationsQuery = useQuery(weatherQueries.locations());
  const locations = locationsQuery.data ?? [];
  const selectedLocation = locations.some((item) => item.name === locationChoice)
    ? locationChoice
    : (locations[0]?.name ?? "");
  const locationsResult: LocationsResult | null = locationsQuery.data
    ? { data: locationsQuery.data, error: null }
    : locationsQuery.isError && !locationsQuery.isFetching
      ? { data: [], error: getErrorMessage(locationsQuery.error) }
      : null;

  const historyQuery = useQuery({
    ...weatherQueries.history(selectedLocation, horizonDays, historyDays),
    enabled: Boolean(selectedLocation),
  });

  const rankingQuery = useQuery({
    ...weatherQueries.rankings(selectedLocation, horizonDays),
    enabled: Boolean(selectedLocation),
  });

  const history = historyQuery.data ?? null;
  const rankings = rankingQuery.data ?? null;
  const isHistoryLoading = Boolean(selectedLocation) && historyQuery.isFetching && !history;
  const historyError = historyQuery.isError && !history && !historyQuery.isFetching
    ? getErrorMessage(historyQuery.error)
    : null;
  const rankingError = rankingQuery.isError && !rankings && !rankingQuery.isFetching
    ? getErrorMessage(rankingQuery.error)
    : null;

  const retry = () => {
    void queryClient.invalidateQueries({ queryKey: ["weather"] });
  };

  return (
    <div className="history-page">
      <header className="history-page__header">
        <div className="history-page__heading">
          <h1>Historik</h1>
          <p>Se hur väderkällornas träffsäkerhet har förändrats över tid.</p>
        </div>

        <label className="history-page__location" htmlFor="history-location">
          <span className="history-page__visually-hidden">Välj ort</span>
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
            id="history-location"
            name="location"
            value={selectedLocation}
            disabled={!locationsResult?.data.length}
            onChange={(event) => setSelectedLocation(event.target.value)}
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
            className="history-page__chevron"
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
      </header>

      {locationsResult?.error && (
        <div className="history-page__message" role="alert">
          <span>{locationsResult.error}</span>
          <button type="button" onClick={retry}>
            Försök igen
          </button>
        </div>
      )}

      {locationsResult &&
        !locationsResult.error &&
        locationsResult.data.length === 0 && (
          <p className="history-page__message" role="status">
            Inga orter finns tillgängliga.
          </p>
        )}

      <AccuracyHistoryChart
        variant="history"
        history={history}
        rankings={rankings}
        horizonDays={horizonDays}
        onHorizonChange={setHorizonDays}
        days={historyDays}
        onDaysChange={setHistoryDays}
        isLoading={isHistoryLoading}
        error={historyError}
        onRetry={retry}
      />

      <AccuracyHistorySummary history={history} rankings={rankings} />

      {rankingError && (
        <p className="history-page__message" role="alert">
          Placeringarnas färger kan inte visas just nu. {rankingError}
        </p>
      )}
    </div>
  );
}
