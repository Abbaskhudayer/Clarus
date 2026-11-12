type SidebarIconName =
  | "overview"
  | "ranking"
  | "history"
  | "comparison"
  | "method"
  | "sources";

type NavigationItem = {
  label: string;
  icon: SidebarIconName;
  active: boolean;
};

const navigationItems: NavigationItem[] = [
  { label: "Översikt", icon: "overview", active: true },
  { label: "Ranking", icon: "ranking", active: false },
  { label: "Historik", icon: "history", active: false },
  { label: "Jämförelser", icon: "comparison", active: false },
  { label: "Metod", icon: "method", active: false },
];

function SidebarIcon({ name }: { name: SidebarIconName }) {
  return (
    <svg
      aria-hidden="true"
      width="19"
      height="19"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.8"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      {name === "overview" && (
        <>
          <path d="m3 10 9-7 9 7v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V10Z" />
          <path d="M9 21v-8h6v8" />
        </>
      )}

      {name === "ranking" && (
        <>
          <path d="M4 20V10" />
          <path d="M9 20V4" />
          <path d="M14 20v-7" />
          <path d="M19 20v-11" />
        </>
      )}

      {name === "history" && (
        <>
          <path d="M3 11a9 9 0 1 1 2.7 6.4" />
          <path d="M3 4v7h7" />
          <path d="M12 7v5l3 2" />
        </>
      )}

      {name === "comparison" && (
        <>
          <circle cx="6" cy="5" r="2" />
          <circle cx="18" cy="19" r="2" />
          <path d="M6 7v10a2 2 0 0 0 2 2h8" />
          <path d="M18 17V7a2 2 0 0 0-2-2h-3" />
          <path d="m15 3-2 2 2 2" />
        </>
      )}

      {name === "method" && (
        <>
          <path d="M12 6.5C9.5 4.5 6 4 3 5v14c3-1 6.5-.5 9 1.5" />
          <path d="M12 6.5c2.5-2 6-2.5 9-1.5v14c-3-1-6.5-.5-9 1.5" />
          <path d="M12 6.5v14" />
        </>
      )}

      {name === "sources" && (
        <>
          <circle cx="12" cy="12" r="9" />
          <path d="M12 11v5" />
          <path d="M12 8h.01" />
        </>
      )}
    </svg>
  );
}

export function AppSidebar() {
  return (
    <aside className="app-sidebar">
      <div className="app-sidebar__brand">Clarus</div>

      <nav className="app-sidebar__navigation" aria-label="Huvudmeny">
        {navigationItems.map((item) => (
          <span
            key={item.label}
            className={`app-sidebar__item${item.active ? " app-sidebar__item--active" : ""}`}
            aria-current={item.active ? "page" : undefined}
          >
            <SidebarIcon name={item.icon} />
            <span>{item.label}</span>
          </span>
        ))}
      </nav>

      <div className="app-sidebar__footer">
        <span className="app-sidebar__item app-sidebar__item--footer">
          <SidebarIcon name="sources" />
          <span>Datakällor</span>
        </span>
      </div>
    </aside>
  );
}
