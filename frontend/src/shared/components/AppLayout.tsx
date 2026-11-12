import type { ReactNode } from "react";
import { AppSidebar } from "./AppSidebar";
import "../styles/layout.css";

type AppLayoutProps = {
  children?: ReactNode;
};

export function AppLayout({ children }: AppLayoutProps) {
  return (
    <div className="app-layout">
      <AppSidebar />

      <main id="main-content" className="app-layout__main">
        {children}
      </main>
    </div>
  );
}
