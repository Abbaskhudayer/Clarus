import { useEffect, useState } from "react";
import { Link } from "react-router";

import {
  getSourceRankings,
  getWeatherLocations,
} from "../shared/api/weatherApi";

import type {
  ForecastHorizonDays,
  SourceRankingsResponse,
  WeatherLocationResponse,
  WeatherSourceKey,
} from "../shared/types/weatherApi";

import "../shared/styles/rankings.css";

type LocationsResult = {
  data: WeatherLocationResponse[];
  error: string | null;
};

type RankingResult =
  | { data: SourceRankingsResponse; error?: never }
  | { data?: never; error: string };

type RankingResults = {
  key: string;
  byHorizon: Partial<Record<ForecastHorizonDays, RankingResult>>;
};

const horizonOptions: readonly ForecastHorizonDays[] = [1, 2, 3, 4, 5, 6, 7];

const sourceOrder: readonly WeatherSourceKey[] = [
  "smhi-snow",
  "met-norway",
  "dwd-icon",
];

const sourceNames: Record<WeatherSourceKey, string> = {
  "smhi-snow": "SMHI SNOW",
  "met-norway": "MET Norway",
  "dwd-icon": "DWD ICON",
};

const scoreFormatter = new Intl.NumberFormat("sv-SE", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

const dateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  year: "numeric",
  timeZone: "UTC",
});

const shortDateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  timeZone: "UTC",
});

function formatDate(date: string, short = false): string {
  const parsedDate = new Date(`${date}T12:00:00Z`);
  return (short ? shortDateFormatter : dateFormatter).format(parsedDate);
}

function formatPlacement(rank: number): string {
  return `${rank}:${rank <= 2 ? "a" : "e"}`;
}

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : "Ett oväntat fel inträffade.";
}

export function RankingsPage() {
  const [locationsResult, setLocationsResult] =
    useState<LocationsResult | null>(null);
  const [selectedLocation, setSelectedLocation] = useState("");
  const [horizonDays, setHorizonDays] = useState<ForecastHorizonDays>(1);
  const [refreshVersion, setRefreshVersion] = useState(0);
  const [rankingResults, setRankingResults] = useState<RankingResults | null>(
    null,
  );
  const [showDataSources, setShowDataSources] = useState(false);

  const rankingsKey = `${selectedLocation}|${refreshVersion}`;

  // Hämtar tillgängliga väderstationer och sätter den valda platsen.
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

  // Hämtar alla horisonter en gång per ort för båda rankingsektionerna.
  useEffect(() => {
    if (!selectedLocation) return;

    const controller = new AbortController();

    for (const days of horizonOptions) {
      getSourceRankings({
        location: selectedLocation,
        horizonDays: days,
        signal: controller.signal,
      })
        .then((data) => {
          if (controller.signal.aborted) return;

          setRankingResults((previous) => ({
            key: rankingsKey,
            byHorizon: {
              ...(previous?.key === rankingsKey ? previous.byHorizon : {}),
              [days]: { data },
            },
          }));
        })
        .catch((error: unknown) => {
          if (controller.signal.aborted) return;

          setRankingResults((previous) => ({
            key: rankingsKey,
            byHorizon: {
              ...(previous?.key === rankingsKey ? previous.byHorizon : {}),
              [days]: { error: getErrorMessage(error) },
            },
          }));
        });
    }

    return () => controller.abort();
  }, [selectedLocation, rankingsKey]);

  const byHorizon =
    rankingResults?.key === rankingsKey ? rankingResults.byHorizon : {};
  const currentRanking = byHorizon[horizonDays] ?? null;
  const rankings = currentRanking?.data ?? null;

  // Tabellens radordning följer rankingen för vald prognoshorisont.
  const tableSourceOrder =
    rankings?.rankings.map((item) => item.sourceKey) ?? sourceOrder;

  const isRankingLoading = Boolean(selectedLocation) && currentRanking === null;
  const isTableLoading =
    Boolean(selectedLocation) &&
    horizonOptions.some((days) => byHorizon[days] === undefined);
  const failedHorizons = horizonOptions.filter(
    (days) => byHorizon[days]?.error,
  );

  const retry = () => setRefreshVersion((previous) => previous + 1);

  return (
    <div className="rankings-page">
      <header className="rankings-header">
        <div className="rankings-header__heading">
          <h1>Ranking</h1>
          <p>
            Se vilka väderkällor som har varit mest träffsäkra för prognoser 1–7
            dagar framåt.
          </p>
        </div>

        <div className="rankings-header__right">
          <label className="rankings-header__location">
            <span className="rankings-sr-only">Välj ort</span>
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
              name="location"
              value={selectedLocation}
              disabled={
                locationsResult === null || locationsResult.data.length === 0
              }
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
              className="rankings-header__chevron"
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

          {rankings && (
            <p className="rankings-header__updated">
              Senast utvärderade väderdag:{" "}
              <time dateTime={rankings.lastObservationDate}>
                {formatDate(rankings.lastObservationDate)}
              </time>
            </p>
          )}
        </div>
      </header>

      {locationsResult?.error && (
        <div className="rankings-message" role="alert">
          <span>{locationsResult.error}</span>
          <button type="button" onClick={retry}>
            Försök igen
          </button>
        </div>
      )}

      {locationsResult &&
        !locationsResult.error &&
        locationsResult.data.length === 0 && (
          <p className="rankings-message" role="status">
            Inga orter finns tillgängliga.
          </p>
        )}

      <section
        className="rankings-panel"
        aria-labelledby="rankings-panel-title"
      >
        <div className="rankings-panel__top">
          <h2 id="rankings-panel-title">Rangordning</h2>

          <div
            className="rankings-panel__horizons"
            role="group"
            aria-label="Välj prognoshorisont"
          >
            {horizonOptions.map((days) => (
              <button
                key={days}
                type="button"
                className={`rankings-panel__horizon${horizonDays === days ? " rankings-panel__horizon--active" : ""}`}
                aria-pressed={horizonDays === days}
                onClick={() => setHorizonDays(days)}
              >
                {days} d
              </button>
            ))}
          </div>
        </div>

        {isRankingLoading && (
          <p className="rankings-message" role="status">
            Hämtar rankingresultat...
          </p>
        )}

        {currentRanking?.error && (
          <div className="rankings-message" role="alert">
            <span>{currentRanking.error}</span>
            <button type="button" onClick={retry}>
              Försök igen
            </button>
          </div>
        )}

        {rankings && rankings.rankings.length === 0 && (
          <p className="rankings-message" role="status">
            Ingen ranking finns tillgänglig.
          </p>
        )}

        {rankings && rankings.rankings.length > 0 && (
          <>
            <ol className="rankings-list">
              {rankings.rankings.map((ranking) => (
                <li
                  key={ranking.sourceKey}
                  className={`rankings-item${ranking.rank !== null ? ` rankings-item--rank-${ranking.rank}` : ""}`}
                >
                  <span className="rankings-item__position">
                    {ranking.rank === null
                      ? "–"
                      : formatPlacement(ranking.rank)}
                  </span>
                  <span className="rankings-item__source">
                    {sourceNames[ranking.sourceKey] ?? ranking.sourceKey}
                  </span>
                  <div className="rankings-item__track" aria-hidden="true">
                    {ranking.totalScore !== null && (
                      <div
                        className="rankings-item__bar"
                        style={{
                          width: `${Math.min(100, Math.max(0, ranking.totalScore * 10))}%`,
                        }}
                      />
                    )}
                  </div>
                  <span className="rankings-item__score">
                    {ranking.totalScore === null ? (
                      <span className="rankings-item__unavailable">
                        Betyg saknas
                      </span>
                    ) : (
                      scoreFormatter.format(ranking.totalScore)
                    )}
                  </span>
                </li>
              ))}
            </ol>

            <p className="rankings-panel__note">
              Totalbetyg 0–10 baserat på de senaste 30 avslutade väderdagarna (
              {formatDate(rankings.firstObservationDate, true)}–
              {formatDate(rankings.lastObservationDate, true)}), {horizonDays}{" "}
              {horizonDays === 1 ? "dag" : "dagar"} framåt. Källor med samma
              betyg delar placering.
            </p>
          </>
        )}
      </section>

      <section
        className="rankings-panel rankings-matrix"
        aria-labelledby="rankings-matrix-title"
      >
        <h2 id="rankings-matrix-title">Betyg per prognoshorisont</h2>
        <p className="rankings-matrix__description">
          Så förändras träffsäkerheten ju längre fram prognosen gäller. Bästa
          källan per dag är markerad.
        </p>

        {isTableLoading && (
          <p className="rankings-matrix__status" role="status">
            Hämtar betyg för 1–7 dagar...
          </p>
        )}

        {failedHorizons.length > 0 && (
          <div className="rankings-message" role="alert">
            <span>
              Kunde inte hämta betyg för{" "}
              {failedHorizons.map((days) => `${days} d`).join(", ")}.
            </span>
            <button type="button" onClick={retry}>
              Försök igen
            </button>
          </div>
        )}

        <div
          className="rankings-matrix__scroll"
          role="region"
          aria-label="Betyg för alla prognoshorisonter, rulla horisontellt vid behov"
          tabIndex={0}
        >
          <table className="rankings-matrix__table">
            <caption className="rankings-sr-only">
              Totalbetyg mellan 0 och 10 per väderkälla och prognoshorisont.
            </caption>
            <thead>
              <tr>
                <th scope="col">Källa</th>
                {horizonOptions.map((days) => (
                  <th
                    key={days}
                    scope="col"
                    className={
                      days === horizonDays
                        ? "rankings-matrix__column--selected"
                        : undefined
                    }
                  >
                    {days} d
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {tableSourceOrder.map((sourceKey) => {
                const selectedRank = rankings?.rankings.find(
                  (item) => item.sourceKey === sourceKey,
                )?.rank;

                return (
                  <tr key={sourceKey}>
                    <th scope="row">
                      <span
                        className={`rankings-matrix__dot${selectedRank !== null && selectedRank !== undefined ? ` rankings-matrix__dot--rank-${selectedRank}` : ""}`}
                        aria-hidden="true"
                      />
                      {sourceNames[sourceKey]}
                    </th>
                    {horizonOptions.map((days) => {
                      const result = byHorizon[days];
                      const entry = result?.data?.rankings.find(
                        (item) => item.sourceKey === sourceKey,
                      );
                      const isBest =
                        entry?.rank === 1 && entry.totalScore !== null;
                      const score = entry?.totalScore;
                      const cellTitle =
                        result?.error ??
                        entry?.totalScoreUnavailableReason ??
                        undefined;

                      return (
                        <td
                          key={days}
                          className={
                            days === horizonDays
                              ? "rankings-matrix__column--selected"
                              : undefined
                          }
                        >
                          <span
                            className={`rankings-matrix__value${isBest ? " rankings-matrix__value--best" : ""}`}
                            title={cellTitle}
                          >
                            {result === undefined
                              ? "…"
                              : typeof score === "number"
                                ? scoreFormatter.format(score)
                                : "–"}
                          </span>
                        </td>
                      );
                    })}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>

        <p className="rankings-matrix__note">
          – = Betyg saknas på grund av otillräckligt underlag.
        </p>
      </section>

      <footer className="rankings-footer">
        <p>
          <Link to="/metod">Hur räknas betyget?</Link>
        </p>
        <p>
          Prognosdata: SMHI SNOW, MET Norway och DWD ICON (via Open-Meteo).
          Observationer: SMHI.{" "}
          <button
            type="button"
            aria-expanded={showDataSources}
            aria-controls="rankings-data-sources-details"
            onClick={() => setShowDataSources((previous) => !previous)}
          >
            Läs mer om datakällorna
          </button>
        </p>
        <p
          id="rankings-data-sources-details"
          className="rankings-footer__details"
          hidden={!showDataSources}
        >
          SMHI levererar SNOW-prognoser och observationer. MET Norway levererar
          sina prognoser. DWD ICON-prognoser hämtas via Open-Meteo.
        </p>
      </footer>
    </div>
  );
}
