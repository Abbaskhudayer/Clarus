import { useEffect, useState } from "react";

import { AccuracyHistoryChart } from "../features/accuracy-history/AccuracyHistoryChart";
import { AccuracyHistorySummary } from "../features/accuracy-history/AccuracyHistorySummary";
import {
  getAccuracyHistory,
  getSourceRankings,
  getWeatherLocations,
} from "../shared/api/weatherApi";

import type {
  AccuracyHistoryResponse,
  ForecastHorizonDays,
  HistoryPeriodDays,
  SourceRankingsResponse,
  WeatherLocationResponse,
} from "../shared/types/weatherApi";

import "../shared/styles/overview.css";
import "../shared/styles/accuracyHistory.css";

type ApiResult<T> =
  | { key: string; data: T; error?: never }
  | { key: string; data?: never; error: string };

type LocationsResult = {
  data: WeatherLocationResponse[];
  error: string | null;
};

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Ett oväntat fel inträffade.";
}

export function AccuracyHistoryPage() {
  const [locationsResult, setLocationsResult] =
    useState<LocationsResult | null>(null);
  const [selectedLocation, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);
  const [historyDays, setHistoryDays] = useState<HistoryPeriodDays>(7);
  const [refreshVersion, setRefreshVersion] = useState(0);

  const [historyResult, setHistoryResult] =
    useState<ApiResult<AccuracyHistoryResponse> | null>(null);
  const [rankingResult, setRankingResult] =
    useState<ApiResult<SourceRankingsResponse> | null>(null);

  const historyKey = `${selectedLocation}|${horizonDays}|${historyDays}|${refreshVersion}`;
  const rankingKey = `${selectedLocation}|${horizonDays}|${refreshVersion}`;

  // Hämtar tillgängliga orter från backend.
  useEffect(() => {
    const controller = new AbortController();

    getWeatherLocations(controller.signal)
      .then((locations) => {
        if (controller.signal.aborted) return;

        setLocationsResult({ data: locations, error: null });
        setSelectedLocation((previous) =>
          locations.some((location) => location.name === previous)
            ? previous
            : (locations[0]?.name ?? ""),
        );
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;

        setLocationsResult({ data: [], error: getErrorMessage(error) });
        setSelectedLocation("");
      });

    return () => controller.abort();
  }, [refreshVersion]);

  // Hämtar de historiska betygen för vald ort, framförhållning och period.
  useEffect(() => {
    if (!selectedLocation) return;

    const controller = new AbortController();

    getAccuracyHistory({
      location: selectedLocation,
      horizonDays,
      days: historyDays,
      signal: controller.signal,
    })
      .then((data) => {
        if (!controller.signal.aborted) {
          setHistoryResult({ key: historyKey, data });
        }
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) {
          setHistoryResult({ key: historyKey, error: getErrorMessage(error) });
        }
      });

    return () => controller.abort();
  }, [selectedLocation, horizonDays, historyDays, historyKey]);

  // Hämtar aktuell ranking för att färgsätta diagrammets källor.
  useEffect(() => {
    if (!selectedLocation) return;

    const controller = new AbortController();

    getSourceRankings({
      location: selectedLocation,
      horizonDays,
      signal: controller.signal,
    })
      .then((data) => {
        if (!controller.signal.aborted) {
          setRankingResult({ key: rankingKey, data });
        }
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) {
          setRankingResult({ key: rankingKey, error: getErrorMessage(error) });
        }
      });

    return () => controller.abort();
  }, [selectedLocation, horizonDays, rankingKey]);

  const currentHistory =
    historyResult?.key === historyKey ? historyResult : null;
  const currentRanking =
    rankingResult?.key === rankingKey ? rankingResult : null;

  const history = currentHistory?.data ?? null;
  const rankings = currentRanking?.data ?? null;
  const isHistoryLoading = Boolean(selectedLocation) && currentHistory === null;

  const retry = () => setRefreshVersion((previous) => previous + 1);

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
        error={currentHistory?.error ?? null}
        onRetry={retry}
      />

      <AccuracyHistorySummary history={history} rankings={rankings} />

      {currentRanking?.error && (
        <p className="history-page__message" role="alert">
          Placeringarnas färger kan inte visas just nu. {currentRanking.error}
        </p>
      )}
    </div>
  );
}
