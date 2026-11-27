# Partnerly | V3.1 architecture baseline

> **Planned model; implemented parts live in `src/Partnerly.Infrastructure/Migrations`.**
> This folder is the 76-table design draft. The running application implements a subset (workspaces, memberships, roles,
> permissions, invitations, platform admins, audit log plus the campaign/proposal tables) through EF Core migrations, which are
> the only source of truth for the schema. Never run `02-database/*.sql` against the application database.
> Identity stays with ASP.NET Core Identity, so the draft's `auth_identities`, `auth_tokens` and `sessions` tables are not used.
> See [../architecture.md](../architecture.md) for what is built and [../security.md](../security.md) for the controls.

**Design package — draft for validation** • PostgreSQL 15+ • English • Tunisia/TND

This package uses `Partnerly-V3.1-Integrated.html` (inspected in this conversation) plus the explicitly discussed universal login, individual memberships, team management for both brands/agencies, and agency mandates. The prototype is a functional reference, not a reliable data model. This is a new architecture proposal; no prototype has been edited. The login role selector and demo account switching must not be copied into production.

## Recommended reading order
1. `01-uml/README.md` — eight domain class diagrams; conceptual behavior, multiplicities and mapping. Separate `.mmd` files are editable Mermaid source.
2. `02-database/README.md` — relational decisions, SQL setup and module inventory; ten ERD source files (one per module), with cross-module references. `data-dictionary.md` is the full column/constraint reference.
3. `03-workflows/` — login, team, agency, partnership, content, calendar, financial and governance rules, including transaction boundaries and permission checks.
4. `04-validation/` — feature coverage, acceptance tests, SQL smoke-test script and open decisions. Do not mark this as production-ready.

## Deliverables
- 8 conceptual class diagrams, 10 physical ER diagrams, 76 relational tables, 166 FK declarations and 175 explicit indexes.
- PostgreSQL migration and role/permission seed; proposed prices kept out of the published catalog.
- Backend authorization contract and transaction/validation guidance. No live DB, app server, frontend rewrite, real auth provider or payment integration.

## Architecture direction
A modular monolith with a single PostgreSQL database is the recommended starting point. Modules: Identity, Profiles, Agency, Campaigns, Negotiation, Collaboration, Communication, Finance, Governance, Subscriptions. Backend services own transaction boundaries; object storage holds binaries. Use an authentication provider or secure password hashing, never shared organization logins. Public landing/how-it-works are content screens, not tables; dashboard numbers are queries. Agency and team management are in MVP. Payment tracking is manual. Native video, automatic social ingestion, AI matching, formal e-signature and payment processing are deferred. Subscription limits and exact prices are proposals, not enforced commercial commitments.

## Status and verification
Static schema inspection passed FK target/column, referenced unique-key and dependency-order checks plus index identifier uniqueness. PostgreSQL executable was not available in the environment: migrations and smoke tests have not been run against a PostgreSQL instance. Class/ERD sources are editable; rendered layouts have not been visually verified. Read the outstanding invariants before writing implementation prompts. All files are drafts for user review.
