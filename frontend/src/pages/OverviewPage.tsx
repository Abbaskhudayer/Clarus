import { useEffect, useState } from "react";
import { Link } from "react-router";

import { OverviewHeader } from "../features/overview/OverviewHeader";
import { ForecastScoreCard } from "../features/overview/ForecastScoreCard";
import { AccuracyHistoryChart } from "../features/accuracy-history/AccuracyHistoryChart";
import { ForecastObservationTable } from "../features/overview/ForecastObservationTable";

import {
  getAccuracyHistory,
  getForecastComparisons,
  getSourceRankings,
  getWeatherLocations,
} from "../shared/api/weatherApi";

import type {
  AccuracyHistoryResponse,
  ForecastComparisonsResponse,
  ForecastHorizonDays,
  HistoryPeriodDays,
  SourceRankingsResponse,
  WeatherLocationResponse,
} from "../shared/types/weatherApi";

import "../shared/styles/overview.css";

type ApiResult<T> =
  | { key: string; data: T; error?: never }
  | { key: string; data?: never; error: string };

type LocationsResult = {
  data: WeatherLocationResponse[];
  error: string | null;
};

const dateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  timeZone: "UTC",
});

function formatDate(date: string): string {
  return dateFormatter.format(new Date(`${date}T12:00:00Z`));
}

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Ett oväntat fel inträffade.";
}

export function OverviewPage() {
  const [locationsResult, setLocationsResult] =
    useState<LocationsResult | null>(null);

  const [selectedLocation, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);

  const [historyDays, setHistoryDays] = useState<HistoryPeriodDays>(7);
  const [showDataSources, setShowDataSources] = useState(false);

  const [refreshVersion, setRefreshVersion] = useState(0);

  const [rankingResult, setRankingResult] =
    useState<ApiResult<SourceRankingsResponse> | null>(null);

  const [historyResult, setHistoryResult] =
    useState<ApiResult<AccuracyHistoryResponse> | null>(null);

  const [comparisonResult, setComparisonResult] =
    useState<ApiResult<ForecastComparisonsResponse> | null>(null);

  const rankingKey = `${selectedLocation}|${horizonDays}|${refreshVersion}`;

  const historyKey = `${selectedLocation}|${horizonDays}|${historyDays}|${refreshVersion}`;

  const comparisonKey = `${selectedLocation}|${horizonDays}|${refreshVersion}`;

  // Hämtar orter från backend och väljer en tillgänglig ort.
  useEffect(() => {
    const controller = new AbortController();

    getWeatherLocations(controller.signal)
      .then((locations) => {
        if (controller.signal.aborted) return;

        setLocationsResult({
          data: locations,
          error: null,
        });

        setSelectedLocation((previous) => {
          if (locations.some((item) => item.name === previous)) {
            return previous;
          }

          return locations[0]?.name ?? "";
        });
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;

        setLocationsResult({
          data: [],
          error: getErrorMessage(error),
        });
      });

    return () => controller.abort();
  }, [refreshVersion]);

  // Hämtar källornas totalbetyg för vald ort och prognoshorisont.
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
          setRankingResult({
            key: rankingKey,
            error: getErrorMessage(error),
          });
        }
      });

    return () => controller.abort();
  }, [selectedLocation, horizonDays, rankingKey]);

  // Hämtar rullande historiska betyg för den valda perioden.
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
          setHistoryResult({
            key: historyKey,
            error: getErrorMessage(error),
          });
        }
      });

    return () => controller.abort();
  }, [selectedLocation, horizonDays, historyDays, historyKey]);

  // Hämtar prognoser och observationer för senaste avslutade väderdag.
  useEffect(() => {
    if (!selectedLocation) return;

    const controller = new AbortController();

    getForecastComparisons({
      location: selectedLocation,
      horizonDays,
      signal: controller.signal,
    })
      .then((data) => {
        if (!controller.signal.aborted) {
          setComparisonResult({ key: comparisonKey, data });
        }
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) {
          setComparisonResult({
            key: comparisonKey,
            error: getErrorMessage(error),
          });
        }
      });

    return () => controller.abort();
  }, [selectedLocation, horizonDays, comparisonKey]);

  const currentRanking =
    rankingResult?.key === rankingKey ? rankingResult : null;

  const currentHistory =
    historyResult?.key === historyKey ? historyResult : null;

  const currentComparison =
    comparisonResult?.key === comparisonKey ? comparisonResult : null;

  const rankings = currentRanking?.data ?? null;
  const history = currentHistory?.data ?? null;
  const comparison = currentComparison?.data ?? null;

  const isRankingLoading = Boolean(selectedLocation) && currentRanking === null;

  const isHistoryLoading = Boolean(selectedLocation) && currentHistory === null;

  const isComparisonLoading =
    Boolean(selectedLocation) && currentComparison === null;

  const retry = () => {
    setRefreshVersion((previous) => previous + 1);
  };

  return (
    <div className="overview-page">
      <OverviewHeader
        locations={locationsResult?.data ?? []}
        selectedLocation={selectedLocation}
        horizonDays={horizonDays}
        lastObservationDate={rankings?.lastObservationDate ?? null}
        isLoadingLocations={locationsResult === null}
        onLocationChange={setSelectedLocation}
        onHorizonChange={setHorizonDays}
      />

      {locationsResult?.error && (
        <div className="overview-message" role="alert">
          <span>{locationsResult.error}</span>
          <button type="button" onClick={retry}>
            Försök igen
          </button>
        </div>
      )}

      {locationsResult &&
        !locationsResult.error &&
        locationsResult.data.length === 0 && (
          <div className="overview-message" role="status">
            Inga orter finns tillgängliga.
          </div>
        )}

      <section
        className="overview-results"
        aria-labelledby="overview-results-title"
      >
        <h2 id="overview-results-title" className="overview-results__heading">
          Rankning av prognoskällor
        </h2>
        <p className="overview-results__subheading">
          Prognoser {horizonDays} {horizonDays === 1 ? "dag" : "dagar"} framåt
          {rankings &&
            ` · Totalbetyg baserat på de senaste ${history?.rollingWindowDays ?? 30} dagarna (${formatDate(rankings.firstObservationDate)}–${formatDate(rankings.lastObservationDate)})`}
        </p>

        {isRankingLoading && (
          <p className="overview-message" role="status">
            Hämtar rankingresultat...
          </p>
        )}

        {currentRanking?.error && (
          <div className="overview-message" role="alert">
            <span>{currentRanking.error}</span>
            <button type="button" onClick={retry}>
              Försök igen
            </button>
          </div>
        )}

        {rankings && (
          <div className="overview-score-grid">
            {rankings.rankings.map((ranking) => (
              <ForecastScoreCard key={ranking.sourceKey} ranking={ranking} />
            ))}
          </div>
        )}
      </section>

      <AccuracyHistoryChart
        history={history}
        rankings={rankings}
        days={historyDays}
        isLoading={isHistoryLoading}
        error={currentHistory?.error ?? null}
        onDaysChange={setHistoryDays}
        onRetry={retry}
      />

      <ForecastObservationTable
        comparison={comparison}
        isLoading={isComparisonLoading}
        error={currentComparison?.error ?? null}
        onRetry={retry}
      />

      <aside className="overview-method" aria-label="Metod">
        <p>
          <strong>Metod:</strong> Clarus jämför prognoser mot observerat väder
          och ger varje prognoskälla ett betyg mellan 0 och 10.{" "}
          <Link to="/metod">Läs mer om metoden</Link>
        </p>
      </aside>

      <footer className="overview-footer">
        <p>
          Datakällor: SMHI, MET Norway och DWD ICON via Open-Meteo.
          Observationer: SMHI.{" "}
          <button
            type="button"
            aria-expanded={showDataSources}
            aria-controls="overview-data-sources-details"
            onClick={() => setShowDataSources((previous) => !previous)}
          >
            Läs mer om datakällorna
          </button>
        </p>
        <p
          id="overview-data-sources-details"
          className="overview-footer__details"
          hidden={!showDataSources}
        >
          SMHI levererar SNOW-prognoser och observationer. MET Norway levererar
          sina prognoser. DWD ICON-prognoser hämtas via Open-Meteo.
        </p>
      </footer>
    </div>
  );
}
