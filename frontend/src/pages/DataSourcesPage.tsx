import "../shared/styles/dataSources.css";

type SourceLink = {
  href: string;
  label: string;
};

type DataSource = {
  title: string;
  description: string[];
  license: string;
  links: SourceLink[];
};

const dataSources: DataSource[] = [
  {
    title: "SMHI SNOW",
    description: [
      "Prognosdata från Sveriges meteorologiska och hydrologiska institut (SMHI).",
      "Används för temperatur, vind och nederbörd.",
    ],
    license: "CC BY 4.0",
    links: [
      {
        href: "https://www.smhi.se/",
        label: "smhi.se",
      },
      {
        href: "https://www.smhi.se/data/om-smhis-data/villkor-for-anvandning",
        label: "SMHI:s villkor för användning",
      },
    ],
  },
  {
    title: "MET Norway",
    description: [
      "Prognosdata från Meteorologisk institutt i Norge.",
      "Hämtas från deras Locationforecast-API.",
      "Används för temperatur, vind och nederbörd.",
    ],
    license: "NLOD 2.0 och CC BY 4.0",
    links: [
      {
        href: "https://www.met.no/",
        label: "met.no",
      },
      {
        href: "https://api.met.no/doc/TermsOfService",
        label: "MET Norways licensinformation",
      },
    ],
  },
  {
    title: "DWD ICON via Open-Meteo",
    description: [
      "Prognosdata från vädermodellen ICON, utvecklad av Deutscher Wetterdienst (DWD).",
      "Prognoserna hämtas via Open-Meteos DWD ICON API.",
      "Används för temperatur, vind och nederbörd.",
    ],
    license: "CC BY 4.0",
    links: [
      {
        href: "https://www.dwd.de/",
        label: "dwd.de",
      },
      {
        href: "https://open-meteo.com/",
        label: "open-meteo.com",
      },
      {
        href: "https://open-meteo.com/en/terms",
        label: "Open-Meteos villkor",
      },
    ],
  },
  {
    title: "SMHI Observationer",
    description: [
      "Faktiska vädermätningar från SMHI:s observationsstationer.",
      "Används som jämförelseunderlag för att utvärdera prognosernas träffsäkerhet.",
    ],
    license: "CC BY 4.0",
    links: [
      {
        href: "https://www.smhi.se/",
        label: "smhi.se",
      },
      {
        href: "https://www.smhi.se/data/om-smhis-data/villkor-for-anvandning",
        label: "SMHI:s villkor för användning",
      },
    ],
  },
];

function ExternalLink({ href, label }: SourceLink) {
  return (
    <a
      className="data-sources-link"
      href={href}
      target="_blank"
      rel="noopener noreferrer"
    >
      <span>{label}</span>

      <svg
        aria-hidden="true"
        width="13"
        height="13"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.8"
        strokeLinecap="round"
        strokeLinejoin="round"
      >
        <path d="M15 3h6v6" />
        <path d="m10 14 11-11" />
        <path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6" />
      </svg>
    </a>
  );
}

export function DataSourcesPage() {
  return (
    <div className="data-sources-page">
      <header className="data-sources-header">
        <h1>Datakällor</h1>
        <p>
          Varifrån väderdatan kommer, vilka API:er som används och vilka
          licenser som gäller.
        </p>
      </header>

      <section
        className="data-sources-grid"
        aria-label="Prognos- och observationskällor"
      >
        {dataSources.map((source) => (
          <article key={source.title} className="data-sources-card">
            <h2>{source.title}</h2>

            <div className="data-sources-card__description">
              {source.description.map((line) => (
                <p key={line}>{line}</p>
              ))}
            </div>

            <p className="data-sources-card__license">
              <strong>Licens:</strong> {source.license}
            </p>

            <ul className="data-sources-card__links">
              {source.links.map((link) => (
                <li key={link.href}>
                  <ExternalLink href={link.href} label={link.label} />
                </li>
              ))}
            </ul>
          </article>
        ))}
      </section>

      <aside className="data-sources-notice">
        Clarus hämtar prognoser och observationer från externa vädertjänster och
        använder dem för att beräkna egna träffsäkerhetsbetyg. Betygen är Clarus
        egna och ska inte förväxlas med väderleverantörernas officiella
        bedömningar
      </aside>
    </div>
  );
}
