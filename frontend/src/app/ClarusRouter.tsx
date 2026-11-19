import { BrowserRouter, Route, Routes } from "react-router";
// import { DataSourcesPage } from "../pages/DataSourcesPage";

import { AppLayout } from "../shared/components/AppLayout";
import { OverviewPage } from "../pages/OverviewPage";
import { RankingsPage } from "../pages/RankingsPage";
import { AccuracyHistoryPage } from "../pages/AccuracyHistoryPage";
import { ForecastComparisonPage } from "../pages/ForecastComparisonPage";
import { MethodologyPage } from "../pages/MethodologyPage";
import { NotFoundPage } from "../pages/NotFoundPage";

export function ClarusRouter() {
  return (
    <BrowserRouter>
      <AppLayout>
        <Routes>
          <Route path="/" element={<OverviewPage />} />
          <Route path="/ranking" element={<RankingsPage />} />
          <Route path="/historik" element={<AccuracyHistoryPage />} />
          <Route path="/jamforelser" element={<ForecastComparisonPage />} />
          <Route path="/metod" element={<MethodologyPage />} />
          {/* <Route path="/datakallor" element={<DataSourcesPage />} /> */}
          <Route path="*" element={<NotFoundPage />} />
        </Routes>
      </AppLayout>
    </BrowserRouter>
  );
}
