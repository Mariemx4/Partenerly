# Partnerly architecture reference

This directory contains the **V3.1 planned domain/database model**, including concepts beyond the running application. The implementation now reaches **V4b accounts and launch hardening**. Use [the implemented architecture](../architecture.md) and [EF Core migrations](../../src/Partnerly.Infrastructure/Migrations) to understand the actual application schema and services.

**Do not run `02-database/*.sql` against an application database.** Those files describe a separate draft schema. ASP.NET Core Identity owns authentication; the draft `auth_identities`, `auth_tokens` and `sessions` tables are not the application's authentication store.

## Reading order

1. [Implemented architecture](../architecture.md): the .NET 10 MVC monolith, layers, workspaces, ActorContext, services and implemented V0–V4b workflows.
2. [Security](../security.md): current controls, production configuration and open pre-launch requirements.
3. [Implementation-aligned UML and ERD](../diagrams/README.md): diagrams of the actual classes and tables.
4. [Conceptual UML](01-uml/README.md): eight domain diagrams and editable Mermaid sources, including planned entities.
5. [Planned relational model](02-database/README.md): ten ERD modules, draft constraints and the data dictionary.
6. [Workflow rules](03-workflows): identity, agencies, negotiation, delivery, communication, finance, moderation and subscription intent.
7. [Design validation notes](04-validation): historical draft checks, coverage and open decisions; these are not a current production certification.

## Implemented versus planned

| Available through V4b | Still planned / deferred |
| --- | --- |
| Identity, teams, staff MFA, versioned terms, own-data export and account deletion | Final legal text and retention policy |
| Discovery, profiles, campaigns, agreements and optional entitlement enforcement | Billing provider and paid checkout |
| Deliverables, scanned uploads, messages, meetings, manual payments, reviews and email outbox | Hosting setup, backup scheduling and external penetration testing |
| Client mandates, scoped agency work, assignments, agency fees and reports | Social API integrations, e-signature, automatic payment processing and native apps |
| Moderation cases, verification, independent suspension, audit browsing and workspace notifications | Hosting-dependent operational controls listed in the security checklist |

The draft package describes 76 relational tables and uses PostgreSQL 15+ terminology. The application runs PostgreSQL 16 and has deliberate differences: Identity-managed authentication, three-decimal TND amounts, separate immutable decision/version records and distinct agency-fee tables. Do not copy the draft's table count, SQL layout or proposed prices into deployment assumptions.

## Design and validation

[Partnerly-Responsive.html](../design/Partnerly-Responsive.html) is the approved visual reference. Its demo role switching and illustrative prices are prototype behavior, not production authorization or published pricing.

The runnable V4b application was verified with **440 passing tests and zero build warnings**, including real ClamAV integration. V4a governance, settings and verification screens were checked at 375, 600, 1050 and 1440 px. This does not imply that every entity or operation in these planning diagrams is implemented, or that the open security checklist is complete.

For database changes, follow [the migration workflow](../../database/README.md#migration-workflow). For setup, tests, demo accounts and deployment status, use [the root README](../../README.md).
