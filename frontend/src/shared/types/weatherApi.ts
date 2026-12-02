export type WeatherSourceKey = "smhi-snow" | "met-norway" | "dwd-icon";
export type ForecastHorizonDays = 1 | 2 | 3 | 4 | 5 | 6 | 7;

export type DailyForecastParameter = {
  value: number | null;
  hasCoverage: boolean;
  unavailableReason: string | null;
};

export type DailyForecastSource = {
  sourceKey: WeatherSourceKey;
  retrievedAtUtc: string | null;
  hasSufficientCoverage: boolean;
  temperature: DailyForecastParameter;
  wind: DailyForecastParameter;
  precipitation: DailyForecastParameter;
};

export type DailyForecastDay = {
  horizonDays: ForecastHorizonDays;
  date: string;
  sources: DailyForecastSource[];
};

export type DailyForecastResponse = {
  location: string;
  baseDate: string;
  days: DailyForecastDay[];
};
export type HistoryPeriodDays = 7 | 14 | 21 | 30;

export type WeatherLocationResponse = {
  name: string;
  latitude: number;
  longitude: number;
  observationStationId: string;
  observationLatitude: number;
  observationLongitude: number;
};

export type ForecastParameterAccuracyResult = {
  parameterId: number;
  comparisonCount: number;
  minimumRequiredComparisons: number;
  hitCount: number;
  hitRate: number | null;
  tolerance: number;
  meanAbsoluteError: number | null;
  accuracyScore: number | null;
  accuracyScoreUnavailableReason: string | null;
};

export type ForecastPrecipitationAccuracyResult = {
  comparisonCount: number;
  minimumRequiredComparisons: number;
  comparedHours: number;
  amountHitCount: number;
  amountHitRate: number | null;
  amountToleranceMillimetersPerHour: number;
  rainThresholdMillimetersPerHour: number;
  meanAbsoluteErrorMillimeters: number | null;
  meanAbsoluteErrorMillimetersPerHour: number | null;
  truePositiveCount: number;
  trueNegativeCount: number;
  falsePositiveCount: number;
  falseNegativeCount: number;
  sensitivity: number | null;
  specificity: number | null;
  balancedAccuracy: number | null;
  falseAlarmRatio: number | null;
  accuracyScore: number | null;
  accuracyScoreUnavailableReason: string | null;
};

export type SourceRankingEntryResponse = {
  rank: number | null;
  sourceKey: WeatherSourceKey;
  totalScore: number | null;
  totalScoreUnavailableReason: string | null;
  temperature: ForecastParameterAccuracyResult;
  wind: ForecastParameterAccuracyResult;
  precipitation: ForecastPrecipitationAccuracyResult;
};

export type SourceRankingsResponse = {
  location: string;
  stationId: string;
  horizonDays: number;
  firstObservationDate: string;
  lastObservationDate: string;
  rankings: SourceRankingEntryResponse[];
};

export type AccuracyHistoryPointResponse = {
  windowEndDate: string;
  sourceKey: WeatherSourceKey;
  totalScore: number | null;
  totalScoreUnavailableReason: string | null;
  temperatureScore: number | null;
  temperatureComparisonCount: number;
  windScore: number | null;
  windComparisonCount: number;
  precipitationScore: number | null;
  precipitationComparisonCount: number;
};

export type AccuracyHistoryResponse = {
  location: string;
  stationId: string;
  horizonDays: number;
  rollingWindowDays: number;
  firstDate: string;
  lastDate: string;
  points: AccuracyHistoryPointResponse[];
};

export type ForecastComparisonEntryResponse = {
  sourceKey: WeatherSourceKey;
  parameterId: number;
  unit: string;
  forecastRetrievedAtUtc: string;
  observedAtUtc: string;
  intervalStartUtc: string | null;
  forecastValue: number;
  observedValue: number;
  deviation: number;
};

export type ForecastComparisonsResponse = {
  location: string;
  stationId: string;
  horizonDays: number;
  date: string;
  comparisons: ForecastComparisonEntryResponse[];
};
