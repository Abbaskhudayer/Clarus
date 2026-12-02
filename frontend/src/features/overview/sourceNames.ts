import type { WeatherSourceKey } from "../../shared/types/weatherApi";

export const sourceNames: Record<WeatherSourceKey, string> = {
  "smhi-snow": "SMHI SNOW",
  "met-norway": "MET Norway",
  "dwd-icon": "DWD ICON",
};
