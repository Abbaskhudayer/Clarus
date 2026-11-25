import { HorizontalScrollArea } from "../../shared/components/HorizontalScrollArea";
import type {
  AccuracyHistoryResponse,
  SourceRankingsResponse,
  WeatherSourceKey,
} from "../../shared/types/weatherApi";

type AccuracyHistorySummaryProps = {
  history: AccuracyHistoryResponse | null;
  rankings: SourceRankingsResponse | null;
};

type Source = {
  key: WeatherSourceKey;
  name: string;
};

const sources: Source[] = [
  {
    key: "smhi-snow",
    name: "SMHI SNOW",
  },
  {
    key: "met-norway",
    name: "MET Norway",
  },
  {
    key: "dwd-icon",
    name: "DWD ICON",
  },
];

const scoreFormatter = new Intl.NumberFormat("sv-SE", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

function formatScore(score: number | null): string {
  return score === null ? "Saknas" : scoreFormatter.format(score);
}

function formatChange(change: number | null): string {
  if (change === null) return "Saknas";
  if (change > 0) return `↑ +${scoreFormatter.format(change)}`;
  if (change < 0) return `↓ ${scoreFormatter.format(change)}`;

  return `→ ${scoreFormatter.format(change)}`;
}

export function AccuracyHistorySummary({
  history,
  rankings,
}: AccuracyHistorySummaryProps) {
  if (!history) return null;

  const orderedSources = rankings
    ? [...sources].sort((first, second) => {
        const firstIndex = rankings.rankings.findIndex(
          (entry) => entry.sourceKey === first.key,
        );
        const secondIndex = rankings.rankings.findIndex(
          (entry) => entry.sourceKey === second.key,
        );

        return (
          (firstIndex < 0 ? sources.length : firstIndex) -
          (secondIndex < 0 ? sources.length : secondIndex)
        );
      })
    : sources;

  return (
    <section
      className="overview-panel accuracy-summary"
      aria-labelledby="accuracy-summary-title"
    >
      <h2 id="accuracy-summary-title">Sammanfattning för perioden</h2>

      <HorizontalScrollArea
        className="accuracy-summary__table-wrapper"
        label="Sammanfattning av träffsäkerhet för vald period"
      >
        <table className="accuracy-summary__table">
          <thead>
            <tr>
              <th scope="col">Källa</th>
              <th scope="col">Senaste</th>
              <th scope="col">Högsta</th>
              <th scope="col">Lägsta</th>
              <th scope="col">Förändring</th>
            </tr>
          </thead>

          <tbody>
            {orderedSources.map((source) => {
              const sourcePoints = history.points.filter(
                (point) => point.sourceKey === source.key,
              );

              const scores = sourcePoints
                .map((point) => point.totalScore)
                .filter((score): score is number => score !== null);

              const firstScore =
                sourcePoints.find(
                  (point) => point.windowEndDate === history.firstDate,
                )?.totalScore ?? null;

              const latestScore =
                sourcePoints.find(
                  (point) => point.windowEndDate === history.lastDate,
                )?.totalScore ?? null;

              const highestScore =
                scores.length > 0 ? Math.max(...scores) : null;

              const lowestScore =
                scores.length > 0 ? Math.min(...scores) : null;

              const change =
                firstScore !== null && latestScore !== null
                  ? latestScore - firstScore
                  : null;

              const rank =
                rankings?.rankings.find(
                  (entry) => entry.sourceKey === source.key,
                )?.rank ?? null;

              const rankClass =
                rank === 1 || rank === 2 || rank === 3
                  ? ` accuracy-summary__row--rank-${rank}`
                  : "";

              const changeClass =
                change === null || change === 0
                  ? ""
                  : change > 0
                    ? " accuracy-summary__change--increase"
                    : " accuracy-summary__change--decrease";

              return (
                <tr
                  key={source.key}
                  className={`accuracy-summary__row${rankClass}`}
                >
                  <th scope="row">
                    <span
                      className="accuracy-summary__source-dot"
                      aria-hidden="true"
                    />
                    {source.name}
                  </th>

                  <td className="accuracy-summary__latest">
                    {formatScore(latestScore)}
                  </td>

                  <td>{formatScore(highestScore)}</td>

                  <td>{formatScore(lowestScore)}</td>

                  <td className={`accuracy-summary__change${changeClass}`}>
                    {formatChange(change)}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </HorizontalScrollArea>

      <p className="accuracy-summary__note">
        Förändring = visar hur många poäng betyget har ökat eller minskat under
        vald period.
      </p>
    </section>
  );
}
