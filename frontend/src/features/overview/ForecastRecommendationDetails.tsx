import { useState } from "react";
import type { ReactNode } from "react";
import type { DailyForecastSource, ForecastParameterAccuracyResult, ForecastPrecipitationAccuracyResult, SourceRankingEntryResponse } from "../../shared/types/weatherApi";
import { sourceNames } from "./sourceNames";

type Props = {
  source: DailyForecastSource;
  ranking: SourceRankingEntryResponse;
  tied: boolean;
  onClose: () => void;
};

const valueFormat = new Intl.NumberFormat("sv-SE", { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const percentFormat = new Intl.NumberFormat("sv-SE", { maximumFractionDigits: 1 });
const collectedFormat = new Intl.DateTimeFormat("sv-SE", { dateStyle: "medium", timeStyle: "short", timeZone: "Europe/Stockholm" });

type Parameter = {
  label: string;
  subtitle: string;
  icon: ReactNode;
  className: string;
  value: number | null;
  unit: string;
  reason: string | null;
  accuracy: ForecastParameterAccuracyResult | ForecastPrecipitationAccuracyResult;
};

export function ForecastRecommendationDetails({ source, ranking, tied, onClose }: Props) {
  const parameters: Parameter[] = [
    { label: "Temperatur", subtitle: "Dygnsmedel", icon: <svg viewBox="-2 -2 36 36" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round"><path d="M13 20V7a3 3 0 0 1 6 0v13a7 7 0 1 1-6 0Z"/><path d="M16 12v13"/></svg>, className: "temperature", value: source.temperature.value, unit: "°C", reason: source.temperature.unavailableReason, accuracy: ranking.temperature },
    { label: "Vindhastighet", subtitle: "Dygnsmedel", icon: <svg viewBox="-2 -2 36 36" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round"><path d="M3 11h20a4 4 0 1 0-4-4M3 16h26a4 4 0 1 1-4 4M3 21h14a4 4 0 1 1-4 4"/></svg>, className: "wind", value: source.wind.value, unit: "m/s", reason: source.wind.unavailableReason, accuracy: ranking.wind },
    { label: "Nederbörd", subtitle: "Dygnssumma", icon: <svg viewBox="-2 -2 36 36" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round"><path d="M8 21a7 7 0 0 1-.2-14 9 9 0 0 1 17.4 3A6 6 0 0 1 25 21"/><path d="M10 24v4M16 22v6M22 24v4"/></svg>, className: "precipitation", value: source.precipitation.value, unit: "mm", reason: source.precipitation.unavailableReason, accuracy: ranking.precipitation },
  ];
  const scores = parameters.map(parameter => parameter.accuracy.accuracyScore);
  const scoreExpression = scores.every(score => score !== null)
    ? `(${scores.map(score => `${percentFormat.format(score! * 10)} %`).join(" + ")}) / 3`
    : "Delindex saknas";
  const collected = source.retrievedAtUtc ? new Date(source.retrievedAtUtc) : null;
  const [openedAt] = useState(() => Date.now());
  const old = collected ? openedAt - collected.getTime() > 36 * 60 * 60 * 1000 : false;

  return (
    <div id="forecast-recommendation-detail" className="forecast-recommendation-details" data-source={source.sourceKey}>
      <div className="forecast-recommendation-details__heading">
        <div>
          <h3>Aktuell prognos från {sourceNames[source.sourceKey]}</h3>
          {tied && <span className="forecast-recommendation-details__tie">Delad förstaplats</span>}
        </div>
        <button type="button" className="forecast-recommendation-details__close" onClick={onClose} aria-label="Stäng detaljvyn">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
            <path d="M5 5l14 14M19 5L5 19" />
          </svg>
        </button>
      </div>
      <div className="forecast-recommendation-details__parameters">
        {parameters.map(parameter => (
          <section key={parameter.label} className="forecast-recommendation-details__parameter" aria-label={parameter.label}>
            <span className={`forecast-recommendation-details__icon forecast-recommendation-details__icon--${parameter.className}`} aria-hidden="true">{parameter.icon}</span>
            <h4>{parameter.label}</h4>
            <p className="forecast-recommendation-details__subtitle">{parameter.subtitle}</p>
            <p className="forecast-recommendation-details__value">{parameter.value === null ? "–" : `${valueFormat.format(parameter.value)} ${parameter.unit}`}</p>
            {parameter.value === null && <p className="forecast-recommendation-details__reason">{parameter.reason ?? "Dygnsvärde saknas."}</p>}
            <div className="forecast-recommendation-details__accuracy">
              <strong>{parameter.accuracy.accuracyScore === null ? "–" : `${percentFormat.format(parameter.accuracy.accuracyScore * 10)} %`}</strong>
              <span>Historiskt träffsäkerhetsindex</span>
            </div>
          </section>
        ))}
      </div>
      <div className="forecast-recommendation-details__total">
        <div>
          <h4>Sammanvägt träffsäkerhetsindex</h4>
          <p>{scoreExpression}</p>
        </div>
      </div>
      <p className="forecast-recommendation-details__note">Samtliga tre parametrar har samma vikt i totalbetyget.</p>
      <p className="forecast-recommendation-details__collected">Prognosen samlades in {collected ? collectedFormat.format(collected) : "vid okänd tid"}.{old && " Nyare prognos har ännu inte samlats in."}</p>
    </div>
  );
}
