import { useRef, useState } from "react";
import { HorizontalScrollArea } from "../../shared/components/HorizontalScrollArea";
import type { DailyForecastResponse, ForecastHorizonDays, SourceRankingsResponse, WeatherSourceKey } from "../../shared/types/weatherApi";
import { ForecastRecommendationCard } from "./ForecastRecommendationCard";
import { ForecastRecommendationDetails } from "./ForecastRecommendationDetails";
import { sourceNames } from "./sourceNames";

type Props = {
  baseDate: string;
  daily: DailyForecastResponse | null;
  rankings: SourceRankingsResponse[] | null;
  isLoading: boolean;
  error: string | null;
  onRetry: () => void;
};

function addDays(date: string, days: number) {
  const result = new Date(`${date}T12:00:00Z`);
  result.setUTCDate(result.getUTCDate() + days);
  return result.toISOString().slice(0, 10);
}

export function ForecastRecommendations({ baseDate, daily, rankings, isLoading, error, onRetry }: Props) {
  const [expanded, setExpanded] = useState(false);
  const [selectedHorizon, setSelectedHorizon] = useState<ForecastHorizonDays>(1);
  const sectionRef = useRef<HTMLElement>(null);

  const days = Array.from({ length: 5 }, (_, index) => {
    const horizon = (index + 1) as ForecastHorizonDays;
    const forecastDay = daily?.days.find(day => day.horizonDays === horizon && day.date === addDays(baseDate, horizon)) ?? null;
    const rankingGroup = rankings?.find(group => group.horizonDays === horizon);
    const absentKeys = (Object.keys(sourceNames) as WeatherSourceKey[]).filter(key =>
      !forecastDay?.sources.some(source => source.sourceKey === key));
    const missingSources = forecastDay?.sources.filter(source => !source.hasSufficientCoverage) ?? [];
    const ranking = rankingGroup?.rankings.find(entry => entry.rank === 1 && entry.totalScore !== null) ?? null;
    const tied = (rankingGroup?.rankings.filter(entry => entry.rank === 1 && entry.totalScore !== null).length ?? 0) > 1;
    const status: "ready" | "coverage" | "ranking" | "loading" | "error" = error ? "error" : isLoading || !daily || !rankings ? "loading"
      : !forecastDay || absentKeys.length || missingSources.length ? "coverage" : !ranking ? "ranking" : "ready";
    const reason = !forecastDay ? "Dygnsprognos saknas." : [...missingSources.map(source => {
      const missing = [
        ["temperatur", source.temperature], ["vind", source.wind], ["nederbörd", source.precipitation],
      ] as const;
      const parameters = missing.filter(([, value]) => !value.hasCoverage).map(([name]) => name);
      const explanations = [...new Set(missing.filter(([, value]) => !value.hasCoverage)
        .map(([, value]) => value.unavailableReason).filter(Boolean))];
      return `${sourceNames[source.sourceKey]} saknar täckning för ${parameters.join(", ")}. ${explanations.join(" ")}`;
    }), ...absentKeys.map(key => `${sourceNames[key]} saknas i prognossvaret.`)].join(" ");
    return { horizon, date: forecastDay?.date ?? addDays(baseDate, horizon), forecastDay, ranking, tied, status, reason };
  });
  const selected = days[selectedHorizon - 1];

  const close = () => {
    setExpanded(false);
    requestAnimationFrame(() => sectionRef.current?.querySelector<HTMLElement>(`[data-horizon="${selectedHorizon}"] button, [data-horizon="${selectedHorizon}"] .forecast-recommendation-card__static`)?.focus());
  };
  const navigate = (direction: -1 | 1) => {
    const next = selectedHorizon + direction;
    if (next >= 1 && next <= 5) {
      setSelectedHorizon(next as ForecastHorizonDays);
      if (days[next - 1].status !== "ready")
        requestAnimationFrame(() => sectionRef.current?.querySelector<HTMLElement>(".forecast-recommendations__info")?.focus());
    }
  };

  return (
    <section ref={sectionRef} className="forecast-recommendations" aria-labelledby="forecast-recommendations-title">
      <h2 id="forecast-recommendations-title">Rekommenderade prognoskällor – kommande 5 dagar</h2>
      <p className="forecast-recommendations__subtitle">Baserat på historisk träffsäkerhet för temperatur, vind och nederbörd.</p>
      {error && <div className="overview-message" role="alert"><span>{error}</span><button type="button" onClick={onRetry}>Försök igen</button></div>}
      {expanded ? (
        <>
          <article className="forecast-recommendations__expanded">
            <div data-horizon={selected.horizon}>
              <ForecastRecommendationCard date={selected.date} horizonDays={selected.horizon} ranking={selected.ranking}
                forecastSource={selected.forecastDay?.sources.find(source => source.sourceKey === selected.ranking?.sourceKey)}
                status={selected.status} reason={selected.status === "coverage" ? selected.reason : undefined} expanded
                onClick={selected.status === "ready" ? close : undefined} />
            </div>
            {selected.status === "ready" && selected.forecastDay && selected.ranking ? (
              <ForecastRecommendationDetails
                source={selected.forecastDay.sources.find(source => source.sourceKey === selected.ranking!.sourceKey)!}
                ranking={selected.ranking} tied={selected.tied} onClose={close} />
            ) : (
              <div id="forecast-recommendation-detail" className="forecast-recommendations__info" role="status" tabIndex={-1}>
                <h3>{selected.status === "coverage" ? "Otillräcklig prognostäckning" : selected.status === "ranking" ? "Underlag saknas" : "Prognosunderlag saknas"}</h3>
                <p>{selected.status === "coverage" ? selected.reason : "Ingen rekommendation kan visas för den här dagen."}</p>
                <button type="button" onClick={close}>Stäng detaljvyn</button>
              </div>
            )}
          </article>
          <nav className="forecast-recommendations__navigation" aria-label="Navigera mellan rekommendationsdagar">
            <button type="button" onClick={() => navigate(-1)} disabled={selectedHorizon === 1}>‹ Föregående</button>
            <button type="button" onClick={() => navigate(1)} disabled={selectedHorizon === 5}>Nästa ›</button>
          </nav>
        </>
      ) : (
        <HorizontalScrollArea className="forecast-recommendations__cards" label="Rekommenderade prognoskällor för fem dagar">
          {days.map(day => (
            <div key={day.horizon} data-horizon={day.horizon}>
              <ForecastRecommendationCard date={day.date} horizonDays={day.horizon} ranking={day.ranking}
                forecastSource={day.forecastDay?.sources.find(source => source.sourceKey === day.ranking?.sourceKey)}
                status={day.status} reason={day.status === "coverage" ? day.reason : undefined} onClick={day.status === "ready" ? () => {
                  setSelectedHorizon(day.horizon);
                  setExpanded(true);
                  requestAnimationFrame(() => sectionRef.current?.querySelector<HTMLButtonElement>(`.forecast-recommendation-details__close`)?.focus());
                } : undefined} />
            </div>
          ))}
        </HorizontalScrollArea>
      )}
      <p className="forecast-recommendations__footnote">Rekommendationerna baseras på de senaste 30 dagarnas utvärderingar för respektive prognoshorisont. Indexet är inte en sannolikhet för att prognosen blir exakt rätt. Tillräckligt prognosunderlag krävs från samtliga tre källor.</p>
    </section>
  );
}
