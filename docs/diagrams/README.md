# Implementation-aligned diagrams

These diagrams describe the **code that runs today** (`src/`). Class names, attributes, methods and multiplicities were checked against `src/Partnerly.Domain`, `src/Partnerly.Application` and the EF Core model snapshot `src/Partnerly.Infrastructure/Migrations/PartnerlyDbContextModelSnapshot.cs`.

They are different from the eight [conceptual UML diagrams](../architecture/01-uml/README.md), which are planning documents: those include entities that were never built and an abstract `Workspace` hierarchy. In the code, **Brand, Creator and Agency are not C# subclasses**: `Workspace` has a `Type` property (`WorkspaceType.Creator | Brand | Agency`) and one table, `Workspaces`.

Each diagram has an editable Mermaid source (`.mmd`, rendered directly by GitHub) and a rendered copy in [`rendered/`](rendered).

| Diagram | Source | Rendered |
| --- | --- | --- |
| Software architecture (layers and dependencies) | [architecture.mmd](architecture.mmd) | [SVG](rendered/architecture.svg) · [PNG](rendered/architecture.png) |
| Global use case diagram | [use-cases.mmd](use-cases.mmd) | [SVG](rendered/use-cases.svg) · [PNG](rendered/use-cases.png) |
| Global business class diagram | [class-global.mmd](class-global.mmd) | [SVG](rendered/class-global.svg) · [PNG](rendered/class-global.png) |
| Classes: identity, workspaces, permissions | [class-identity-access.mmd](class-identity-access.mmd) | [SVG](rendered/class-identity-access.svg) |
| Classes: campaigns and negotiation | [class-campaign-negotiation.mmd](class-campaign-negotiation.mmd) | [SVG](rendered/class-campaign-negotiation.svg) |
| Classes: collaboration, delivery and payments | [class-collaboration-finance.mmd](class-collaboration-finance.mmd) | [SVG](rendered/class-collaboration-finance.svg) |
| Classes: agencies and mandates | [class-agency.mmd](class-agency.mmd) | [SVG](rendered/class-agency.svg) |
| Sequence: campaign creation | [seq-campaign-creation.mmd](seq-campaign-creation.mmd) | [SVG](rendered/seq-campaign-creation.svg) · [PNG](rendered/seq-campaign-creation.png) |
| Sequence: proposal negotiation and acceptance | [seq-proposal-negotiation.mmd](seq-proposal-negotiation.mmd) | [SVG](rendered/seq-proposal-negotiation.svg) · [PNG](rendered/seq-proposal-negotiation.png) |
| Core ERD (22 tables, presentation) | [erd-core.mmd](erd-core.mmd) | [SVG](rendered/erd-core.svg) · [PNG](rendered/erd-core.png) |
| Full ERD (all 78 tables) | [erd-full.mmd](erd-full.mmd) | [SVG](rendered/erd-full.svg) |

The ERD explanation is in [database/ERD.md](../../database/ERD.md).

## Reading conventions

- Class diagrams show the important members only, not every property. `$` marks a static method; `<<immutable>>` marks append-only records (a PostgreSQL trigger rejects UPDATE and DELETE on them).
- `*--` (composition) means the child row cannot exist without the parent and is created through it; `-->` is a plain reference by foreign key.
- Multiplicities come from the EF Core foreign keys and unique indexes. Example: `Proposal "1" --> "0..1" Collaboration` because `Collaborations.Id` is both the primary key and a foreign key to `Proposals.Id`.
- The use case diagram is a Mermaid flowchart, because Mermaid has no native UML use case notation. It lists implemented features only.

## Regenerating

The two ERDs are generated from the model snapshot, so they cannot drift from the schema:

```sh
python docs/diagrams/tools/erd_from_snapshot.py
```

To render a diagram, use the Mermaid CLI (any recent version):

```sh
npx -p @mermaid-js/mermaid-cli mmdc -i docs/diagrams/class-global.mmd -o docs/diagrams/rendered/class-global.svg -b white
```
