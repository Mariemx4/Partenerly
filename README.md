# Partnerly

A local partnership-management application for independent creators, brands and agencies. Publish a campaign, negotiate terms, exchange messages, submit work, approve delivery and track the agreed fee. Each workspace belongs to a signed-in ASP.NET Core Identity account.

## Run everything in Docker

1. Extract the whole ZIP. Open **Partnerly.sln** in **Visual Studio 2026** with the **ASP.NET and web development** workload. Start Docker Desktop using Linux containers.
2. Open **View → Terminal**. Change to the folder containing `compose.yaml`.
3. Run `docker compose up --build -d`. The first build downloads the .NET images and packages. The web host applies EF migrations and loads the local catalog automatically.
4. Open **http://localhost:5080**. Use **http://localhost:8025** for confirmation and recovery emails. All mail stays in the local Mailpit inbox.

Use `docker compose logs -f web` to follow startup. Use `docker compose down` at the end of the session. The named PostgreSQL volume preserves your data. After source edits, run the same build command again.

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

For a new account, choose **Get started**, register, open the confirmation in Mailpit, then sign in. Choose a workspace type during registration. New profiles start private. Complete **My profile** and enable **Show in the public directory** to publish one.

## Find the right file

| To change | Start here |
| --- | --- |
| Landing page and responsive layout | `src/Partnerly.Web/Views/Home/Index.cshtml`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/` |
| Form fields and validation | `src/Partnerly.Web/Models/Forms.cs` |
| What each page does | The matching controller and the view folder with the same name |
| Proposal lifecycle and transfer rules | `src/Partnerly.Domain/Proposal.cs` |
| Use cases and notification creation | `src/Partnerly.Application/PartnershipService.cs` |
| Identity, table relationships and migrations | `src/Partnerly.Infrastructure/PartnerlyDbContext.cs` and `Migrations/` |
| Realistic local records and photo sources | `database/seed/catalog.json` and `database/README.md` |
| Service ports and container startup | `compose.yaml`, `Dockerfile` and `src/Partnerly.Web/Properties/launchSettings.json` |

Read [Architecture and coverage](docs/architecture.md) for the access model and the differences from the planning prototype. [Acceptance walkthrough](docs/acceptance.md) follows the main workflow across accounts.

## Run the automated checks

Use **Test → Run All Tests** in Visual Studio, or run `dotnet test Partnerly.sln` in its terminal. The four domain tests cover counteroffer ownership, delivering a revised submission, invalid delivery URLs and payment confirmation permissions. The acceptance walkthrough covers database-backed behavior across accounts.

## Common setup issues

- **Port 5080 is occupied.** Choose either the web container or the Visual Studio process. Stop the other before starting.
- **The database is unavailable in Visual Studio.** Run `docker compose ps`. The database should be healthy and mapped to port 5434.
- **A confirmation email does not appear.** Check the local inbox and `docker compose logs mail`. Use **Resend confirmation** on the sign-in page.
- **The SDK is unavailable.** Install the .NET 10 SDK using Visual Studio Installer, then reopen the solution.
- **A changed seed entry does not appear.** Seeding runs once per fresh fixture catalog. See the database guide before changing an existing database.

The included credentials, HTTP URLs, local SMTP and startup migration behavior are configured for development on your computer.
