import { useRef, useState } from "react";
import { HorizontalScrollArea } from "../../shared/components/HorizontalScrollArea";

import type {
  AccuracyHistoryResponse,
  ForecastHorizonDays,
  HistoryPeriodDays,
  SourceRankingsResponse,
  WeatherSourceKey,
} from "../../shared/types/weatherApi";

type AccuracyHistoryChartProps = {
  history: AccuracyHistoryResponse | null;
  rankings: SourceRankingsResponse | null;
  days: HistoryPeriodDays;
  isLoading: boolean;
  error: string | null;
  onDaysChange: (days: HistoryPeriodDays) => void;
  onRetry: () => void;
  variant?: "overview" | "history";
  horizonDays?: ForecastHorizonDays;
  onHorizonChange?: (days: ForecastHorizonDays) => void;
};

type ChartPoint = {
  x: number;
  y: number;
};

const sources: {
  key: WeatherSourceKey;
  name: string;
}[] = [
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

function getRankColor(rank: number | null | undefined): string {
  if (rank === 1) return "var(--color-rank-first)";
  if (rank === 2) return "var(--color-rank-second)";
  if (rank === 3) return "var(--color-rank-third)";
  return "var(--color-text-secondary)";
}

const periodOptions: readonly HistoryPeriodDays[] = [7, 14, 21, 30];
const horizonOptions: readonly ForecastHorizonDays[] = [1, 2, 3, 4, 5, 6, 7];

const chartWidth = 1024;
const chartHeight = 306;
const chartLeft = 40;
const chartRight = 14;
const chartTop = 14;
const chartBottom = 266;

const dateFormatter = new Intl.DateTimeFormat("sv-SE", {
  day: "numeric",
  month: "short",
  timeZone: "UTC",
});

const scoreFormatter = new Intl.NumberFormat("sv-SE", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

function formatDate(date: string): string {
  return dateFormatter.format(new Date(`${date}T12:00:00Z`));
}

// Skapar datumaxeln utifrån backendens faktiska datumintervall.
function getDates(firstDate: string, lastDate: string): string[] {
  const dates: string[] = [];
  const current = new Date(`${firstDate}T12:00:00Z`);
  const last = new Date(`${lastDate}T12:00:00Z`);

  while (current <= last && dates.length < 31) {
    dates.push(current.toISOString().slice(0, 10));
    current.setUTCDate(current.getUTCDate() + 1);
  }

  return dates;
}

function getX(index: number, count: number): number {
  if (count <= 1) {
    return (chartLeft + chartWidth - chartRight) / 2;
  }

  return (
    chartLeft + (index / (count - 1)) * (chartWidth - chartLeft - chartRight)
  );
}

function getY(score: number): number {
  return chartBottom - (score / 10) * (chartBottom - chartTop);
}

function getTooltipY(
  history: AccuracyHistoryResponse,
  dates: readonly string[],
  x: number,
  width: number,
  height: number,
): number {
  const top = chartTop + 8;
  const pointYs: number[] = [];

  for (const point of history.points) {
    if (point.totalScore === null) continue;

    const dateIndex = dates.indexOf(point.windowEndDate);
    if (dateIndex < 0) continue;

    const pointX = getX(dateIndex, dates.length);
    if (pointX < x - 6 || pointX > x + width + 6) continue;

    pointYs.push(getY(point.totalScore));
  }

  const bottom = Math.min(
    chartBottom - height - 8,
    pointYs.length > 0 ? Math.max(...pointYs) + 12 : chartBottom - height - 8,
  );
  let topOverlap = 0;
  let bottomOverlap = 0;

  for (const pointY of pointYs) {
    if (pointY >= top - 6 && pointY <= top + height + 6) topOverlap++;
    if (pointY >= bottom - 6 && pointY <= bottom + height + 6) {
      bottomOverlap++;
    }
  }

  return bottomOverlap <= topOverlap ? bottom : top;
}

// Saknade betyg delar upp kurvan i separata segment.
function getSegments(
  history: AccuracyHistoryResponse,
  dates: readonly string[],
  sourceKey: WeatherSourceKey,
): ChartPoint[][] {
  const scores = new Map(
    history.points
      .filter((point) => point.sourceKey === sourceKey)
      .map((point) => [point.windowEndDate, point.totalScore]),
  );

  const segments: ChartPoint[][] = [];
  let currentSegment: ChartPoint[] = [];

  dates.forEach((date, index) => {
    const score = scores.get(date);

    if (score === null || score === undefined) {
      if (currentSegment.length > 0) {
        segments.push(currentSegment);
        currentSegment = [];
      }

      return;
    }

    currentSegment.push({
      x: getX(index, dates.length),
      y: getY(score),
    });
  });

  if (currentSegment.length > 0) {
    segments.push(currentSegment);
  }

  return segments;
}

// Skapar en SVG-sökväg för en uppsättning datapunkter med mjuka kurvor.
function createPath(points: readonly ChartPoint[]): string {
  if (points.length === 0) return "";

  let path = `M ${points[0].x} ${points[0].y}`;

  for (let index = 1; index < points.length; index++) {
    const previous = points[index - 1];
    const current = points[index];
    const middleX = (previous.x + current.x) / 2;

    path += ` C ${middleX} ${previous.y}, ${middleX} ${current.y}, ${current.x} ${current.y}`;
  }

  return path;
}

export function AccuracyHistoryChart({
  history,
  rankings,
  days,
  isLoading,
  error,
  onDaysChange,
  onRetry,
  variant = "overview",
  horizonDays,
  onHorizonChange,
}: AccuracyHistoryChartProps) {
  const canvasRef = useRef<HTMLDivElement>(null);
  const [activeTooltip, setActiveTooltip] = useState<{
    date: string;
    x: number;
  } | null>(null);
  const [hiddenSources, setHiddenSources] = useState<WeatherSourceKey[]>([]);
  const isHistoryVariant = variant === "history";
  const dates = history ? getDates(history.firstDate, history.lastDate) : [];

  const hasScores =
    history?.points.some((point) => point.totalScore !== null) ?? false;

  const hasVisibleScores =
    !isHistoryVariant ||
    (history?.points.some(
      (point) =>
        point.totalScore !== null && !hiddenSources.includes(point.sourceKey),
    ) ??
      false);

  const labelStep = dates.length <= 14 ? 1 : dates.length <= 21 ? 2 : 3;
  const activeDate = activeTooltip?.date ?? null;
  const activeIndex = activeDate ? dates.indexOf(activeDate) : -1;
  const tooltipWidth = 202;
  const tooltipHeight = isHistoryVariant
    ? 39 + (sources.length - hiddenSources.length) * 21
    : 102;
  const tooltipY =
    history && activeTooltip
      ? getTooltipY(
          history,
          dates,
          activeTooltip.x,
          tooltipWidth,
          tooltipHeight,
        )
      : chartTop + 8;
  const sourceColors = Object.fromEntries(
    sources.map((source) => [
      source.key,
      getRankColor(
        rankings?.rankings.find((entry) => entry.sourceKey === source.key)
          ?.rank,
      ),
    ]),
  ) as Record<WeatherSourceKey, string>;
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
  const visibleSources = isHistoryVariant
    ? orderedSources.filter((source) => !hiddenSources.includes(source.key))
    : orderedSources;

  function showTooltip(date: string, index: number, svg: SVGSVGElement) {
    const canvas = canvasRef.current;
    if (!canvas) return;

    const scale = chartWidth / svg.clientWidth;
    const visibleLeft = canvas.scrollLeft * scale;
    const visibleRight = (canvas.scrollLeft + canvas.clientWidth) * scale;
    const x = Math.max(
      visibleLeft + 8,
      Math.min(getX(index, dates.length) + 12, visibleRight - tooltipWidth - 8),
    );

    setActiveTooltip({ date, x });
  }

  return (
    <section
      className={
        isHistoryVariant
          ? "overview-panel overview-chart history-chart"
          : "overview-panel overview-chart"
      }
      aria-labelledby="overview-chart-title"
    >
      {isHistoryVariant && (
        <h2 id="overview-chart-title" className="history-page__visually-hidden">
          Historisk träffsäkerhet
        </h2>
      )}

      {!isHistoryVariant && (
        <div className="overview-chart__top">
          <h2 id="overview-chart-title">Historisk träffsäkerhet</h2>

          <div
            className="overview-chart__periods"
            role="group"
            aria-label="Välj historikperiod"
          >
            {periodOptions.map((period) => (
              <button
                key={period}
                type="button"
                className={
                  period === days
                    ? "overview-chart__period overview-chart__period--active"
                    : "overview-chart__period"
                }
                aria-pressed={period === days}
                onClick={() => {
                  setActiveTooltip(null);
                  onDaysChange(period);
                }}
              >
                {period} d
              </button>
            ))}
          </div>
        </div>
      )}

      {isHistoryVariant && (
        <div className="history-chart__filters">
          <div>
            <p className="history-chart__filter-label">
              <strong>Prognoshorisont</strong> – hur långt framåt prognosen
              gällde
            </p>

            <div
              className="history-chart__buttons history-chart__horizon-buttons"
              role="group"
              aria-label="Välj prognosens framförhållning"
            >
              {horizonOptions.map((horizon) => (
                <button
                  key={horizon}
                  type="button"
                  className={`history-chart__button${
                    horizonDays === horizon
                      ? " history-chart__button--active"
                      : ""
                  }`}
                  aria-pressed={horizonDays === horizon}
                  onClick={() => {
                    setActiveTooltip(null);
                    onHorizonChange?.(horizon);
                  }}
                >
                  {horizon} d framåt
                </button>
              ))}
            </div>

            <select
              id="history-horizon-select"
              name="horizonDays"
              className="history-chart__horizon-select"
              aria-label="Välj prognosens framförhållning"
              value={horizonDays ?? 1}
              onChange={(event) => {
                setActiveTooltip(null);
                onHorizonChange?.(
                  Number(event.target.value) as ForecastHorizonDays,
                );
              }}
            >
              {horizonOptions.map((horizon) => (
                <option key={horizon} value={horizon}>
                  {horizon} {horizon === 1 ? "dag" : "dagar"} framåt
                </option>
              ))}
            </select>
          </div>

          <div>
            <p className="history-chart__filter-label">
              <strong>Visningsperiod</strong> – hur många dagar bakåt diagrammet
              visar
            </p>

            <div
              className="history-chart__buttons"
              role="group"
              aria-label="Välj historikperiod"
            >
              {periodOptions.map((period) => (
                <button
                  key={period}
                  type="button"
                  className={`history-chart__button${
                    days === period ? " history-chart__button--active" : ""
                  }`}
                  aria-pressed={days === period}
                  onClick={() => {
                    setActiveTooltip(null);
                    onDaysChange(period);
                  }}
                >
                  {period} d
                </button>
              ))}
            </div>
          </div>
        </div>
      )}

      <div className="overview-chart__details">
        <p>
          Varje punkt visar ett rullande {history?.rollingWindowDays ?? 30}
          -dagarsbetyg fram till och med punktens datum.
        </p>

        <div className="overview-chart__legend">
          {isHistoryVariant &&
            orderedSources.map((source) => {
              const isHidden = hiddenSources.includes(source.key);

              return (
                <button
                  key={source.key}
                  type="button"
                  className="overview-chart__legend-item history-chart__legend-button"
                  aria-pressed={!isHidden}
                  aria-label={
                    isHidden ? `Visa ${source.name}` : `Dölj ${source.name}`
                  }
                  title={
                    isHidden ? `Visa ${source.name}` : `Dölj ${source.name}`
                  }
                  onClick={() => {
                    setActiveTooltip(null);
                    setHiddenSources((previous) =>
                      previous.includes(source.key)
                        ? previous.filter((key) => key !== source.key)
                        : [...previous, source.key],
                    );
                  }}
                >
                  <span
                    className="overview-chart__legend-dot"
                    style={{ backgroundColor: sourceColors[source.key] }}
                    aria-hidden="true"
                  />

                  {source.name}

                  {isHidden && (
                    <svg
                      className="history-chart__legend-eye"
                      viewBox="0 0 24 24"
                      aria-hidden="true"
                    >
                      <path d="M10.73 5.08A10.43 10.43 0 0 1 12 5c7 0 10 7 10 7a13.16 13.16 0 0 1-1.67 2.68" />
                      <path d="M6.61 6.61A13.53 13.53 0 0 0 2 12s3 7 10 7a9.74 9.74 0 0 0 5.39-1.61" />
                      <path d="M9.53 9.53a3.5 3.5 0 0 0 4.94 4.94" />
                      <path d="M2 2l20 20" />
                    </svg>
                  )}
                </button>
              );
            })}

          {!isHistoryVariant &&
            orderedSources.map((source) => (
              <span key={source.key} className="overview-chart__legend-item">
                <span
                  className="overview-chart__legend-dot"
                  style={{ backgroundColor: sourceColors[source.key] }}
                  aria-hidden="true"
                />

                {source.name}
              </span>
            ))}
        </div>
      </div>

      {isLoading && (
        <p className="overview-message" role="status">
          Hämtar historiska betyg...
        </p>
      )}

      {error && (
        <div className="overview-message" role="alert">
          <span>{error}</span>
          <button type="button" onClick={onRetry}>
            Försök igen
          </button>
        </div>
      )}

      {isHistoryVariant && history && visibleSources.length === 0 && (
        <p className="overview-message" role="status">
          Välj minst en prognoskälla för att visa diagrammet.
        </p>
      )}

      {history && !hasScores && !isHistoryVariant && (
        <p className="overview-message" role="status">
          Det finns ännu inte tillräckligt med jämförelsedata för att visa
          historiska betyg.
        </p>
      )}

      {isHistoryVariant &&
        history &&
        visibleSources.length > 0 &&
        !hasVisibleScores && (
          <p className="overview-message" role="status">
            Det finns inget betyg att visa för de valda prognoskällorna och
            perioden.
          </p>
        )}

      {history && hasScores && hasVisibleScores && (
        <HorizontalScrollArea
          scrollRef={canvasRef}
          className="overview-chart__canvas"
          label="Historikdiagram, rulla horisontellt vid behov"
          onScroll={() => setActiveTooltip(null)}
        >
          <svg
            viewBox={`0 0 ${chartWidth} ${chartHeight}`}
            role="img"
            aria-labelledby="overview-chart-title"
            aria-describedby="overview-chart-svg-description"
            onPointerLeave={() => setActiveTooltip(null)}
          >
            <desc id="overview-chart-svg-description">
              Linjediagram över verkliga totalbetyg för SMHI SNOW, MET Norway
              och DWD ICON. Skalan går från 0 till 10.
            </desc>

            {[0, 2, 4, 6, 8, 10].map((value) => (
              <g key={value}>
                <line
                  x1={chartLeft}
                  y1={getY(value)}
                  x2={chartWidth - chartRight}
                  y2={getY(value)}
                  className="overview-chart__gridline"
                />

                <text
                  x={chartLeft - 9}
                  y={getY(value) + 4}
                  textAnchor="end"
                  className="overview-chart__axis-label"
                >
                  {value}
                </text>
              </g>
            ))}

            <line
              x1={chartLeft}
              y1={chartTop}
              x2={chartLeft}
              y2={chartBottom}
              className="overview-chart__axis-line"
            />

            <line
              x1={chartLeft}
              y1={chartBottom}
              x2={chartWidth - chartRight}
              y2={chartBottom}
              className="overview-chart__axis-line"
            />

            {dates.map((date, index) => {
              if (index % labelStep !== 0 && index !== dates.length - 1) {
                return null;
              }

              return (
                <text
                  key={date}
                  x={getX(index, dates.length)}
                  y={chartBottom + 19}
                  textAnchor="middle"
                  className="overview-chart__axis-label"
                >
                  {formatDate(date)}
                </text>
              );
            })}

            {visibleSources.map((source) =>
              getSegments(history, dates, source.key).map((segment, index) => (
                <g key={`${source.key}-${index}`}>
                  {segment.length > 1 && (
                    <path
                      d={createPath(segment)}
                      fill="none"
                      stroke={sourceColors[source.key]}
                      strokeWidth="2"
                      strokeLinecap="round"
                      strokeLinejoin="round"
                    />
                  )}

                  {segment.map((point, pointIndex) => (
                    <circle
                      key={pointIndex}
                      cx={point.x}
                      cy={point.y}
                      r="3.5"
                      fill={sourceColors[source.key]}
                      stroke="var(--color-background-card)"
                      strokeWidth="1.5"
                    />
                  ))}
                </g>
              )),
            )}

            {dates.map((date, index) => {
              const x = getX(index, dates.length);
              const previousX =
                index === 0 ? chartLeft : getX(index - 1, dates.length);
              const nextX =
                index === dates.length - 1
                  ? chartWidth - chartRight
                  : getX(index + 1, dates.length);

              return (
                <rect
                  key={date}
                  className="overview-chart__hit-area"
                  x={index === 0 ? chartLeft : (previousX + x) / 2}
                  y={chartTop}
                  width={
                    (index === dates.length - 1
                      ? chartWidth - chartRight
                      : (x + nextX) / 2) -
                    (index === 0 ? chartLeft : (previousX + x) / 2)
                  }
                  height={chartBottom - chartTop}
                  fill="transparent"
                  onPointerEnter={(event) =>
                    showTooltip(
                      date,
                      index,
                      event.currentTarget.ownerSVGElement!,
                    )
                  }
                  onFocus={(event) =>
                    showTooltip(
                      date,
                      index,
                      event.currentTarget.ownerSVGElement!,
                    )
                  }
                  onBlur={() => setActiveTooltip(null)}
                  tabIndex={0}
                  aria-label={`Visa betyg för ${formatDate(date)}`}
                />
              );
            })}

            {activeIndex >= 0 && (
              <g
                className="overview-chart__tooltip"
                transform={`translate(${activeTooltip!.x}, ${tooltipY})`}
              >
                <rect width={tooltipWidth} height={tooltipHeight} rx="8" />

                <text x="12" y="20" className="overview-chart__tooltip-date">
                  {formatDate(activeDate!)}
                </text>

                {visibleSources.map((source, index) => {
                  const score = history.points.find(
                    (point) =>
                      point.windowEndDate === activeDate &&
                      point.sourceKey === source.key,
                  )?.totalScore;

                  return (
                    <g
                      key={source.key}
                      transform={`translate(0, ${37 + index * 21})`}
                    >
                      <circle
                        cx="15"
                        cy="-4"
                        r="3.5"
                        fill={sourceColors[source.key]}
                      />

                      <text x="25" className="overview-chart__tooltip-source">
                        {source.name}
                      </text>

                      <text
                        x={tooltipWidth - 12}
                        textAnchor="end"
                        className="overview-chart__tooltip-score"
                      >
                        {score === null || score === undefined
                          ? "Saknas"
                          : scoreFormatter.format(score)}
                      </text>
                    </g>
                  );
                })}
              </g>
            )}
          </svg>
        </HorizontalScrollArea>
      )}
    </section>
  );
}
