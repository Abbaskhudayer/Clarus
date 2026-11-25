import type { ReactNode } from "react";
import { useLocation } from "react-router";
import { AppSidebar } from "./AppSidebar";
import "../styles/layout.css";

type AppLayoutProps = {
  children?: ReactNode;
};

export function AppLayout({ children }: AppLayoutProps) {
  const { pathname } = useLocation();
  return (
    <div className="app-layout">
      <AppSidebar key={pathname} />

      <main id="main-content" className="app-layout__main">
        {children}
      </main>
    </div>
  );
}
