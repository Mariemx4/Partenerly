<p align="center">
  <img src="docs/assets/partnerly-logo.svg" alt="partnerly." width="260" />
</p>

<p align="center"><b>A partnership-management web application for brands, independent creators and agencies.</b><br/>
ASP.NET Core MVC · .NET 10 · Entity Framework Core · PostgreSQL 16</p>

<p align="center"><b><a href="docs/README.md">📚 Documentation index for evaluation</a></b> · <a href="docs/DEMO-GUIDE.md">Demo guide</a> · <a href="docs/diagrams/README.md">UML</a> · <a href="database/ERD.md">ERD</a></p>

![Partnerly landing page](docs/screenshots/01-landing.png)

## Introduction

Partnerly is a server-rendered ASP.NET Core MVC application that follows a brand–creator partnership from the first contact to the final payment. A brand publishes a campaign, a creator applies with concrete terms, both sides negotiate through numbered offer versions, and the accepted version becomes a shared collaboration with deliverables, content review, payment tracking and an audit trail. Agencies can act on behalf of their clients within limits that the client grants.

### Problem statement

Influencer and content partnerships are often arranged through direct messages, email threads and spreadsheets. In that setting it is hard to know which terms were finally agreed, who approved a piece of content, whether a deposit was paid, or what an agency was allowed to decide for its client. Partnerly keeps these steps in one place, records every agreed version and every decision, and checks on the server who may do what.

### Objectives

- Let brands publish campaigns and let creators discover and answer them.
- Make negotiation explicit: every offer and counteroffer is an immutable, numbered version, and only the latest version can be accepted, by the party that did not write it.
- Turn an accepted offer into a collaboration with tracked deliverables, content review and payment obligations.
- Support teams (roles and permissions per workspace) and agencies acting for clients under a mandate.
- Apply security by default: per-request permission checks, antiforgery, audit log, append-only history and tests for allowed and denied cases.

### Target users

| User | Uses Partnerly to… |
| --- | --- |
| **Brands** | publish campaigns, find creators, negotiate, review content, record payments |
| **Creators** | find opportunities, apply, negotiate, submit deliverables, confirm received payments |
| **Agencies** | manage client workspaces under a mandate, prepare offers for client approval, track agency fees |
| **Platform staff** | moderate reports and disputes, verify workspaces, suspend accounts, read the audit log |

## Screenshots

Real screenshots of the application running locally with fictional Development data. More views, including mobile, are in the [screenshot gallery](docs/screenshots/README.md).

| Brand dashboard | Creator dashboard |
| --- | --- |
| ![Brand dashboard](docs/screenshots/03-brand-dashboard.png) | ![Creator dashboard](docs/screenshots/04-creator-dashboard.png) |
| **Negotiation with version history** | **Deliverable tracking** |
| ![Proposal negotiation](docs/screenshots/07-proposal-negotiation.png) | ![Deliverables](docs/screenshots/10-deliverable-tracking.png) |
| **Agency workspace** | **Administration** |
| ![Agency dashboard](docs/screenshots/12-agency-dashboard.png) | ![Moderation](docs/screenshots/14-admin-moderation.png) |

## Implemented features

| Area | What is implemented |
| --- | --- |
| Accounts and teams | Registration with email confirmation, password recovery, versioned terms, data export, account deletion, several workspaces per user, predefined roles, email-bound team invitations |
| Discovery | Public profiles with categories, social accounts, portfolio and optional rates; directory search; saved profiles; reviewed verification badges |
| Campaigns | Drafts, publication, editing with concurrency control, closing |
| Negotiation | Applications and proposals, counteroffers as immutable versions, expiry, accept / decline / withdraw, messages |
| Collaboration | Agreement bound to the exact accepted version, deliverables, submissions with limited revision rounds, approve / request changes, publication links, self-reported results, private files scanned by ClamAV, meetings and calendar |
| Payments | Deposit and balance obligations, off-platform transfer reports, payee confirmation or rejection, disputes and staff resolution; amounts in TND with three decimals |
| Agencies | Versioned client mandates with client approval, delegated permissions, employee assignments, agency fees, cross-client reports and CSV export |
| Governance | TOTP two-factor sign-in for staff, moderation queue, verification, user and workspace suspension, append-only audit log browser |
| Notifications | In-app notifications filtered by the reader's current permissions; email delivery through an outbox |

Partnerly does **not** move money, process card payments, sign contracts electronically or read statistics from social networks. These are listed under [limitations](#limitations-and-future-improvements).

## Main business lifecycle

```mermaid
flowchart LR
    A[Brand publishes<br/>a campaign] --> B[Creator applies<br/>offer v1]
    B --> C{Other party}
    C -- counteroffer --> D[offer v2, v3 …<br/>immutable versions]
    D --> C
    C -- accepts latest version --> E[Collaboration<br/>+ agreement]
    C -- declines / withdraws --> X[Closed]
    E --> F[Deliverables:<br/>submit → review]
    E --> G[Payments:<br/>report → confirm]
    F --> H[Both parties confirm<br/>completion · reviews]
    G --> H
```

One accept creates, in a single database transaction, the collaboration (it keeps the proposal's id), the agreement pointing at the exact accepted version, the deliverables copied from the version's specifications, and the deposit and balance obligations.

## Technology stack

| Technology | Why it is used |
| --- | --- |
| **ASP.NET Core MVC, Razor (.NET 10)** | Server-rendered pages; one application, no separate SPA, so less client-side attack surface and global antiforgery protection |
| **ASP.NET Core Identity** | Password hashing, email confirmation, lockout and TOTP two-factor authentication without custom cryptography |
| **Entity Framework Core + Npgsql** | C# entities mapped to PostgreSQL; migrations version the schema and are the schema authority |
| **PostgreSQL 16** | Transactions, foreign keys, partial unique indexes, CHECK constraints and triggers protect the data even outside the application |
| **xUnit** | Domain, service (real PostgreSQL) and HTTP tests |
| **Docker Compose** | Reproducible local environment: database, Mailpit for email, ClamAV for uploads, the web app |

## Architecture

The solution is a **layered modular monolith**. MVC is the pattern of the web layer; business rules live below it.

![Software architecture](docs/diagrams/rendered/architecture.png)

- **Domain** — entities and pure rules (`Proposal.Accept`, `AgreementFactory`, `PaymentRules`); no dependency.
- **Application** — one service per area; every method receives an `ActorContext` (who acts, for which workspace, with which permissions), re-checks permissions and returns a typed `Result<T>`.
- **Infrastructure** — `PartnerlyDbContext` (EF Core + Identity), migrations, Development seed, file storage, virus scanner.
- **Web** — controllers, Razor views, security middleware; each action calls one service method.

A complete request trace (browser → routing → controller → service → domain → EF Core → PostgreSQL → browser) is in the [technical guide](docs/TECHNICAL-GUIDE.md#11-one-complete-request-end-to-end-accepting-an-offer).

## Project structure

```
Partenerly/
├── src/
│   ├── Partnerly.Domain/          entities and business rules
│   ├── Partnerly.Application/     use-case services, ActorContext, Result<T>
│   ├── Partnerly.Infrastructure/  PartnerlyDbContext, Migrations/, seed loader, file storage
│   └── Partnerly.Web/             Program.cs, Controllers/, Views/, Security/, wwwroot/
├── tests/                         Domain, Application (PostgreSQL) and Web (HTTP) test projects
├── database/                      seed data, generated schema.sql, ERD explanation
├── docs/                          guides, diagrams, screenshots, security, planned model
├── compose.yaml                   local stack (db, mail, clamav, migrate, web)
└── compose.prod.yaml              production-shaped stack
```

## Documentation

Start with the **[documentation index](docs/README.md)**, which groups every document by evaluation topic and gives a suggested reading order.

| Document | Content |
| --- | --- |
| [docs/TECHNICAL-GUIDE.md](docs/TECHNICAL-GUIDE.md) | How the code works, layer by layer, with one request traced end to end |
| [docs/DEMO-GUIDE.md](docs/DEMO-GUIDE.md) | Launch, demo accounts, live demonstration sequence, verified SQL queries |
| [docs/diagrams/README.md](docs/diagrams/README.md) | **Implementation-aligned UML**: use cases, class diagrams, architecture, sequence diagrams |
| [database/ERD.md](database/ERD.md) | **ERD** generated from the EF Core model, keys, constraints, C# → PostgreSQL mapping |
| [docs/screenshots/README.md](docs/screenshots/README.md) | Screenshot gallery |
| [docs/architecture.md](docs/architecture.md) | Detailed implemented architecture, milestone by milestone |
| [docs/security.md](docs/security.md) | Threat model, security controls, pre-launch checklist |
| [docs/OPERATIONS.md](docs/OPERATIONS.md) | Local development, staff access, build and publish, production deployment, troubleshooting |
| [database/README.md](database/README.md) | Migrations workflow and Development fixtures |
| [docs/architecture/README.md](docs/architecture/README.md) | **Conceptual** (planning) UML and relational model — broader than the implementation |

## Installation

### Prerequisites

- Git
- Docker Desktop with Linux containers (or Docker Engine with the Compose plugin)
- For development and tests only: .NET 10 SDK (see [global.json](global.json))

### Quick start

```sh
git clone https://github.com/Mariemx4/Partenerly.git
cd Partenerly
docker compose up --build -d
```

| Service | Address |
| --- | --- |
| Application | <http://localhost:5080> |
| Mailpit (local email inbox) | <http://localhost:8025> |
| PostgreSQL | `127.0.0.1:5434`, database and user `partnerly`, password `local-partnerly` (local only) |

The first start migrates the database and loads fictional fixtures. Check progress with `docker compose ps` and `docker compose logs -f web`; stop with `docker compose down` (data stays in Docker volumes). To run the app with `dotnet run` on a separate, clean database, see [DEMO-GUIDE.md](docs/DEMO-GUIDE.md#1-launch); for other setups see [OPERATIONS.md](docs/OPERATIONS.md).

## Development demonstration accounts

Local Development only. Password for every account: **`PartnerlyLocal!26`**. The sign-in page also offers one-click **Brand**, **Creator**, **Agency** and **Admin** demo buttons.

| Account | Email | Role in the demo |
| --- | --- | --- |
| Maison Bloom (brand) | `maison@partnerly.example` | Campaign owner with a collaboration in progress |
| Atelier Sable (brand) | `kiln@partnerly.example` | Campaign owner for the negotiation demo |
| Lina Studio (creator) | `lina@partnerly.example` | Applies, negotiates, submits deliverables |
| Ons Visuals (creator) | `ons@partnerly.example` | Creator represented by an agency |
| Grain Collective (agency) | `grain@partnerly.example` | Agency with client mandates |
| Platform administrator | `admin@partnerly.example` | Moderation, governance, audit log |

## Recommended demonstration

1. Landing page, then sign in as **Brand** and show the dashboard.
2. As **Lina Studio**, apply to *From wheel to table*; as **Atelier Sable**, send a counteroffer.
3. As Lina Studio, accept version 2: the collaboration, deliverables and payment obligations appear.
4. Submit a deliverable, review it as the brand, report and confirm the deposit.
5. Show the **Agency** workspace and the **Admin** audit log; open the proposal as an unrelated account to show the 404.

Step-by-step instructions, the database tables involved and SQL queries to show the data: [docs/DEMO-GUIDE.md](docs/DEMO-GUIDE.md).

## Build and tests

```sh
docker compose up -d db mail clamav
dotnet build Partnerly.sln -c Release
dotnet test Partnerly.sln -c Release --no-build -m:1
```

The database tests create and drop their own temporary PostgreSQL databases on the Compose server (`-m:1` runs the test projects one after another).

**Verified on 9 December 2026** (Windows 11, .NET SDK 10.0.401, PostgreSQL 16 and ClamAV 1.4.7 in Docker, `PARTNERLY_REQUIRE_CLAMAV=1`): build succeeded with **0 warnings and 0 errors**; **440 tests passed, 0 failed** (Domain 24, Application 257, Web 159).

| Test project | Covers |
| --- | --- |
| `tests/Partnerly.Domain.Tests` | Proposal stage machine, invitation and role rules |
| `tests/Partnerly.Application.Tests` | Every service with allowed and denied cases, concurrency, append-only triggers, migration upgrades and downgrades |
| `tests/Partnerly.Web.Tests` | The real application over HTTP: authentication, MFA, CSRF, security headers, permissions, complete partnership, payment and agency flows |

## Limitations and future improvements

- **Payments are recorded, not processed.** There is no payment provider or checkout; parties report and confirm transfers made outside the platform.
- **No social network integration.** Follower counts and content results are self-reported.
- **No electronic signature.** The agreement is the immutable accepted offer version.
- **Email** is delivered to Mailpit locally; a production SMTP provider is not configured.
- **Production launch** still needs the open items of the [pre-launch checklist](docs/security.md#pre-launch-checklist-not-finished-in-v0): SMTP, scheduled off-site backups, final legal texts, monitoring and an external penetration test.
- **Plans and subscriptions** exist as data and entitlement checks, with internal Launch plans and enforcement off by default; there is no billing.
- Possible next steps: payment-provider integration, social API statistics, a documented public REST API beyond `GET /api/v1/workspaces/me`, and native mobile clients.

## Author and academic information

| | |
| --- | --- |
| Author | Mariem Abidi |
| Institution | Faculté des Sciences de Gabès |
| Program | Licence Génie Logiciel et Systèmes d'Information — LGLSI 3 |
| Module | ASP.NET |
| Academic year | 2026–2027 |

Seed images are Unsplash photographs, see [database/README.md](database/README.md#illustrative-photographs). All people, companies and data in the demonstration are fictional.
