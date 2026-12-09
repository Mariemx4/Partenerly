# Partnerly documentation index

This page lists every document in the repository, grouped by what an evaluator usually looks for. All links are relative and work on GitHub.

## Suggested reading order for evaluation

1. [Project README](../README.md): problem, objectives, features, stack, installation.
2. [Screenshot gallery](screenshots/README.md): the running application, desktop and mobile.
3. [Implementation UML](diagrams/README.md): use cases, architecture, class and sequence diagrams.
4. [Entity-relationship diagram](../database/ERD.md): database model generated from the EF Core migrations.
5. [Technical guide](TECHNICAL-GUIDE.md): how the code works, layer by layer.
6. [Demonstration guide](DEMO-GUIDE.md): launch from a fresh installation and follow the live demo.

## 1. Overview and demonstration

| Document | Content |
| --- | --- |
| [README](../README.md) | Introduction, features, business lifecycle, installation, build and tests, author |
| [DEMO-GUIDE.md](DEMO-GUIDE.md) | Fresh-install launch, demo accounts, 13-step demonstration, SQL queries |
| [screenshots/README.md](screenshots/README.md) | Real screenshots of every main screen |

## 2. Analysis and design (UML)

| Document | Content |
| --- | --- |
| [diagrams/README.md](diagrams/README.md) | Implementation-aligned diagrams, each with its Mermaid source and rendered image |
| [Use cases](diagrams/rendered/use-cases.svg) | Actors and use cases |
| [Architecture](diagrams/rendered/architecture.svg) | Layers and runtime components |
| [Global class diagram](diagrams/rendered/class-global.svg) | Main domain classes and relations |
| [Sequence: campaign creation](diagrams/rendered/seq-campaign-creation.svg) | Request path for publishing a campaign |
| [Sequence: proposal negotiation](diagrams/rendered/seq-proposal-negotiation.svg) | Offer, counteroffer and acceptance |
| [architecture/README.md](architecture/README.md) | Conceptual (planning) UML and relational model, broader than the implementation |

## 3. Database

| Document | Content |
| --- | --- |
| [database/ERD.md](../database/ERD.md) | Core and full ERD, keys, constraints, C# to PostgreSQL mapping |
| [database/README.md](../database/README.md) | Migrations workflow and Development fixtures |
| [Data dictionary](architecture/02-database/data-dictionary.md) | Conceptual tables and columns |

## 4. Implementation

| Document | Content |
| --- | --- |
| [TECHNICAL-GUIDE.md](TECHNICAL-GUIDE.md) | Layers, request lifecycle, permissions, negotiation, persistence |
| [architecture.md](architecture.md) | Implemented architecture, milestone by milestone |
| [Workflows](architecture/03-workflows/partnership-lifecycle.md) | Partnership lifecycle (see the other files in the same folder) |

## 5. Security, testing and operations

| Document | Content |
| --- | --- |
| [security.md](security.md) | Threat model and security controls |
| [acceptance.md](acceptance.md) | Manual acceptance scenarios |
| [Feature coverage](architecture/04-validation/feature-coverage.md) | Planned features and their status |
| [Design decisions](architecture/04-validation/decisions.md) | Recorded decisions and trade-offs |
| [OPERATIONS.md](OPERATIONS.md) | Local development, staff access, deployment, troubleshooting |
