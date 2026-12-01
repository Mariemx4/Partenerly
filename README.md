# Partnerly

Partnerly is a partnership-management application for **brands, independent creators and agencies**. Discover partners, publish campaigns, negotiate versioned offers, manage delivery and track off-platform payments in one shared workspace.

Built with **ASP.NET Core MVC / Razor on .NET 10**, **ASP.NET Core Identity**, **EF Core** and **PostgreSQL 16**. The application is a modular monolith with Domain, Application, Infrastructure and Web layers.

**Current milestone: V4b — accounts and launch hardening.** The code is suitable for local evaluation and repository publication. Public production launch still requires the open items in the [security checklist](docs/security.md#pre-launch-checklist-not-finished-in-v0). Production configuration is included; it does not close those launch requirements by itself.

## Features

| Area | Available in V4b |
| --- | --- |
| Accounts and teams | Confirmed email, password recovery, versioned terms, own-data export, account deletion, multiple workspaces, predefined roles, email-bound team invitations and per-request access checks |
| Discovery | Public profiles, categories, social accounts, portfolio, optional rates, saved profiles and reviewed verification badges |
| Partnerships | Campaigns, proposals and counteroffers, immutable agreement versions, messages, deliverables, private uploads, review and publication records, completion and cancellation |
| Finance | Manual transfer reports, payee confirmation/rejection, proof files, payment and agency-fee disputes, staff escalation and reasoned resolutions; TND amounts with three decimal places |
| Agencies | Versioned client mandates, client approval, scoped permissions, employee assignments, separate agency fees, finances and reports |
| Governance | TOTP MFA and single-use recovery codes, password re-authentication, private reports/evidence, moderation queue, verification, independent user/workspace suspension and an audited staff log reader |
| Notifications | In-app partnership, mandate, fee, assignment and governance events, filtered against each reader's current permissions; email delivery with retries and category preferences |
| Plans | Plan versions, subscriptions and entitlement checks; Launch is unlimited and enforcement is disabled by default |

Partnerly does **not** move money or provide payment processing, paid checkout, e-signatures or live social analytics. Plan prices in the design documents are proposals. Email works locally through Mailpit. Private uploads are scanned by ClamAV and remain unavailable until clean; infected files are quarantined.

## Quick start with Docker

Install Git and Docker Desktop with Linux containers, or Docker Engine with the Compose plugin. The container build includes the .NET SDK; a host SDK is only needed for local development and tests.

```sh
git clone https://github.com/Mariemx4/Partenerly.git
cd Partenerly
docker compose up --build -d
```

| Service | Local address |
| --- | --- |
| Application | [http://localhost:5080](http://localhost:5080) |
| Mailpit inbox | [http://localhost:8025](http://localhost:8025) |
| PostgreSQL | `127.0.0.1:5434`, database/user `partnerly`, password `local-partnerly` |
| Development SMTP | `127.0.0.1:1025` |

The one-off `migrate` service applies migrations as the database owner and grants restricted access to `partnerly_app`. The web service runs as that runtime role and loads fictional Development fixtures. Use `docker compose ps` and `docker compose logs -f web` to check startup. After editing source, run `docker compose up --build -d` again.

Stop services with `docker compose down`. Database, uploaded files and data-protection keys persist in named volumes. Do not remove those volumes if you need to keep your data. The included credentials and demo accounts are for local Development only.

## Local development

Install a stable **.NET 10 SDK** compatible with [global.json](global.json). Visual Studio 2026 with the ASP.NET and web development workload is optional; the CLI works without Visual Studio.

```sh
docker compose up -d db mail
docker compose stop web
dotnet restore Partnerly.sln
dotnet run --project src/Partnerly.Web --launch-profile Partnerly
```

Host Development uses its local scanner configuration. For real ClamAV scanning, use Docker or set `Files:Scanner:Mode=clamav` and `Files:Scanner:Host=127.0.0.1` with the daemon running.

The `Partnerly` profile opens port 5080 and uses the same database as the local Docker web app. In Visual Studio, select `Partnerly.Web` as the startup project and use that profile with F5.

### Isolated V4a preview

Use a separate database for UI review so the Docker app's business data stays independent. Create the preview database once:

```sh
docker compose up -d db mail
docker compose exec -T db createdb -U partnerly partnerly_v4a_preview
dotnet run --project src/Partnerly.Web --launch-profile V4aPreview
```

Open [http://127.0.0.1:5085](http://127.0.0.1:5085). This profile uses `partnerly_v4a_preview` and separate private file storage. If the database already exists, skip `createdb`. Only one preview process can listen on port 5085 at a time.

## Demo and staff access

Use separate browser profiles to try both parties of a partnership. All seeded accounts use the local password **`PartnerlyLocal!26`**.

| Account | Email | Suggested workflow |
| --- | --- | --- |
| Maison Bloom | `maison@partnerly.example` | Campaigns, offers, content approvals and payer transfer reports |
| Lina Studio | `lina@partnerly.example` | Creator submissions, payment confirmation and profile reports |
| Atelier Sable | `kiln@partnerly.example` | Brand campaign and proposal workflows |
| Ons Visuals | `ons@partnerly.example` | Creator applications and deliverables |
| Grain Collective | `grain@partnerly.example` | Client mandates, assignments, client scope and agency fees |
| Platform administrator | `admin@partnerly.example` | Moderation, account review, verification, suspension and audit log |

The Development sign-in page has demo buttons. The **Admin demo button** bypasses MFA only while both Development and `Demo:Enabled` are active. Ordinary staff password sign-in does not grant staff access until MFA is enrolled and that sign-in completes its second factor.

For real staff access:

1. Register an individual account and confirm its email. Registration never grants platform powers.
2. From the deployed application directory, an authorized operator can grant the existing moderator role:

   ```sh
   dotnet Partnerly.Web.dll grant-moderator moderator@example.com
   ```

3. Open `/Security`, confirm the password, enrol a TOTP authenticator and store the recovery codes securely. Codes are shown once.
4. Sign out, then sign in with the password and authenticator or a recovery code. Sensitive staff actions also require password confirmation within five minutes.

New accounts confirm email through Mailpit locally. Workspace owners can invite brand/agency teammates, switch between memberships, and request verification under Settings → Workspace. Verification comes from staff review of private documents, never a plan or payment.

## Build, test and publish artifacts

```sh
docker compose up -d db mail clamav
dotnet restore Partnerly.sln
dotnet build Partnerly.sln -c Release --no-restore
dotnet test Partnerly.sln -c Release --no-build -m:1
dotnet publish src/Partnerly.Web/Partnerly.Web.csproj -c Release -o artifacts/publish
```

Tests use throwaway PostgreSQL databases and require a test role allowed to create/drop databases. The default is the local Compose server; set `PARTNERLY_TEST_POSTGRES` to a dedicated test server connection string to override it. Never point tests at production credentials or a production server. Mail tests require local Mailpit. Set `PARTNERLY_REQUIRE_CLAMAV=1` (PowerShell: `$env:PARTNERLY_REQUIRE_CLAMAV='1'`) to require real scanner integration tests, and wait for ClamAV to be ready.

- Domain tests cover workflow, role and invitation rules.
- Application tests cover allowed/denied service access, privacy, concurrency, append-only history and EF migration upgrades/downgrades.
- HTTP tests run the real application against disposable databases and cover authentication, MFA, CSRF, headers, permissions, payment/reporting flows and suspension.

V4b verification (2026-12-01): **440 tests passed, zero build warnings**, with real ClamAV integration required. A separate INSTREAM test passed 49 MiB and rejected 110 MiB against ClamAV 1.4.7. Production startup rejects upload caps above `Files:Scanner:MaxStreamBytes` (100 MiB by default); raise that setting only together with the daemon limits. V4a browser checks covered 375, 600, 1050 and 1440 px, including the governance pages, settings and verification request screen, with no observed horizontal overflow or CSP errors. These are recorded milestone results, not an automated CI status badge.

The publish command creates an application artifact; it does not configure hosting, TLS, secrets, SMTP or backups.

## Production deployment status

[compose.prod.yaml](compose.prod.yaml) provides the production-shaped stack: non-root web container, unexposed PostgreSQL, persistent files/keys, Docker secrets and a loopback-only web port for a TLS reverse proxy. Required secrets and configuration are documented in [Security → Production deployment](docs/security.md#production-deployment-composeprodyaml).

Before exposing the application publicly, complete the open [pre-launch checklist](docs/security.md#pre-launch-checklist-not-finished-in-v0), particularly:

- Choose the production SMTP provider, configure credentials/TLS and verify delivery.
- Schedule consistent database and file backups, encrypted off-host copies and restore drills. Pause all writers during capture.
- Finalize privacy, terms, data and audit retention policies.
- Configure deployment monitoring and alerts.
- Hosting decisions for encryption at rest, centralized alerts and distributed rate limits, plus an external penetration test.

Production startup refuses Development demo/seed settings, the local database password, missing required secrets and unsafe host/origin settings. These checks complement the checklist. Do not publish Development ports, credentials, demo accounts, uploaded documents or key material on a public server.

EF migrations are the schema authority. They preserve pre-existing business data during tested upgrades. Downgrades that would delete newly written V4 governance/dispute history are refused; use a verified backup/restore procedure instead. See the [database guide](database/README.md).

## Project map

| Location | Purpose |
| --- | --- |
| [src/Partnerly.Domain](src/Partnerly.Domain) | Entities, permissions and pure workflow rules |
| [src/Partnerly.Application](src/Partnerly.Application) | Use cases, authorization checks, audit and read models |
| [src/Partnerly.Infrastructure](src/Partnerly.Infrastructure) | Identity, EF mappings/migrations and private file storage |
| [src/Partnerly.Web](src/Partnerly.Web) | MVC controllers, Razor views, security middleware and configuration |
| [tests](tests) | Domain, application/database and HTTP regression suites |
| [database/README.md](database/README.md) | Local fixtures, generated SQL reference and migration workflow |
| [docs/architecture.md](docs/architecture.md) | Implemented architecture through V4b |
| [docs/security.md](docs/security.md) | Security controls and launch checklist |
| [docs/architecture/README.md](docs/architecture/README.md) | Planned UML/ERD/workflow model; deliberately broader than the implementation |
| [docs/design/Partnerly-Responsive.html](docs/design/Partnerly-Responsive.html) | Approved interactive visual prototype |

## Troubleshooting

- **Port already occupied:** stop the other web container/process, or use the isolated preview profile.
- **Database connection failed:** inspect `docker compose ps` and `docker compose logs db`; the host development port is 5434.
- **Email missing locally:** open Mailpit on port 8025 and check `docker compose logs mail`. Use Resend confirmation from sign-in.
- **Staff page refused:** enrol MFA, then sign out and complete a new two-factor sign-in. Workspace ownership never grants staff powers.
- **Seed changes do not appear:** fixtures are idempotent and preserve user edits; business fixtures load once. See the database guide.
- **Windows blocks the EF tool manifest after ZIP download:** review the source, unblock `.config/dotnet-tools.json` in File Properties, then retry `dotnet tool restore`.
