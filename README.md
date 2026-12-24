<a id="readme-top"></a>

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/banner-dark.svg">
  <img src="docs/assets/banner-light.svg" alt="CrabShare — Fund it. Farm it. Trace it. Settle it." width="100%">
</picture>

**English** · [Tiếng Việt](README.vi.md)

**The operating system for transparent crab farming — capital, crabs and cash in one auditable flow.**

[![CI](https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml/badge.svg?branch=develop)](https://github.com/thienhoibai/crabshare/actions/workflows/ci.yml)
[![Deploy web](https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml/badge.svg?branch=main)](https://github.com/thienhoibai/crabshare/actions/workflows/deploy-web.yml)
[![Demo](https://img.shields.io/badge/demo-live-F58D54?style=flat-square)](https://crabshare.vercel.app)

[**Live demo**](https://crabshare.vercel.app) ·
[**Digital twin**](https://crabshare-twin.vercel.app/) ·
[**Docs**](docs/README.md) ·
[**Report a bug**](https://github.com/thienhoibai/crabshare/issues)

</div>

<br>

Crab farming runs on trust that nobody can verify. CrabShare makes every cost, every crab and every đồng traceable. Everything is organised around a **CommercialBatch** that connects suppliers, farmers, investors and B2B buyers (restaurants, wholesalers, central kitchens). In the RAS model (*Recirculating Aquaculture System*) each crab lives in its own box and carries its own identity from intake to delivery.

<img src="docs/assets/screenshots/landing.jpg" alt="CrabShare landing page" width="100%">

## The story of a batch

*Follow one batch from an idea to the last payout.*

### 1 · The plan
*Operator · Admin*

A farmer proposes a batch: the crab source, a **Standard Cost** that includes a mortality reserve, a floor price, a fee tier tied to survival rate, and disbursement milestones. An admin reviews and locks it. **Costs are fixed before a single đồng is raised.**

### 2 · The raise
*Investors*

Verified investors (eKYC or an organisation check) pledge an amount or a share. A slot is held for 30 minutes while they pay by VietQR and sign the contract in sequence. **Capital only counts when both the money and the signatures are in**; anything missing at the deadline is refunded.

<details>
<summary>See it — investor portfolio</summary>
<br>
<img src="docs/assets/screenshots/investor-portfolio.png" alt="Investor portfolio" width="100%">
</details>

### 3 · The arrival
*Supplier · QC*

Supply lots arrive with their origin and harvest date. A randomly assigned, conflict-free QC inspector checks every crab; each accepted crab gets an internal tag and its own box. **One crab, one box, one identity.**

### 4 · The growing
*Operator · Devices*

Daily care logs, per-box events, timestamped and hashed evidence photos, rail-camera captures and water sensors (temperature, pH, salinity). Anomalies raise alerts, and mid-cycle disbursements need a QC farm-visit report. **Investors watch the batch, not a pitch deck.**

<details>
<summary>See it — operator batch workspace</summary>
<br>
<img src="docs/assets/screenshots/operator-batch.png" alt="Operator batch workspace" width="100%">
</details>

### 5 · The grading
*GradeAI · QC*

At the measuring station a crab is weighed and photographed under white and red light. The model measures the carapace and proposes a size and grade; the QC inspector makes the final call. See [`docs/iot.md`](docs/iot.md). **Machines measure, humans decide.**

### 6 · The sale
*B2B buyers*

Buyers pre-order by specification and minimum grade, pay a deposit and receive deliveries in tranches. Each tranche is weighed, accepted and invoiced, or disputed. **Revenue is what buyers actually paid; nothing is self-reported.**

### 7 · The settlement
*Admin · Everyone*

Revenue pool = collected revenue − platform fee − deductible cost. The farmer earns by survival tier, investors share the rest pro rata, and losses are capped at each investor's capital. Investors get 7 days to review before payouts, and the batch closes when every payout succeeds ([BR-188–BR-199](docs/reference/business-rules-v1.5.md)). **Every split is reproducible to the đồng.**

*And at any time, a public trace page shows where a crab came from, without exposing anyone's personal data.*

```mermaid
sequenceDiagram
    autonumber
    participant O as Operator
    participant A as Admin
    participant I as Investor
    participant Q as QC
    participant F as Farm devices
    participant B as Buyer
    participant P as Platform

    Note over O,A: 1 · Plan
    O->>A: Propose batch and Standard Cost
    A-->>O: Approve and lock
    Note over I,P: 2 · Raise
    I->>P: Pledge, pay VietQR, sign
    Note over Q,P: 3 · Arrival
    Q->>P: Intake check, tag each crab
    Note over F,P: 4 · Growing
    F->>P: Logs, photos, sensor data
    P->>A: Alerts
    Note over Q,P: 5 · Grading
    F->>P: Weight and photos
    Q->>P: Confirm grade
    Note over B,P: 6 · Sale
    B->>P: Pre-order, deposit, accept tranche
    Note over A,I: 7 · Settlement
    P->>I: Settlement statement
    A->>P: Approve payouts
    P-->>I: Payout
```

Batches come in three modes: **P** (investor partnership, the full lifecycle above), **T** (CrabShare trades on its own account) and **A** (agent: the supplier sells directly and CrabShare earns a commission).

## Principles

<table>
  <tr>
    <td width="33%"><strong>Locked before funded</strong><br>Standard Cost, floor price and milestones are approved and frozen before any money is raised.</td>
    <td width="33%"><strong>Real revenue only</strong><br>Settlement uses money collected from completed orders. Projected returns are never displayed.</td>
    <td width="33%"><strong>Traceable by default</strong><br>Every crab has a tag, a box and an evidence trail from intake to the buyer's table.</td>
  </tr>
</table>

## Try it

Open the [live demo](https://crabshare.vercel.app) and sign in with any seeded account. Password for all of them: `CrabShare@2026` (demo data only; please don't change it on the shared demo). The same accounts are seeded locally when `Seed__Enabled` is on in Development.

| Role | Email |
|---|---|
| Admin | `admin@crabshare.local` |
| Evidence reviewer | `reviewer@crabshare.local` |
| Operator | `operator@crabshare.local`, `staff@crabshare.local` |
| QC inspector | `qc1@crabshare.local`, `qc2@crabshare.local` |
| Investor | `investor1@crabshare.local` … `investor4@crabshare.local` |
| B2B customer | `customer@crabshare.local` |

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/assets/screenshots/investor-portfolio.png" alt="Investor portfolio"><br><sub><b>Investor</b> · portfolio of contributed batches</sub></td>
    <td width="50%"><img src="docs/assets/screenshots/operator-dashboard.png" alt="Operator dashboard"><br><sub><b>Operator</b> · daily dashboard, alerts and stages</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/assets/screenshots/admin-console.png" alt="Admin console"><br><sub><b>Admin</b> · approvals, alerts and money overview</sub></td>
    <td width="50%"><img src="docs/assets/screenshots/qc-grading.png" alt="QC grading review"><br><sub><b>QC inspector</b> · grade review with weight, carapace and C index</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/assets/screenshots/customer-orders.png" alt="Customer orders"><br><sub><b>B2B customer</b> · orders, deposits and delivery tranches</sub></td>
    <td width="50%" align="center"><img src="docs/assets/screenshots/mobile-landing.png" alt="Mobile landing page" width="45%"><br><sub><b>Mobile</b> · responsive web</sub></td>
  </tr>
</table>

## Under the hood

CrabShare is a monorepo with a single REST API shared by the web and mobile apps. The backend is a **modular monolith** split into vertical feature slices, the database is SQL-first with DbUp migrations, and money is computed by a pure, dependency-free **Settlement Engine**.

```mermaid
flowchart LR
    WEB["Web<br/>React · TypeScript"] --> API
    APP["Mobile<br/>Flutter"] --> API
    DEV["GradeAI and IoT<br/>devices"] -.->|Ingest API| API

    subgraph BACKEND["ASP.NET Core · .NET 10"]
        API["REST API<br/>JWT · Features"] --> ENGINE["Settlement Engine"]
        API --- JOBS["Background jobs"]
    end

    API --> DB[("SQL Server")]
    API --> FILES["Storage<br/>Local · Cloudinary"]
    API --> GW["Payment · e-sign · eKYC<br/>gateways"]
```

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![React 19](https://img.shields.io/badge/React-19-149ECA?style=flat-square&logo=react&logoColor=white)
![TypeScript 5.8](https://img.shields.io/badge/TypeScript-5.8-3178C6?style=flat-square&logo=typescript&logoColor=white)
![Vite 6](https://img.shields.io/badge/Vite-6-646CFF?style=flat-square&logo=vite&logoColor=white)
![Tailwind 4](https://img.shields.io/badge/Tailwind-4-06B6D4?style=flat-square&logo=tailwindcss&logoColor=white)
![Flutter 3.47](https://img.shields.io/badge/Flutter-3.47-02569B?style=flat-square&logo=flutter&logoColor=white)
![SQL Server 2022](https://img.shields.io/badge/SQL_Server-2022-CC2927?style=flat-square)
![Azure](https://img.shields.io/badge/Azure-App_Service-0078D4?style=flat-square)
![Vercel](https://img.shields.io/badge/Vercel-web-000000?style=flat-square&logo=vercel&logoColor=white)

> [!NOTE]
> In development, payments, e-signing and eKYC run through sandbox adapters (`FakePaymentGateway`, `FakeSigningService`, `FakeEkycProvider`). VNPAY sandbox setup is in [`docs/deploy.md`](docs/deploy.md).

### System architecture

<img src="docs/assets/architecture/crabshare-architecture.png" alt="CrabShare system architecture: web and mobile clients, ASP.NET Core API and Azure SQL on Microsoft Azure, external services, weighing station and rack inspection camera" width="100%">

### CI/CD and deployment

<img src="docs/assets/architecture/crabshare-cicd.png" alt="CrabShare CI/CD and deployment: GitHub Actions workflows for CI, web, API and mobile release" width="100%">

## Quick start

**Prerequisites:** .NET 10 SDK, Node.js 22, Flutter 3.47.7 (mobile only), and SQL Server (LocalDB on Windows, or Docker). Commands below use PowerShell.

```powershell
git clone https://github.com/thienhoibai/crabshare.git; cd crabshare
dotnet tool restore --tool-manifest backend/dotnet-tools.json
dotnet run --project backend/tools/CrabShare.DbMigrator                  # create DB + migrate
dotnet run --project backend/src/CrabShare.Api --launch-profile http     # API → http://localhost:5233/scalar
```

In a second terminal:

```powershell
cd web
npm ci
if (!(Test-Path .env.local)) { Copy-Item .env.example .env.local }
npm run dev                                                              # web → http://localhost:5173
```

In Development, with seeding on and an empty user table, the API creates demo data and the accounts listed in [Try it](#try-it). Health checks: `/api/health/live` and `/api/health/ready`.

<details>
<summary><strong>Mobile</strong></summary>

```powershell
cd mobile
flutter pub get
flutter run -d chrome --web-port 8080
# Android emulator (10.0.2.2 is the host machine)
flutter run -d emulator-5554 --dart-define=API_URL=http://10.0.2.2:5233 --dart-define=WEB_URL=http://10.0.2.2:5173
```

Camera, GPS, QR scanning and APK builds: [`docs/demo-app.md`](docs/demo-app.md).

</details>

<details>
<summary><strong>SQL Server on Docker instead of LocalDB</strong></summary>

```powershell
$env:MSSQL_SA_PASSWORD = '<strong-local-password>'
docker compose up -d sqlserver
# create the database once: IF DB_ID(N'CrabShareDev') IS NULL CREATE DATABASE [CrabShareDev];
$env:CRABSHARE_DB = "Server=localhost,1433;Database=CrabShareDev;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
$env:ConnectionStrings__Default = $env:CRABSHARE_DB
dotnet run --project backend/tools/CrabShare.DbMigrator
dotnet run --project backend/src/CrabShare.Api --launch-profile http
```

The migrator only creates the database automatically on LocalDB.

</details>

<details>
<summary><strong>Configuration</strong></summary>

| Scope | Key | Purpose |
|---|---|---|
| Migrator | `CRABSHARE_DB` | SQL connection string (overrides LocalDB) |
| API | `ConnectionStrings__Default` | SQL connection string |
| API | `Jwt__SigningKey` | JWT signing key, at least 32 characters |
| API | `Payments__WebhookSecret` | Payment webhook verification |
| API | `Cors__Origins__0` | Allowed client origin |
| API | `Storage__Provider`, `Storage__RootPath` | `Local` or `Cloudinary`, and file root |
| API | `Security__DataProtectionKeyPath` | Persistent data-protection keys |
| API | `Seed__Enabled`, `Trace__PublicBaseUrl` | Development seed and public trace URL |
| Web | `VITE_API_URL` | API base URL, read at build time |
| Mobile | `API_URL`, `WEB_URL` | Dart defines |

Keep secrets out of Git; `.env.example` is the template. Cloudinary: [`docs/cloudinary.md`](docs/cloudinary.md).

</details>

## Testing

```powershell
dotnet build backend/CrabShare.sln -c Release
dotnet test backend/CrabShare.sln -c Release --no-build --filter "Category!=Database"   # as on CI
dotnet test backend/CrabShare.sln --filter "Category=Database"                          # Windows LocalDB, not on CI
cd web; npm run build; npm run test:kyc                                                 # TypeScript build + full Playwright suite
cd mobile; flutter analyze; flutter test
```

CI ([`ci.yml`](.github/workflows/ci.yml)) runs on every pull request. The web app deploys to Vercel (`main` → production, `develop` → preview) and the API to Azure App Service; see [`docs/deploy.md`](docs/deploy.md).

<details>
<summary><strong>Repository layout</strong></summary>

```text
crabshare/
├── backend/
│   ├── src/CrabShare.Api/                 # REST API, feature slices, infrastructure
│   ├── src/CrabShare.SettlementEngine/    # pure settlement logic
│   ├── tests/                             # API, database and engine tests
│   └── tools/CrabShare.DbMigrator/        # SQL migration runner
├── web/                                   # React app
├── mobile/                                # Flutter app
├── database/                              # SQL migrations and references
├── ml/                                    # crab detection model
├── deploy/                                # containers, Caddy, smoke checks
├── tools/acceptance/                      # acceptance tooling
├── docs/                                  # architecture, conventions, business rules
└── .github/workflows/                     # CI, deploy and mobile release
```

</details>

## Documentation

- [Architecture](docs/architecture.md) · [Tech stack](docs/tech-stack.md) · [Feature map](docs/feature-map.md)
- [Business context](docs/business-context.md) · [Business rules BR-001–234](docs/reference/business-rules-v1.5.md)
- [IoT and GradeAI](docs/iot.md) · [Deployment](docs/deploy.md)
- [Backend](backend/README.md) · [Web](web/README.md) · [Mobile](mobile/README.md) · [Database](database/README.md) · [ML](ml/README.md)

## Contributing

1. Read the [code conventions](docs/conventions.md) and [Git workflow](docs/git-workflow.md).
2. Branch off `develop`: `feature/CS-<id>-<slug>`, `fix/*` or `docs/*`. Write [Conventional Commits](https://www.conventionalcommits.org) in English.
3. Open a PR to `develop` using the [PR template](.github/pull_request_template.md); it needs one review and a green CI. `main` carries stable releases.

## Team

<table align="center">
  <tr>
    <td align="center" width="25%">
      <a href="https://github.com/thienhoibai"><img src="https://github.com/thienhoibai.png?size=160" width="80" height="80" alt="Nguyễn Đạo Thiện"><br><strong>Nguyễn Đạo Thiện</strong></a><br>
      <sub>Funding · Payments · Settlement</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/zienk"><img src="https://github.com/zienk.png?size=160" width="80" height="80" alt="Nguyễn Ngọc Viên"><br><strong>Nguyễn Ngọc Viên</strong></a><br>
      <sub>Farm ops · Production · Traceability</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/hieunhann"><img src="https://github.com/hieunhann.png?size=160" width="80" height="80" alt="Tạ Hiểu Nhân"><br><strong>Tạ Hiểu Nhân</strong></a><br>
      <sub>Commerce · Orders · QA</sub>
    </td>
    <td align="center" width="25%">
      <a href="https://github.com/rakkiu"><img src="https://github.com/rakkiu.png?size=160" width="80" height="80" alt="Võ Tuấn Khôi"><br><strong>Võ Tuấn Khôi</strong></a><br>
      <sub>Identity · Evidence · Mobile · DevOps</sub>
    </td>
  </tr>
</table>

## License

© 2026 CrabShare. All rights reserved. This repository is not currently released under an open-source license.

<div align="center">
<sub>Built in Việt Nam 🦀</sub><br>
<a href="#readme-top">↑ Back to top</a>
</div>
