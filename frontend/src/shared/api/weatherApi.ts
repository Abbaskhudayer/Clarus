import type {
  AccuracyHistoryResponse,
  DailyForecastResponse,
  ForecastComparisonsResponse,
  ForecastHorizonDays,
  HistoryPeriodDays,
  SourceRankingsResponse,
  WeatherLocationResponse,
} from "../types/weatherApi";

const API_BASE_URL = (
  import.meta.env.VITE_API_BASE_URL || "http://localhost:5242"
).replace(/\/+$/, "");

type WeatherQuery = {
  location: string;
  horizonDays: ForecastHorizonDays;
  signal?: AbortSignal;
};

type HistoryQuery = WeatherQuery & {
  days: HistoryPeriodDays;
};

type ComparisonQuery = WeatherQuery & {
  date?: string;
};

export class WeatherApiError extends Error {
  readonly status: number | null;

  constructor(message: string, status: number | null = null) {
    super(message);
    this.name = "WeatherApiError";
    this.status = status;
  }
}

// Hämtar JSON och skiljer nätverksfel från HTTP-fel.
async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  let response: Response;

  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      method: "GET",
      signal,
    });
  } catch (error) {
    if (signal?.aborted) {
      throw error;
    }

    throw new WeatherApiError("Det gick inte att ansluta till vädertjänsten.");
  }

  if (!response.ok) {
    throw new WeatherApiError(
      response.status === 503
        ? "Väderdata är tillfälligt otillgängliga."
        : "Det gick inte att hämta väderdata.",
      response.status,
    );
  }

  try {
    return (await response.json()) as T;
  } catch {
    throw new WeatherApiError("Vädertjänsten returnerade ett ogiltigt svar.");
  }
}

function createWeatherQuery({
  location,
  horizonDays,
}: WeatherQuery): URLSearchParams {
  return new URLSearchParams({
    location,
    horizonDays: String(horizonDays),
  });
}

export function getWeatherLocations(
  signal?: AbortSignal,
): Promise<WeatherLocationResponse[]> {
  return getJson<WeatherLocationResponse[]>("/api/locations", signal);
}

export function getAllRankings(location: string): Promise<SourceRankingsResponse[]> {
  const query = new URLSearchParams({ location });
  return getJson<SourceRankingsResponse[]>(`/api/rankings/all?${query}`);
}

export function getDailyForecasts(location: string, signal?: AbortSignal): Promise<DailyForecastResponse> {
  const query = new URLSearchParams({ location });
  return getJson<DailyForecastResponse>(`/api/forecasts/daily?${query}`, signal);
}

export function getAccuracyHistory({
  location,
  horizonDays,
  days,
  signal,
}: HistoryQuery): Promise<AccuracyHistoryResponse> {
  const query = createWeatherQuery({
    location,
    horizonDays,
  });

  query.set("days", String(days));

  return getJson<AccuracyHistoryResponse>(`/api/history?${query}`, signal);
}

export function getForecastComparisons({
  location,
  horizonDays,
  date,
  signal,
}: ComparisonQuery): Promise<ForecastComparisonsResponse> {
  const query = createWeatherQuery({
    location,
    horizonDays,
  });

  if (date !== undefined) {
    query.set("date", date);
  }

  return getJson<ForecastComparisonsResponse>(
    `/api/comparisons?${query}`,
    signal,
  );
}
