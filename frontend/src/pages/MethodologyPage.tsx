import "../shared/styles/methodology.css";
import { Link } from "react-router";
import { HorizontalScrollArea } from "../shared/components/HorizontalScrollArea";

const methodologySteps = [
  {
    number: "1",
    title: "Prognosen sparas",
    description:
      "Varje dag hämtas och sparas prognoser från SMHI SNOW, MET Norway och DWD ICON för 1–7 dagar framåt.",
  },
  {
    number: "2",
    title: "Vädret mäts",
    description:
      "När dagen har passerat hämtas observationer från SMHI-mätstationen som är kopplad till orten.",
  },
  {
    number: "3",
    title: "Prognos möter verklighet",
    description:
      "Varje sparad prognos jämförs med observationen för samma tidpunkt eller tidsintervall.",
  },
  {
    number: "4",
    title: "Betyget räknas fram",
    description:
      "Resultaten från de senaste 30 avslutade väderdagarna blir ett betyg mellan 0 och 10.",
  },
];

export function MethodologyPage() {
  return (
    <div className="methodology-page">
      <header className="methodology-header">
        <h1>Metod</h1>
        <p>Så beräknas prognoskällornas träffsäkerhet.</p>
      </header>

      <ol className="methodology-steps">
        {methodologySteps.map((step) => (
          <li key={step.number} className="methodology-step">
            <span className="methodology-step__number" aria-hidden="true">
              {step.number}
            </span>
            <h2>{step.title}</h2>
            <p>{step.description}</p>
          </li>
        ))}
      </ol>

      <section
        className="methodology-panel"
        aria-labelledby="methodology-hit-title"
      >
        <h2 id="methodology-hit-title">Vad räknas som en träff?</h2>

        <HorizontalScrollArea
          className="methodology-table-wrapper"
          label="Träfftoleranser för väderparametrar"
        >
          <table className="methodology-table">
            <thead>
              <tr>
                <th scope="col">Parameter</th>
                <th scope="col">Träff om prognosen ligger inom</th>
                <th scope="col">Delbetyg</th>
              </tr>
            </thead>

            <tbody>
              <tr>
                <th scope="row">Temperatur</th>
                <td>±2 °C</td>
                <td>Andel träffar × 10</td>
              </tr>

              <tr>
                <th scope="row">Vind</th>
                <td>±2 m/s</td>
                <td>Andel träffar × 10</td>
              </tr>

              <tr>
                <th scope="row">Nederbörd</th>
                <td>±0,5 mm per timme</td>
                <td>Mängdträffar och regn/uppehåll väger lika</td>
              </tr>
            </tbody>
          </table>
        </HorizontalScrollArea>

        <p className="methodology-panel__description">
          För nederbörd bedöms både mängden och om prognosen fick rätt om det
          skulle regna eller vara uppehåll. Mer än 0,1 mm per timme räknas som
          regn. Regniga och torra perioder väger lika, så att en källa inte får
          högt betyg bara genom att alltid förutse uppehåll. För att
          nederbördsbetyget ska kunna räknas ut måste underlaget innehålla
          observationer av både regn och uppehåll.
        </p>
      </section>

      <section
        className="methodology-panel"
        aria-labelledby="methodology-total-title"
      >
        <h2 id="methodology-total-title">Totalbetyget</h2>

        <p className="methodology-panel__description">
          Totalbetyget är medelvärdet av de tre delbetygen för temperatur, vind
          och nederbörd. Det räknas separat för varje ort och varje
          prognoshorisont, så en källa kan vara bäst för prognoser 1 dag framåt
          men vara mindre träffsäker längre fram.
        </p>

        <ul className="methodology-facts">
          <li>
            <strong>Period:</strong> Betygen bygger på ett rullande
            30-dagarsunderlag – de senaste 30 avslutade väderdagarna.
          </li>
          <li>
            <strong>Tillräckligt underlag:</strong> Minst 24 giltiga jämförelser
            per parameter krävs och alla tre delbetyg måste finnas. Annars visas
            "Betyg saknas".
          </li>
          <li>
            <strong>Lika betyg:</strong> Källor med samma totalbetyg får samma
            placering.
          </li>
        </ul>
      </section>
      <section className="methodology-panel" aria-labelledby="methodology-recommendations-title">
        <h2 id="methodology-recommendations-title">Så rekommenderas prognoskällorna</h2>
        <p className="methodology-panel__description">
          För varje dag rekommenderas den prognoskälla som har högst historisk träffsäkerhet för vald
          ort och prognoshorisont. Träffsäkerhetsindexet baseras på de senaste 30 dagarnas utvärderingar
          och är inte en sannolikhet för att prognosen blir exakt rätt.
        </p>
        <p className="methodology-panel__description">
          Översikten visar de kommande fem dagarna. Temperatur och vindhastighet beräknas som
          tidsvägda dygnsmedelvärden, medan nederbörd visas som dygnssumma. Om en dygnssumma
          inte kan beräknas tillförlitligt visas ett streck.
        </p>
        <p className="methodology-panel__description">
          En rekommendation visas endast när samtliga tre prognoskällor har tillräckligt prognosunderlag
          för dygnet. Den historiska träffsäkerheten utvärderas genom jämförelser mellan prognoser
          och observationer för prognoshorisonter på 1–7 dagar.
        </p>
      </section>
      <p className="methodology-data-sources">
        Nyfiken på var väderdatan kommer ifrån?{" "}
        <Link to="/datakallor">Se dataköllor och licenser</Link>
      </p>
    </div>
  );
}
