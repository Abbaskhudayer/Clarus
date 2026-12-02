import type { DailyForecastSource, SourceRankingEntryResponse } from "../../shared/types/weatherApi";
import { sourceNames } from "./sourceNames";

type Props = {
  date: string;
  horizonDays: number;
  ranking: SourceRankingEntryResponse | null;
  forecastSource?: DailyForecastSource | null;
  status: "ready" | "coverage" | "ranking" | "loading" | "error";
  reason?: string;
  expanded?: boolean;
  onClick?: () => void;
};

const shortDay = new Intl.DateTimeFormat("sv-SE", { weekday: "short", timeZone: "UTC" });
const longDay = new Intl.DateTimeFormat("sv-SE", { weekday: "long", timeZone: "UTC" });
const shortDate = new Intl.DateTimeFormat("sv-SE", { day: "numeric", month: "short", timeZone: "UTC" });
const longDate = new Intl.DateTimeFormat("sv-SE", { day: "numeric", month: "long", timeZone: "UTC" });
const indexFormat = new Intl.NumberFormat("sv-SE", { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const valueFormat = new Intl.NumberFormat("sv-SE", { minimumFractionDigits: 1, maximumFractionDigits: 1 });

export function ForecastRecommendationCard({ date, horizonDays, ranking, forecastSource, status, reason, expanded = false, onClick }: Props) {
  const dateValue = new Date(`${date}T12:00:00Z`);
  const ready = status === "ready" && ranking?.totalScore != null;
  const source = ready ? sourceNames[ranking.sourceKey] : null;
  const label = status === "coverage" ? "Otillräcklig prognostäckning"
    : status === "ranking" ? "Underlag saknas"
    : status === "error" ? "Kunde inte hämta underlag"
    : status === "loading" ? "Hämtar underlag" : "";

  return (
    <article className={`forecast-recommendation-card${expanded ? " forecast-recommendation-card--expanded" : ""}`} data-source={ranking?.sourceKey}>
      {ready && onClick ? (
        <button type="button" className="forecast-recommendation-card__button" onClick={onClick}
          aria-expanded={expanded} aria-controls={expanded ? "forecast-recommendation-detail" : undefined}
          aria-label={`${longDay.format(dateValue)} ${longDate.format(dateValue)}, ${source}, totalindex ${indexFormat.format(ranking.totalScore! * 10)} procent.${!expanded && forecastSource ? ` Temperatur ${forecastSource.temperature.value === null ? "saknas" : `${valueFormat.format(forecastSource.temperature.value)} grader Celsius`}, vind ${forecastSource.wind.value === null ? "saknas" : `${valueFormat.format(forecastSource.wind.value)} meter per sekund`}, nederbörd ${forecastSource.precipitation.value === null ? "saknas" : `${valueFormat.format(forecastSource.precipitation.value)} millimeter`}.` : ""} ${expanded ? "Stäng detaljer." : "Visa detaljer."}`}>
          <span className="forecast-recommendation-card__day">{expanded ? longDay.format(dateValue) : shortDay.format(dateValue)}</span>
          <span className="forecast-recommendation-card__date">{expanded ? longDate.format(dateValue) : shortDate.format(dateValue)}</span>
          {!expanded && forecastSource && <span className="forecast-recommendation-card__weather">
            <span className="forecast-recommendation-card__temperature" aria-label="Dygnsmedeltemperatur">
              <svg className="forecast-recommendation-card__weather-icon forecast-recommendation-card__weather-icon--temperature" viewBox="-2 -2 36 36" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" aria-hidden="true"><path d="M13 20V7a3 3 0 0 1 6 0v13a7 7 0 1 1-6 0Z"/><path d="M16 12v13"/></svg>
              <strong>{forecastSource.temperature.value === null ? "–" : `${valueFormat.format(forecastSource.temperature.value)} °C`}</strong>
              <small>Dygnsmedel</small>
            </span>
            <span className="forecast-recommendation-card__weather-row"><svg viewBox="-2 -2 36 36" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" aria-hidden="true"><path d="M3 11h20a4 4 0 1 0-4-4M3 16h26a4 4 0 1 1-4 4M3 21h14a4 4 0 1 1-4 4"/></svg> {forecastSource.wind.value === null ? "–" : `${valueFormat.format(forecastSource.wind.value)} m/s`}</span>
            <span className="forecast-recommendation-card__weather-row forecast-recommendation-card__weather-row--rain"><svg viewBox="-2 -2 36 36" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" aria-hidden="true"><path d="M8 21a7 7 0 0 1-.2-14 9 9 0 0 1 17.4 3A6 6 0 0 1 25 21"/><path d="M10 24v4M16 22v6M22 24v4"/></svg> {forecastSource.precipitation.value === null ? "–" : `${valueFormat.format(forecastSource.precipitation.value)} mm`}</span>
          </span>}
          {expanded && <span className="forecast-recommendation-card__caption">Sammanvägt träffsäkerhetsindex</span>}
          <strong className="forecast-recommendation-card__score">{indexFormat.format(ranking.totalScore! * 10)}%</strong>
          {!expanded && <span className="forecast-recommendation-card__caption">Totalindex</span>}
          <span className="forecast-recommendation-card__source">{source}</span>
          <span className="forecast-recommendation-card__horizon">Dag {horizonDays}</span>
          {!expanded && <span className="forecast-recommendation-card__chevron" aria-hidden="true">›</span>}
        </button>
      ) : (
        <div className="forecast-recommendation-card__static" tabIndex={-1} aria-label={`${longDay.format(dateValue)} ${longDate.format(dateValue)}, dag ${horizonDays}: ${label}. ${reason ?? ""}`}>
          <span className="forecast-recommendation-card__day">{expanded ? longDay.format(dateValue) : shortDay.format(dateValue)}</span>
          <span className="forecast-recommendation-card__date">{expanded ? longDate.format(dateValue) : shortDate.format(dateValue)}</span>
          <strong className="forecast-recommendation-card__score">–</strong>
          <span className="forecast-recommendation-card__unavailable">{label}</span>
          {status === "coverage" && reason && !expanded && (
            <details className="forecast-recommendation-card__reason">
              <summary>Varför?</summary>
              <p>{reason}</p>
            </details>
          )}
          <span className="forecast-recommendation-card__horizon">Dag {horizonDays}</span>
        </div>
      )}
    </article>
  );
}
