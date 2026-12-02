
# Clarus

[English](#english) | [Svenska](#svenska)

---

# English

## Overview

Clarus is a weather forecast verification application developed as part of a workplace-based learning (LIA) project at Finansia.

The application automatically collects weather forecasts from multiple sources and compares them with observed weather data to evaluate forecast accuracy. The results are presented through a web interface, allowing users to compare weather sources across locations, weather parameters and forecast horizons.

## Features

- Automated collection of weather forecasts and observations.
- Preservation of original API responses and structured weather data.
- Evaluation of temperature, wind speed and precipitation.
- Forecast verification for horizons of 1–7 days.
- Accuracy scores and rankings of weather sources.
- Seven-day source recommendations based on historical rankings and actual forecast coverage.
- Historical accuracy charts.
- Detailed comparisons between forecasts and observations.
- Information about evaluation methodology and data sources.
- Logging, error handling and health checks.

## Tech Stack

| Area | Technologies |
|---|---|
| Backend | C#, .NET 10, ASP.NET Core Web API |
| Data collection | .NET Worker Service |
| Frontend | React, TypeScript, Vite |
| State and data fetching | TanStack Query |
| Routing | React Router |
| Styling | CSS |
| Database | MongoDB, MongoDB Atlas |
| Testing | xUnit |
| API documentation | Swagger / OpenAPI |
| Containerization | Docker |
| Web server | Nginx |
| Cloud platform | Microsoft Azure |
| Hosting | Azure Container Apps, Azure Container Apps Jobs |
| Container registry | Azure Container Registry |
| CI/CD | GitHub Actions |
| Version control | Git, GitHub |

## Architecture

Clarus separates data collection, business logic, persistence, API communication and presentation.

The Worker collects weather data from external APIs, stores it in MongoDB, and publishes evaluated results after complete observation collection. The Web API reads those results and provides them to the React frontend, with the previous calculation path available during the transition.

### Project Structure

```text
Clarus/
├── .github/
│   └── workflows/
│       ├── ci.yml
│       └── deploy.yml
├── backend/
│   ├── src/
│   │   ├── Application/
│   │   ├── Domain/
│   │   ├── Infrastructure/
│   │   ├── WebApi/
│   │   └── Worker/
│   └── tests/
│       ├── IntegrationTests/
│       └── UnitTests/
├── frontend/
├── docs/
├── Clarus.slnx
└── README.md
```

| Component | Responsibility |
|---|---|
| Domain | Core models and domain concepts |
| Application | Data collection and evaluation logic |
| Infrastructure | External API integrations and database persistence |
| WebApi | REST API and access to evaluation results |
| Worker | Scheduled data collection and publication of evaluation results |
| Frontend | Presentation and visualization of results |

### Data Storage

MongoDB stores original API responses, forecast snapshots and weather observations.

Original responses are preserved separately from structured weather data, allowing the evaluation methodology to be adjusted without losing the original data.

After complete observation collection, the Worker saves comparisons and rolling 30-day accuracy results for all seven forecast horizons. A publication marker makes each completed result set available to the Web API. Historical results can be rebuilt from existing MongoDB data with a manual backfill run, without calling weather APIs or changing the original data. When a requested result has not been published, the API logs a warning and uses the previous calculation path. Set `Evaluation:UsePrecomputedResults=false` in the Web API configuration to use that path explicitly.

### Daily forecast recommendations

`GET /api/forecasts/daily?location=Malm%C3%B6` reads the latest stored forecast from each of the three sources and returns seven future Swedish calendar days. Daily values are calculated when the endpoint is called, without contacting weather providers or storing the results. Temperature and wind are calculated as time-weighted daily means, while precipitation is summed from complete, nonoverlapping intervals. The response reports both forecast coverage and whether a reliable daily value can be calculated. The overview shows the first five days and combines the forecasts with historical scores from `/api/rankings/all`. A recommendation is shown when all three sources have sufficient coverage and a historical score is available for the forecast horizon.

## Data Sources

| Source | Data type | Provider |
|---|---|---|
| SMHI SNOW | Forecasts | [SMHI](https://www.smhi.se/) |
| MET Norway | Forecasts | [MET Norway](https://www.met.no/) |
| DWD ICON | Forecasts | [DWD](https://www.dwd.de/) via [Open-Meteo](https://open-meteo.com/) |
| SMHI Observations | Observations | [SMHI](https://www.smhi.se/) |

### Supported Locations

| Location | Observation station | Station ID |
|---|---|---|
| Malmö | Malmö A | 52350 |
| Helsingborg | Helsingborg A | 62040 |

Observed weather data from SMHI is used as the reference for forecast verification.

### Data Attribution

Weather data is provided by external sources and is subject to their respective licenses and terms of use.

- [SMHI – Terms of Use](https://www.smhi.se/data/om-smhis-data/villkor-for-anvandning)
- [MET Norway – Terms of Service](https://api.met.no/doc/TermsOfService)
- [Open-Meteo – Terms of Use](https://open-meteo.com/en/terms)

Accuracy scores are calculated independently by Clarus and do not represent official evaluations by the data providers.

## Evaluation Method

Forecasts are evaluated against observations for the same location, weather parameter, time or time interval and forecast horizon.

Only matching data available for all three forecast sources is included to ensure comparable evaluation results.

The evaluation uses Mean Absolute Error (MAE), Hit Rate and, for precipitation occurrence, Balanced Accuracy and False Alarm Ratio.

### Accuracy Tolerances

| Parameter | Tolerance |
|---|---|
| Temperature | ±2 °C |
| Wind speed | ±2 m/s |
| Precipitation amount | ±0.5 mm per hour |

Accuracy scores range from 0 to 10.

Temperature and wind scores are based on their respective hit rates. The precipitation score combines precipitation amount accuracy and Balanced Accuracy with equal weighting.

The overall score is the average of the three parameter scores.

The evaluation uses a rolling period of 30 completed weather days. At least 24 valid comparisons per parameter are required to calculate a score. Precipitation scoring also requires observations of both wet and dry conditions.

An overall score is calculated only when all three parameter scores are available.

## Getting Started

### Prerequisites

- .NET 10 SDK
- Node.js 22.22.0 or later
- npm
- MongoDB instance
- Git

Docker is required for container-based execution but is not required when running the application locally using .NET and npm.

### Configuration

Configure sensitive backend settings using .NET User Secrets for local development.

| Configuration key | Project |
|---|---|
| `MongoDb:ConnectionString` | WebApi, Worker |
| `MongoDb:DatabaseName` | WebApi, Worker |
| `MetNorway:UserAgent` | Worker |

The MET Norway User-Agent must identify the application and include valid contact information.

Weather locations, observation stations, collection schedules and allowed frontend origins are configured in the respective `appsettings.json` files.

Sensitive configuration values must not be committed to version control.

Set the local secrets for each project, replacing the placeholders with your own values:

```bash
dotnet user-secrets set "MongoDb:ConnectionString" "<your-connection-string>" --project backend/src/WebApi
dotnet user-secrets set "MongoDb:DatabaseName" "<your-database-name>" --project backend/src/WebApi
dotnet user-secrets set "MongoDb:ConnectionString" "<your-connection-string>" --project backend/src/Worker
dotnet user-secrets set "MongoDb:DatabaseName" "<your-database-name>" --project backend/src/Worker
dotnet user-secrets set "MetNorway:UserAgent" "<your-app-name> <your-contact-email>" --project backend/src/Worker
```

### Run the Web API

From the project root:

```bash
dotnet run --project backend/src/WebApi
```

- API: http://localhost:5242
- Swagger (development mode only): http://localhost:5242/swagger

### Run the Worker

From the project root, in a separate terminal:

```bash
dotnet run --project backend/src/Worker
```

The default local collection schedules are:

| Collection | Schedule |
|---|---|
| Forecasts | Daily at 06:30, Europe/Stockholm |
| Observations | Daily at 08:00 UTC |

The Worker also supports individual collection runs.

Collect forecasts:

```bash
dotnet run --project backend/src/Worker -- --run-once true --WeatherDataCollection:Job forecasts
```

Collect observations:

```bash
dotnet run --project backend/src/Worker -- --run-once true --WeatherDataCollection:Job observations
```

Historical backfill is a separate manual run using `WeatherDataCollection:Job=backfill`, `run-once=true`, `Backfill:FirstDate` and `Backfill:LastDate` (`yyyy-MM-dd`). `Backfill:Locations` optionally selects configured locations by comma-separated name. Verify the selected database before running it; production backfill requires separate approval.

### Run the Frontend

From the project root, in a separate terminal:

```bash
cd frontend
npm ci
npm run dev
```

The frontend is available at http://localhost:5173.

The default API address is `http://localhost:5242` and can be changed using the `VITE_API_BASE_URL` environment variable.

The allowed frontend origins are configured through `Frontend:AllowedOrigins` in the Web API configuration.

## Testing

The backend includes unit and integration tests covering data collection, weather API integrations, persistence, forecast evaluation and REST endpoints.

Run the following commands from the project root.

### Backend

```bash
dotnet build Clarus.slnx
dotnet test backend/tests/UnitTests
dotnet test backend/tests/IntegrationTests
```

Integration tests require the following configuration in the IntegrationTests project's User Secrets:

- `MongoDb:ConnectionString`
- `MongoDb:DatabaseName`
- `MongoDb:TestDatabaseName`
- `MetNorway:UserAgent`

Set the integration test secrets with a separate test database:

```bash
dotnet user-secrets set "MongoDb:ConnectionString" "<your-connection-string>" --project backend/tests/IntegrationTests
dotnet user-secrets set "MongoDb:DatabaseName" "<your-database-name>" --project backend/tests/IntegrationTests
dotnet user-secrets set "MongoDb:TestDatabaseName" "clarus_test" --project backend/tests/IntegrationTests
dotnet user-secrets set "MetNorway:UserAgent" "<your-app-name> <your-contact-email>" --project backend/tests/IntegrationTests
```

Tests that write to MongoDB use the dedicated `clarus_test` database. This database must be separate from the application's database.

Some integration tests require access to external weather APIs. Historical forecast evaluation is verified using controlled test data.

### Frontend

```bash
cd frontend
npm ci
npm run build
npm run lint
```

### Automated Testing

GitHub Actions runs backend builds, unit tests, selected integration tests, frontend builds and linting.

Integration tests in CI use an isolated MongoDB instance, separate from the production database.

Live integration tests against external weather APIs can be enabled manually through the CI workflow using the `run_live_tests` option.

## Deployment

Clarus is deployed to Microsoft Azure in the Sweden Central region.

The application is available at [Clarus](https://clarus-frontend.thankfulcoast-2d9bb9ad.swedencentral.azurecontainerapps.io).

The Web API and frontend run as Docker containers in Azure Container Apps. The frontend is served by Nginx.

Forecast and observation collection run as separate scheduled Azure Container Apps Jobs using a shared Worker image.

Docker images are stored in Azure Container Registry, and MongoDB Atlas is used as the production database.

Production configuration and sensitive values are managed outside the repository.

### CI/CD

Continuous integration and continuous deployment are managed through GitHub Actions.

| Workflow | Responsibility |
|---|---|
| [CI](.github/workflows/ci.yml) | Automated builds, testing and linting |
| [Deploy](.github/workflows/deploy.yml) | Docker image builds, publishing and deployment to Azure |

CI runs on pushes to branches other than `main`, pull requests targeting `main`, and manual execution.

Changes affecting the application on `main` trigger deployment after successful CI checks. Deployment can also be triggered manually from `main`.

GitHub Actions authenticates with Azure using OpenID Connect (OIDC).

The deployment workflow uses versioned Docker images, automated resource verification and health checks. If resource updates or verification fail, the workflow attempts to restore the previous images.

## Scope and limitations

- The current implementation covers Malmö and Helsingborg.
- Three forecast sources are evaluated.
- Forecast horizons are limited to 1–7 days.
- Evaluation is limited to temperature, wind speed and precipitation.
- Accuracy scores depend on the availability and quality of historical data.
- Geographical differences between forecast points and observation stations may affect the results.
- Forecast sources may use related weather models and are therefore not necessarily independent.

---

# Svenska

## Översikt

Clarus är en applikation för utvärdering av väderprognoser, utvecklad som en del av ett LIA-projekt hos Finansia.

Applikationen samlar automatiskt in väderprognoser från flera källor och jämför dem med observerade väderdata för att utvärdera prognosernas träffsäkerhet. Resultaten presenteras genom ett webbgränssnitt där användaren kan jämföra väderkällor utifrån ort, väderparameter och prognoshorisont.

## Funktioner

- Automatisk insamling av väderprognoser och observationer.
- Bevarande av ursprungliga API-svar och strukturerade väderdata.
- Utvärdering av temperatur, vindhastighet och nederbörd.
- Utvärdering av prognoshorisonter på 1–7 dagar.
- Träffsäkerhetsbetyg och ranking av väderkällor.
- Rekommendationer för sju kommande dagar utifrån historisk ranking och faktisk prognostäckning.
- Diagram över historisk träffsäkerhet.
- Detaljerade jämförelser mellan prognoser och observationer.
- Information om utvärderingsmetod och datakällor.
- Loggning, felhantering och hälsokontroller.

## Teknikstack

| Område | Tekniker |
|---|---|
| Backend | C#, .NET 10, ASP.NET Core Web API |
| Datainsamling | .NET Worker Service |
| Frontend | React, TypeScript, Vite |
| Tillståndshantering och datahämtning | TanStack Query |
| Navigering | React Router |
| Styling | CSS |
| Databas | MongoDB, MongoDB Atlas |
| Testning | xUnit |
| API-dokumentation | Swagger / OpenAPI |
| Containerisering | Docker |
| Webbserver | Nginx |
| Molnplattform | Microsoft Azure |
| Hosting | Azure Container Apps, Azure Container Apps Jobs |
| Containerregister | Azure Container Registry |
| CI/CD | GitHub Actions |
| Versionshantering | Git, GitHub |

## Arkitektur

Clarus separerar datainsamling, affärslogik, datalagring, API-kommunikation och presentation.

Workern samlar in väderdata från externa API:er, lagrar dem i MongoDB och publicerar utvärderingsresultat efter komplett observationsinsamling. Web API läser dessa resultat och tillhandahåller dem till React-frontenden, med den tidigare beräkningsvägen kvar under övergången.

### Projektstruktur

```text
Clarus/
├── .github/
│   └── workflows/
│       ├── ci.yml
│       └── deploy.yml
├── backend/
│   ├── src/
│   │   ├── Application/
│   │   ├── Domain/
│   │   ├── Infrastructure/
│   │   ├── WebApi/
│   │   └── Worker/
│   └── tests/
│       ├── IntegrationTests/
│       └── UnitTests/
├── frontend/
├── docs/
├── Clarus.slnx
└── README.md
```

| Komponent | Ansvar |
|---|---|
| Domain | Centrala modeller och domänbegrepp |
| Application | Datainsamling och utvärderingslogik |
| Infrastructure | Externa API-integrationer och datalagring |
| WebApi | REST API och tillgång till utvärderingsresultat |
| Worker | Schemalagd datainsamling och publicering av utvärderingsresultat |
| Frontend | Presentation och visualisering av resultat |

### Datalagring

MongoDB lagrar ursprungliga API-svar, prognosögonblicksbilder och väderobservationer.

Ursprungliga svar bevaras separat från strukturerade väderdata, vilket gör det möjligt att ändra utvärderingsmetoden utan att förlora ursprungliga data.

Efter en komplett observationsinsamling sparar Workern jämförelser och rullande 30-dagarsbetyg för alla sju prognoshorisonter. En publiceringsmarkör gör varje färdigt resultat tillgängligt för Web API. Historiska resultat kan räknas om från befintliga MongoDB-data genom en manuell backfill, utan nya väder-API-anrop eller ändringar av rådata. Om ett efterfrågat resultat ännu inte har publicerats loggar API:t en varning och använder den tidigare beräkningsvägen. Sätt `Evaluation:UsePrecomputedResults=false` i Web API:s konfiguration för att välja den vägen uttryckligen.

### Dygnsprognoser och rekommendationer

`GET /api/forecasts/daily?location=Malm%C3%B6` läser den senaste sparade prognosen från var och en av de tre källorna och returnerar sju framtida svenska kalenderdygn. Dygnsvärden beräknas vid anropet utan att väderleverantörerna kontaktas eller resultaten sparas. Temperatur och vind beräknas som tidsvägda dygnsmedelvärden, medan nederbörd summeras från fullständiga intervall utan överlapp. Svaret anger både prognostäckning och om ett tillförlitligt dygnsvärde kan beräknas. Översikten visar de fem första dygnen och kombinerar prognoserna med historiska betyg från `/api/rankings/all`. En rekommendation visas när alla tre källor har tillräcklig täckning och ett historiskt betyg finns för prognoshorisonten.

## Datakällor

| Källa | Datatyp | Leverantör |
|---|---|---|
| SMHI SNOW | Prognoser | [SMHI](https://www.smhi.se/) |
| MET Norway | Prognoser | [MET Norway](https://www.met.no/) |
| DWD ICON | Prognoser | [DWD](https://www.dwd.de/) via [Open-Meteo](https://open-meteo.com/) |
| SMHI Observationer | Observationer | [SMHI](https://www.smhi.se/) |

### Orter som stöds

| Ort | Observationsstation | Stations-ID |
|---|---|---|
| Malmö | Malmö A | 52350 |
| Helsingborg | Helsingborg A | 62040 |

Observerade väderdata från SMHI används som referens vid utvärdering av prognoser.

### Källhänvisningar

Väderdata tillhandahålls av externa källor och omfattas av respektive leverantörs licenser och användarvillkor.

- [SMHI – Användarvillkor](https://www.smhi.se/data/om-smhis-data/villkor-for-anvandning)
- [MET Norway – Användarvillkor](https://api.met.no/doc/TermsOfService)
- [Open-Meteo – Användarvillkor](https://open-meteo.com/en/terms)

Träffsäkerhetsbetygen beräknas självständigt av Clarus och representerar inte officiella utvärderingar från dataleverantörerna.

## Utvärderingsmetod

Prognoser utvärderas mot observationer för samma ort, väderparameter, tidpunkt eller tidsintervall och prognoshorisont.

Endast matchande data som är tillgängliga för samtliga tre prognoskällor inkluderas för att säkerställa jämförbara utvärderingsresultat.

Utvärderingen använder medelabsolutfel (MAE), träffandel (Hit Rate) samt balanserad träffsäkerhet (Balanced Accuracy) och falsklarmsandel (False Alarm Ratio) för förekomst av nederbörd.

### Träfftoleranser

| Parameter | Tolerans |
|---|---|
| Temperatur | ±2 °C |
| Vindhastighet | ±2 m/s |
| Nederbördsmängd | ±0,5 mm per timme |

Träffsäkerhetsbetygen beräknas på en skala från 0 till 10.

Temperatur- och vindbetygen baseras på respektive träffandel. Nederbördsbetyget kombinerar mängdträffsäkerhet och balanserad träffsäkerhet med lika viktning.

Totalbetyget är medelvärdet av de tre parameterbetygen.

Utvärderingen använder en rullande period på 30 avslutade väderdagar. Minst 24 giltiga jämförelser per parameter krävs för att beräkna ett betyg. Nederbördsbetyget kräver även observationer av både nederbörd och uppehåll.

Totalbetyget beräknas endast när samtliga tre parameterbetyg är tillgängliga.

## Kom igång

### Förutsättningar

- .NET 10 SDK
- Node.js 22.22.0 eller senare
- npm
- MongoDB-instans
- Git

Docker krävs vid containerbaserad körning men behövs inte när applikationen körs lokalt med .NET och npm.

### Konfiguration

Konfigurera känsliga backendinställningar med .NET User Secrets för lokal utveckling.

| Konfigurationsnyckel | Projekt |
|---|---|
| `MongoDb:ConnectionString` | WebApi, Worker |
| `MongoDb:DatabaseName` | WebApi, Worker |
| `MetNorway:UserAgent` | Worker |

MET Norways User-Agent måste identifiera applikationen och innehålla giltiga kontaktuppgifter.

Väderorter, observationsstationer, insamlingsscheman och tillåtna frontendadresser konfigureras i respektive `appsettings.json`-fil.

Känsliga konfigurationsvärden får inte läggas in i versionshanteringen.

Ange lokala hemligheter för varje projekt och ersätt platshållarna med egna värden:

```bash
dotnet user-secrets set "MongoDb:ConnectionString" "<din-anslutningssträng>" --project backend/src/WebApi
dotnet user-secrets set "MongoDb:DatabaseName" "<ditt-databasnamn>" --project backend/src/WebApi
dotnet user-secrets set "MongoDb:ConnectionString" "<din-anslutningssträng>" --project backend/src/Worker
dotnet user-secrets set "MongoDb:DatabaseName" "<ditt-databasnamn>" --project backend/src/Worker
dotnet user-secrets set "MetNorway:UserAgent" "<ditt-appnamn> <din-kontaktadress>" --project backend/src/Worker
```

### Starta Web API

Från projektets rot:

```bash
dotnet run --project backend/src/WebApi
```

- API: http://localhost:5242
- Swagger (endast i utvecklingsläge): http://localhost:5242/swagger

### Starta Worker

Från projektets rot, i en separat terminal:

```bash
dotnet run --project backend/src/Worker
```

Insamlingens lokala standardscheman är:

| Insamling | Schema |
|---|---|
| Prognoser | Dagligen kl. 06:30, Europe/Stockholm |
| Observationer | Dagligen kl. 08:00 UTC |

Workern stödjer även enskilda insamlingskörningar.

Samla in prognoser:

```bash
dotnet run --project backend/src/Worker -- --run-once true --WeatherDataCollection:Job forecasts
```

Samla in observationer:

```bash
dotnet run --project backend/src/Worker -- --run-once true --WeatherDataCollection:Job observations
```

Historisk backfill körs separat och manuellt med `WeatherDataCollection:Job=backfill`, `run-once=true`, `Backfill:FirstDate` och `Backfill:LastDate` (`yyyy-MM-dd`). `Backfill:Locations` kan välja konfigurerade orter med kommaseparerade namn. Kontrollera vald databas före körning; backfill mot produktion kräver separat godkännande.

### Starta frontend

Från projektets rot, i en separat terminal:

```bash
cd frontend
npm ci
npm run dev
```

Frontend är tillgänglig på http://localhost:5173.

API:ets standardadress är `http://localhost:5242` och kan ändras med miljövariabeln `VITE_API_BASE_URL`.

Tillåtna frontendadresser konfigureras genom `Frontend:AllowedOrigins` i Web API:s konfiguration.

## Testning

Backend innehåller enhets- och integrationstester som omfattar datainsamling, väder-API-integrationer, datalagring, prognosutvärdering och REST-endpoints.

Kör följande kommandon från projektets rot.

### Backend

```bash
dotnet build Clarus.slnx
dotnet test backend/tests/UnitTests
dotnet test backend/tests/IntegrationTests
```

Integrationstesterna kräver följande konfiguration i IntegrationTests-projektets User Secrets:

- `MongoDb:ConnectionString`
- `MongoDb:DatabaseName`
- `MongoDb:TestDatabaseName`
- `MetNorway:UserAgent`

Ange hemligheterna för integrationstesterna med en separat testdatabas:

```bash
dotnet user-secrets set "MongoDb:ConnectionString" "<din-anslutningssträng>" --project backend/tests/IntegrationTests
dotnet user-secrets set "MongoDb:DatabaseName" "<ditt-databasnamn>" --project backend/tests/IntegrationTests
dotnet user-secrets set "MongoDb:TestDatabaseName" "clarus_test" --project backend/tests/IntegrationTests
dotnet user-secrets set "MetNorway:UserAgent" "<ditt-appnamn> <din-kontaktadress>" --project backend/tests/IntegrationTests
```

Tester som skriver till MongoDB använder den dedikerade testdatabasen `clarus_test`. Denna databas måste vara separat från applikationens databas.

Vissa integrationstester kräver tillgång till externa väder-API:er. Historisk prognosutvärdering verifieras med kontrollerade testdata.

### Frontend

```bash
cd frontend
npm ci
npm run build
npm run lint
```

### Automatiserad testning

GitHub Actions kör backendbyggen, enhetstester, utvalda integrationstester, frontendbyggen och linting.

Integrationstester i CI använder en isolerad MongoDB-instans, separat från produktionsdatabasen.

Integrationstester mot externa väder-API:er kan aktiveras manuellt genom CI-arbetsflödet med alternativet `run_live_tests`.

## Driftsättning

Clarus är driftsatt i Microsoft Azure i regionen Sweden Central.

Applikationen är tillgänglig på [Clarus](https://clarus-frontend.thankfulcoast-2d9bb9ad.swedencentral.azurecontainerapps.io).

Web API och frontend körs som Docker-containrar i Azure Container Apps. Frontenden tillhandahålls genom Nginx.

Prognos- och observationsinsamlingen körs som separata schemalagda Azure Container Apps Jobs med en gemensam Worker-image.

Docker-images lagras i Azure Container Registry och MongoDB Atlas används som produktionsdatabas.

Produktionskonfiguration och känsliga värden hanteras utanför repot.

### CI/CD

Kontinuerlig integration och kontinuerlig driftsättning hanteras genom GitHub Actions.

| Arbetsflöde | Ansvar |
|---|---|
| [CI](.github/workflows/ci.yml) | Automatiserade byggen, tester och linting |
| [Deploy](.github/workflows/deploy.yml) | Byggning och publicering av Docker-images samt driftsättning i Azure |

CI körs vid push till andra brancher än `main`, pull requests mot `main` och manuell körning.

Ändringar som påverkar applikationen på `main` startar driftsättning efter godkända CI-kontroller. Driftsättningen kan även startas manuellt från `main`.

GitHub Actions autentiserar mot Azure genom OpenID Connect (OIDC).

Driftsättningsarbetsflödet använder versionshanterade Docker-images, automatiserad resursverifiering och hälsokontroller. Om resursuppdateringar eller verifiering misslyckas försöker arbetsflödet återställa tidigare images.

## Omfattning och begränsningar

- Den aktuella implementationen omfattar Malmö och Helsingborg.
- Tre prognoskällor utvärderas.
- Prognoshorisonterna är begränsade till 1–7 dagar.
- Utvärderingen är begränsad till temperatur, vindhastighet och nederbörd.
- Träffsäkerhetsbetygen är beroende av tillgången till och kvaliteten på historiska data.
- Geografiska skillnader mellan prognospunkter och observationsstationer kan påverka resultaten.
- Prognoskällorna kan använda besläktade vädermodeller och är därför inte nödvändigtvis oberoende av varandra.
