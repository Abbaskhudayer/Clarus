import { useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useEffect } from "react";

import { OverviewHeader } from "../features/overview/OverviewHeader";
import { ForecastScoreCard } from "../features/overview/ForecastScoreCard";
import { AccuracyHistoryChart } from "../features/accuracy-history/AccuracyHistoryChart";
import { ForecastObservationTable } from "../features/overview/ForecastObservationTable";
import { ForecastRecommendations } from "../features/overview/ForecastRecommendations";
import { InformationPanel } from "../shared/components/InformationPanel";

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

const horizonOptions: readonly ForecastHorizonDays[] = [1, 2, 3, 4, 5, 6, 7];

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

const swedishDateFormatter = new Intl.DateTimeFormat("sv-SE", {
  year: "numeric", month: "2-digit", day: "2-digit", timeZone: "Europe/Stockholm",
});

function swedishToday() {
  return swedishDateFormatter.format(new Date());
}

function nextSwedishMidnight() {
  const now = Date.now();
  const today = swedishDateFormatter.format(now);
  let low = now;
  let high = now + 26 * 60 * 60 * 1000;
  while (high - low > 1000) {
    const middle = Math.floor((low + high) / 2);
    if (swedishDateFormatter.format(middle) === today) low = middle;
    else high = middle;
  }
  return high + 100 - now;
}

export function OverviewPage() {
  const queryClient = useQueryClient();
  const [locationChoice, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);
  const [historyDays, setHistoryDays] = useState<HistoryPeriodDays>(7);
  const [baseDate, setBaseDate] = useState(swedishToday);

  useEffect(() => {
    const updateDate = () => {
      const current = swedishToday();
      if (current !== baseDate) {
        setBaseDate(current);
        void queryClient.invalidateQueries({ queryKey: ["weather", "rankings"] });
      }
    };
    const timer = window.setTimeout(updateDate, nextSwedishMidnight());
    document.addEventListener("visibilitychange", updateDate);
    return () => { window.clearTimeout(timer); document.removeEventListener("visibilitychange", updateDate); };
  }, [baseDate, queryClient]);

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
    ...weatherQueries.allRankings(selectedLocation),
    enabled: Boolean(selectedLocation),
  });
  const dailyQuery = useQuery({
    ...weatherQueries.dailyForecasts(selectedLocation, baseDate),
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

  const allRankings = rankingQuery.data ?? null;
  const rankings = allRankings?.find(result => result.horizonDays === horizonDays) ?? null;
  const daily = dailyQuery.data?.baseDate === baseDate && dailyQuery.data.location === selectedLocation ? dailyQuery.data : null;
  const history = historyQuery.data ?? null;
  const comparison = comparisonQuery.data ?? null;
  const isRankingLoading = Boolean(selectedLocation) && rankingQuery.isFetching && !allRankings;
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
  const dailyError = dailyQuery.isError && !daily && !dailyQuery.isFetching
    ? getErrorMessage(dailyQuery.error) : null;

  const retry = () => {
    void queryClient.invalidateQueries({ queryKey: ["weather"] });
  };

  return (
    <div className="overview-page">
      <OverviewHeader
        locations={locationsResult?.data ?? []}
        selectedLocation={selectedLocation}
        lastObservationDate={rankings?.lastObservationDate ?? null}
        isLoadingLocations={locationsQuery.isFetching && !locationsQuery.data}
        onLocationChange={setSelectedLocation}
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

      {selectedLocation && <ForecastRecommendations
        key={selectedLocation}
        baseDate={baseDate}
        daily={daily}
        rankings={allRankings}
        isLoading={isRankingLoading || (dailyQuery.isFetching && !daily)}
        error={rankingError ?? dailyError}
        onRetry={retry}
      />}

      <section
        className="overview-results"
        aria-labelledby="overview-results-title"
      >
        <div className="overview-results__top">
          <div>
            <h2 id="overview-results-title" className="overview-results__heading">
              Rankning av prognoskällor
            </h2>
            <p className="overview-results__subheading">
              Prognoser {horizonDays} {horizonDays === 1 ? "dag" : "dagar"} framåt
              {rankings &&
                ` · Totalbetyg baserat på de senaste ${history?.rollingWindowDays ?? 30} dagarna (${formatDate(rankings.firstObservationDate)}–${formatDate(rankings.lastObservationDate)})`}
            </p>
          </div>
          <label className="overview-header__control overview-results__horizon">
            <span className="visually-hidden">Välj prognoshorisont för rankning och analys</span>
            <select
              name="horizonDays"
              value={horizonDays}
              onChange={(event) => setHorizonDays(Number(event.target.value) as ForecastHorizonDays)}
            >
              {horizonOptions.map((days) => (
                <option key={days} value={days}>
                  {days} {days === 1 ? "dag" : "dagar"} framåt
                </option>
              ))}
            </select>
          </label>
        </div>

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

      <InformationPanel />
    </div>
  );
}
