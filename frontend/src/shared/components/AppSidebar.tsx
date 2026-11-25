import { useEffect, useRef, useState } from "react";
import { NavLink } from "react-router";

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
  path: string;
};

const navigationItems: NavigationItem[] = [
  { label: "Översikt", icon: "overview", path: "/" },
  { label: "Ranking", icon: "ranking", path: "/ranking" },
  { label: "Historik", icon: "history", path: "/historik" },
  {
    label: "Jämförelser",
    icon: "comparison",
    path: "/jamforelser",
  },
  { label: "Metod", icon: "method", path: "/metod" },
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
  const [isOpen, setIsOpen] = useState(false);
  const menuButtonRef = useRef<HTMLButtonElement>(null);
  const menuRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!isOpen) return;
    const isMobile = window.matchMedia("(max-width: 700px)");
    const previousOverflow = document.body.style.overflow;
    if (isMobile.matches) document.body.style.overflow = "hidden";
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        setIsOpen(false);
        menuButtonRef.current?.focus();
      }
    };
    const handlePointerDown = (event: PointerEvent) => {
      if (event.target instanceof Node && !menuRef.current?.contains(event.target) && !menuButtonRef.current?.contains(event.target)) {
        setIsOpen(false);
      }
    };
    document.addEventListener("keydown", handleKeyDown);
    document.addEventListener("pointerdown", handlePointerDown);
    return () => {
      document.body.style.overflow = previousOverflow;
      document.removeEventListener("keydown", handleKeyDown);
      document.removeEventListener("pointerdown", handlePointerDown);
    };
  }, [isOpen]);

  return (
    <>
    {isOpen && <div className="app-sidebar__backdrop" aria-hidden="true" onClick={() => setIsOpen(false)} />}
    <aside className="app-sidebar">
      <div className="app-sidebar__header">
        <div className="app-sidebar__brand">Clarus</div>
        <button ref={menuButtonRef} className="app-sidebar__toggle" type="button" aria-expanded={isOpen} aria-controls="app-navigation" onClick={() => setIsOpen((open) => !open)}>
          <svg aria-hidden="true" width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><path d={isOpen ? "M5 5l14 14M19 5 5 19" : "M4 6h16M4 12h16M4 18h16"} /></svg>
          <span>Meny</span>
        </button>
      </div>

      <div ref={menuRef} id="app-navigation" className={`app-sidebar__menu${isOpen ? " app-sidebar__menu--open" : ""}`}>
      <nav className="app-sidebar__navigation" aria-label="Huvudmeny" onClick={() => setIsOpen(false)}>
        {navigationItems.map((item) => (
          <NavLink
            key={item.path}
            to={item.path}
            end
            className={({ isActive }) =>
              `app-sidebar__item${isActive ? " app-sidebar__item--active" : ""}`
            }
          >
            <SidebarIcon name={item.icon} />
            <span>{item.label}</span>
          </NavLink>
        ))}
      </nav>

      <div className="app-sidebar__footer">
        <NavLink
          to="/datakallor"
          onClick={() => setIsOpen(false)}
          end
          className={({ isActive }) =>
            `app-sidebar__item app-sidebar__item--footer${
              isActive ? " app-sidebar__item--active" : ""
            }`
          }
        >
          <SidebarIcon name="sources" />
          <span>Datakällor</span>
        </NavLink>
      </div>
      </div>
    </aside>
    </>
  );
}
