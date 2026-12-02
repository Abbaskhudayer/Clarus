import { queryOptions } from "@tanstack/react-query";

import type {
  AccuracyHistoryResponse,
  ForecastHorizonDays,
  SourceRankingsResponse,
  HistoryPeriodDays,
} from "../types/weatherApi";
import {
  getAccuracyHistory,
  getForecastComparisons,
  getAllRankings,
  getDailyForecasts,
  getWeatherLocations,
} from "./weatherApi";

function allRankings(location: string) {
  return queryOptions({
    queryKey: ["weather", "rankings", location],
    queryFn: () => getAllRankings(location),
  });
}

function selectPeriod(history: AccuracyHistoryResponse, days: HistoryPeriodDays) {
  if (days === 30) return history;
  const start = new Date(history.lastDate + "T00:00:00Z");
  start.setUTCDate(start.getUTCDate() - days + 1);
  const firstDate = start.toISOString().slice(0, 10);
  return { ...history, firstDate, points: history.points.filter(p => p.windowEndDate >= firstDate) };
}

export const weatherQueries = {
  locations: () =>
    queryOptions({
      queryKey: ["weather", "locations"],
      queryFn: () => getWeatherLocations(),
    }),
  allRankings,
  dailyForecasts: (location: string, swedishBaseDate: string) =>
    queryOptions({
      queryKey: ["weather", "daily", location, swedishBaseDate],
      queryFn: ({ signal }) => getDailyForecasts(location, signal),
    }),
  rankings: (location: string, horizonDays: ForecastHorizonDays) => ({
    ...allRankings(location),
    select: (results: SourceRankingsResponse[]) =>
      results.find(result => result.horizonDays === horizonDays),
  }),
  history: (
    location: string,
    horizonDays: ForecastHorizonDays,
    days: HistoryPeriodDays,
  ) =>
    queryOptions({
      queryKey: ["weather", "history", location, horizonDays, 30],
      queryFn: () => getAccuracyHistory({ location, horizonDays, days: 30 }),
      select: (history) => selectPeriod(history, days),
    }),
  comparisons: (
    location: string,
    horizonDays: ForecastHorizonDays,
    date?: string,
  ) =>
    queryOptions({
      queryKey: ["weather", "comparisons", location, horizonDays, date ?? null],
      queryFn: () => getForecastComparisons({ location, horizonDays, date }),
    }),
};
