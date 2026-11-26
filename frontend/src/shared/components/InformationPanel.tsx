import { Link } from "react-router";
import "../styles/informationPanel.css";

export function InformationPanel() {
  return (
    <aside className="information-panel" aria-label="Metod och datakällor">
      <p>
        <strong>Metod:</strong> Clarus jämför prognoser mot observerat väder och ger varje prognoskälla ett betyg mellan 0 och 10. {" "}
        <Link to="/metod">Läs mer om metoden</Link>
      </p>
      <p>
        <strong>Datakällor:</strong> Prognosdata från SMHI SNOW, MET Norway och DWD ICON via Open-Meteo. Observationer från SMHI. {" "}
        <Link to="/datakallor">Läs mer om datakällorna</Link>
      </p>
    </aside>
  );
}
