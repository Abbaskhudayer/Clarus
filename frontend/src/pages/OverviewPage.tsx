import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router";

import { OverviewHeader } from "../features/overview/OverviewHeader";
import { ForecastScoreCard } from "../features/overview/ForecastScoreCard";
import { AccuracyHistoryChart } from "../features/accuracy-history/AccuracyHistoryChart";
import { ForecastObservationTable } from "../features/overview/ForecastObservationTable";

import { weatherQueries } from "../shared/api/weatherQueries";

import type {
  ForecastHorizonDays,
  HistoryPeriodDays,
  WeatherLocationResponse,
} from "../shared/types/weatherApi";

import "../shared/styles/overview.css";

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
  const queryClient = useQueryClient();
  const [locationChoice, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);
  const [historyDays, setHistoryDays] = useState<HistoryPeriodDays>(7);
  const [showDataSources, setShowDataSources] = useState(false);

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

  const rankingQuery = useQuery({
    ...weatherQueries.rankings(selectedLocation, horizonDays),
    enabled: Boolean(selectedLocation),
  });
  const historyQuery = useQuery({
    ...weatherQueries.history(selectedLocation, horizonDays, historyDays),
    enabled: Boolean(selectedLocation),
  });
  const comparisonQuery = useQuery({
    ...weatherQueries.comparisons(selectedLocation, horizonDays),
    enabled: Boolean(selectedLocation),
  });

  const rankings = rankingQuery.data ?? null;
  const history = historyQuery.data ?? null;
  const comparison = comparisonQuery.data ?? null;
  const isRankingLoading = Boolean(selectedLocation) && rankingQuery.isFetching && !rankings;
  const isHistoryLoading = Boolean(selectedLocation) && historyQuery.isFetching && !history;
  const isComparisonLoading = Boolean(selectedLocation) && comparisonQuery.isFetching && !comparison;
  const rankingError = rankingQuery.isError && !rankings && !rankingQuery.isFetching
    ? getErrorMessage(rankingQuery.error)
    : null;
  const historyError = historyQuery.isError && !history && !historyQuery.isFetching
    ? getErrorMessage(historyQuery.error)
    : null;
  const comparisonError = comparisonQuery.isError && !comparison && !comparisonQuery.isFetching
    ? getErrorMessage(comparisonQuery.error)
    : null;

  const retry = () => {
    void queryClient.invalidateQueries({ queryKey: ["weather"] });
  };

  return (
    <div className="overview-page">
      <OverviewHeader
        locations={locationsResult?.data ?? []}
        selectedLocation={selectedLocation}
        horizonDays={horizonDays}
        lastObservationDate={rankings?.lastObservationDate ?? null}
        isLoadingLocations={locationsQuery.isFetching && !locationsQuery.data}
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

        {rankingError && (
          <div className="overview-message" role="alert">
            <span>{rankingError}</span>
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
        error={historyError}
        onDaysChange={setHistoryDays}
        onRetry={retry}
      />

      <ForecastObservationTable
        comparison={comparison}
        isLoading={isComparisonLoading}
        error={comparisonError}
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
