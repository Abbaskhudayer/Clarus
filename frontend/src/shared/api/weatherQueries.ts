import { queryOptions } from "@tanstack/react-query";

import type {
  ForecastHorizonDays,
  HistoryPeriodDays,
} from "../types/weatherApi";
import {
  getAccuracyHistory,
  getForecastComparisons,
  getSourceRankings,
  getWeatherLocations,
} from "./weatherApi";

export const weatherQueries = {
  locations: () =>
    queryOptions({
      queryKey: ["weather", "locations"],
      queryFn: () => getWeatherLocations(),
    }),
  rankings: (location: string, horizonDays: ForecastHorizonDays) =>
    queryOptions({
      queryKey: ["weather", "rankings", location, horizonDays],
      queryFn: () => getSourceRankings({ location, horizonDays }),
    }),
  history: (
    location: string,
    horizonDays: ForecastHorizonDays,
    days: HistoryPeriodDays,
  ) =>
    queryOptions({
      queryKey: ["weather", "history", location, horizonDays, days],
      queryFn: () => getAccuracyHistory({ location, horizonDays, days }),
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
