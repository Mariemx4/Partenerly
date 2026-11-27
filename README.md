# Partnerly

A local partnership-management application for independent creators, brands and agencies. Publish a campaign, negotiate terms, exchange messages, submit work, approve delivery and track the agreed fee. Accounts are ASP.NET Core Identity users; each user can be a member of one or more workspaces (brand, creator or agency) with a role that grants permissions.

## Run everything in Docker

1. Extract the whole ZIP. Open **Partnerly.sln** in **Visual Studio 2026** with the **ASP.NET and web development** workload. Start Docker Desktop using Linux containers.
2. Open **View → Terminal**. Change to the folder containing `compose.yaml`.
3. Run `docker compose up --build -d`. The first build downloads the .NET images and packages. The web host applies EF migrations (an existing database is upgraded in place) and loads the local catalog automatically.
4. Open **http://localhost:5080**. Use **http://localhost:8025** for confirmation and recovery emails. All mail stays in the local Mailpit inbox.

Use `docker compose logs -f web` to follow startup and `docker compose ps` to see the container health check. Use `docker compose down` at the end of the session. The named PostgreSQL volume preserves your data. After source edits, run the same build command again.

## Debug with the purple Visual Studio Run button

1. If the full stack is running, use `docker compose stop web` to free port 5080.
2. In the solution directory run `docker compose up -d db mail`.
3. In Solution Explorer, right-click **Partnerly.Web → Set as Startup Project**.
4. Choose the **Partnerly** launch profile and press **F5**. Visual Studio runs the web project with breakpoints and Hot Reload. PostgreSQL and Mailpit run in Docker, using the same data as the full-container route.

| Local service | Address |
| --- | --- |
| Web application | http://localhost:5080 |
| Development inbox | http://localhost:8025 |
| PostgreSQL 16 | localhost:5434 · database/user `partnerly` · password `local-partnerly` |
| Development SMTP | localhost:1025 |

## Walk through a partnership

Open two browser profiles, or a normal window and a private window. Sign in through **Sign in** in each. Development fixtures use the password **PartnerlyLocal!26**.

| Workspace | Local sign-in | What to try |
| --- | --- | --- |
| Maison Bloom | maison@partnerly.example | Publish a skincare brief or review the existing collaboration. |
| Lina Studio | lina@partnerly.example | Open the winter skincare partnership, its messages and scheduled review. |
| Atelier Sable | kiln@partnerly.example | Review offers on the ceramics brief. |
| Ons Visuals | ons@partnerly.example | Apply to “From wheel to table” and propose a fee. |
| Grain Collective | grain@partnerly.example | Accept an invitation to publish briefs for a client. |
| Platform admin (no workspace) | admin@partnerly.example | Open **Directory moderation** and hide or restore a profile. |

For a new account, choose **Get started**, register, open the confirmation in Mailpit, then sign in. Choose a workspace type during registration; you become its owner. New profiles start private. Complete **My profile** and enable **Show in the public directory** to publish one.

Owners invite teammates from **Team members** (brand and agency workspaces). The invitee signs in with the invited email and opens the link from Mailpit within 7 days. Someone with several memberships changes workspace from **Switch workspace**.

## Find the right file

| To change | Start here |
| --- | --- |
| Landing page and responsive layout | `src/Partnerly.Web/Views/Home/Index.cshtml`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/` |
| Form fields and validation | `src/Partnerly.Web/Models/Forms.cs` |
| What each page does | The matching controller and the view folder with the same name |
| Proposal lifecycle and transfer rules | `src/Partnerly.Domain/Proposal.cs` |
| Use cases, permission checks and DTOs | `src/Partnerly.Application/*Service.cs` |
| Who is acting (workspace, role, permissions) | `src/Partnerly.Application/ActorResolver.cs`, `src/Partnerly.Web/Security/Authorization.cs` |
| Roles and permissions | `src/Partnerly.Domain/RoleCatalog.cs` (generated from `docs/architecture/02-database/002_seed_roles.sql`) |
| Security headers, rate limits, startup checks | `src/Partnerly.Web/Security/` and `src/Partnerly.Web/Program.cs` |
| Identity, table relationships and migrations | `src/Partnerly.Infrastructure/PartnerlyDbContext.cs` and `Migrations/` |
| Realistic local records and photo sources | `database/seed/catalog.json` and `database/README.md` |
| Service ports and container startup | `compose.yaml` (development), `compose.prod.yaml` (production), `Dockerfile` and `src/Partnerly.Web/Properties/launchSettings.json` |
| Planned data model and approved visual design | `docs/architecture/` and `docs/design/Partnerly-Responsive.html` |

Read [Architecture](docs/architecture.md) for workspaces, memberships, permissions and the `ActorContext`, and [Security](docs/security.md) for the controls and the pre-launch checklist. [Acceptance walkthrough](docs/acceptance.md) follows the main workflow across accounts.

## Run the automated checks

Start the database first with `docker compose up -d db`, then use **Test → Run All Tests** in Visual Studio or run `dotnet test Partnerly.sln`. Each database test class creates and drops its own temporary database on that server (set `PARTNERLY_TEST_POSTGRES` to use another server).

- `Partnerly.Domain.Tests`: proposal stage rules, invitation and role rules.
- `Partnerly.Application.Tests`: every permission (allowed and denied), security fixes, audit entries, data migration from the pre-workspace schema, role seed.
- `Partnerly.Web.Tests`: the real app in memory: every action has a permission or is public, web/API parity, headers, HTTPS/HSTS, rate limits, lockout, Production startup checks, seed accounts and the full proposal flow.

## Common setup issues

- **Port 5080 is occupied.** Choose either the web container or the Visual Studio process. Stop the other before starting.
- **The database is unavailable in Visual Studio.** Run `docker compose ps`. The database should be healthy and mapped to port 5434.
- **A confirmation email does not appear.** Check the local inbox and `docker compose logs mail`. Use **Resend confirmation** on the sign-in page.
- **The SDK is unavailable.** Install the .NET 10 SDK using Visual Studio Installer, then reopen the solution.
- **A changed seed entry does not appear.** Accounts, workspaces and memberships are added when missing; campaign fixtures load once. See the database guide before changing an existing database.
- **`dotnet tool restore` refuses `.config/dotnet-tools.json`.** Files extracted from a downloaded ZIP carry a Windows "downloaded from the internet" mark. Unblock the extracted folder (file Properties → Unblock), then retry.

The included credentials, HTTP URLs and local SMTP are for development on your computer only. For a server, use `compose.prod.yaml` with Docker secrets as described in [docs/security.md](docs/security.md#production-deployment-composeprodyaml); the app refuses to start in Production with development settings.
