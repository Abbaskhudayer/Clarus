import { useEffect, useState } from "react";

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
  | { key: string; data: SourceRankingsResponse; error?: never }
  | { key: string; data?: never; error: string };

const horizonOptions: readonly ForecastHorizonDays[] = [1, 2, 3, 4, 5, 6, 7];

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
  const [rankingResult, setRankingResult] = useState<RankingResult | null>(
    null,
  );

  const rankingKey = `${selectedLocation}|${horizonDays}|${refreshVersion}`;

  // Hämtar tillgängliga väderorter och sätter den första som standard.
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

  // Hämtar färdigberäknad ranking för vald ort och prognoshorisont.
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

  const currentRanking =
    rankingResult?.key === rankingKey ? rankingResult : null;
  const rankings = currentRanking?.data ?? null;
  const isRankingLoading = Boolean(selectedLocation) && currentRanking === null;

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
    </div>
  );
}
