import "../shared/styles/NotFoundPage.css";

export function NotFoundPage() {
  return (
    <section className="not-found" aria-labelledby="not-found-title">
      <div className="not-found__content">
        <span className="not-found__code">404</span>

        <h1 id="not-found-title">Sidan hittades inte</h1>

        <p>
          Sidan du försöker besöka finns inte. Kontrollera webbadressen eller
          välj en sida i menyn för att fortsätta.
        </p>
      </div>
    </section>
  );
}
