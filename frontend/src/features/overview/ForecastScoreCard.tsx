import type {
  SourceRankingEntryResponse,
  WeatherSourceKey,
} from "../../shared/types/weatherApi";

type ForecastScoreCardProps = {
  ranking: SourceRankingEntryResponse;
};

const sourceNames: Record<WeatherSourceKey, string> = {
  "smhi-snow": "SMHI SNOW",
  "met-norway": "MET Norway",
  "dwd-icon": "DWD ICON",
};

const scoreFormatter = new Intl.NumberFormat("sv-SE", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

export function ForecastScoreCard({ ranking }: ForecastScoreCardProps) {
  const hasScore = ranking.totalScore !== null;
  const isTopRanked = hasScore && ranking.rank === 1;

  return (
    <article
      className={`forecast-score-card${hasScore ? ` forecast-score-card--rank-${ranking.rank}` : ""}`}
      aria-label={`Träffsäkerhet för ${sourceNames[ranking.sourceKey]}`}
    >
      <div className="forecast-score-card__header">
        {isTopRanked && (
          <span className="forecast-score-card__badge">Mest träffsäker</span>
        )}

        <h2 className="forecast-score-card__source">
          {sourceNames[ranking.sourceKey]}
        </h2>
      </div>

      <div className="forecast-score-card__result">
        <span className="forecast-score-card__label">Totalbetyg</span>

        {hasScore ? (
          <p className="forecast-score-card__score">
            <strong>{scoreFormatter.format(ranking.totalScore!)}</strong>
            <span> / 10</span>
          </p>
        ) : (
          <p className="forecast-score-card__unavailable">Betyg saknas</p>
        )}
      </div>
    </article>
  );
}
