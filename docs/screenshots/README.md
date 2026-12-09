# Screenshot gallery

Real screenshots of the running application, captured on 9 December 2026 with Playwright (Chrome) from a Release build, in Development mode, against a fresh PostgreSQL database loaded with the fictional seed data (`database/seed/catalog.json`). Desktop views are 1440 × 900; mobile views are 390 × 844 at 2× pixel density.

Before capturing, three ordinary actions were performed **through the application's own UI** so that the negotiation and deliverable screens have content: Lina Studio applied to *From wheel to table* (980 TND), Atelier Sable countered (900 TND, 40 % deposit), and Lina Studio submitted a link for the seeded *Winter skincare diary* photo set. Nothing was edited in the images or inserted directly into the database. All names, companies and links are fictional.

| # | Screen | Account | URL |
| --- | --- | --- | --- |
| 01 | ![Landing](01-landing.png) Landing page | visitor | `/` |
| 02 | ![Sign-in](02-sign-in.png) Sign-in with Development demo buttons | visitor | `/Account/Login` |
| 03 | ![Brand dashboard](03-brand-dashboard.png) Brand dashboard | Maison Bloom | `/Workspace` |
| 04 | ![Creator dashboard](04-creator-dashboard.png) Creator dashboard | Lina Studio | `/Workspace` |
| 05 | ![Campaign discovery](05-campaign-discovery.png) Campaign discovery (opportunities) | Lina Studio | `/Campaigns` |
| 06 | ![Campaign details](06-campaign-details.png) Campaign details | Ons Visuals | `/Campaigns/Details/…07` |
| 06b | ![Proposal form](06b-proposal-form.png) Application / proposal form | Ons Visuals | same page, *Apply to campaign* |
| 07 | ![Negotiation](07-proposal-negotiation.png) Proposal with versioned negotiation history | Lina Studio | `/Partnerships/Details/{id}` |
| 08 | ![Discover](08-discover.png) Directory of creators | Maison Bloom | `/Discover` |
| 09 | ![Collaboration](09-collaboration-overview.png) Collaboration workspace | Maison Bloom | `/Collaborations/Details/…09` |
| 10 | ![Deliverables](10-deliverable-tracking.png) Deliverable tracking | Maison Bloom | `?tab=deliverables` |
| 11 | ![Payments](11-payments.png) Payment obligations (deposit / balance) | Maison Bloom | `?tab=payments` |
| 12 | ![Agency dashboard](12-agency-dashboard.png) Agency dashboard | Grain Collective | `/Workspace` |
| 13 | ![Agency clients](13-agency-clients.png) Agency clients and mandates | Grain Collective | `/Clients` |
| 14 | ![Moderation](14-admin-moderation.png) Administration: platform oversight | Admin | `/Moderation` |
| 15 | ![Audit log](15-admin-audit-log.png) Administration: audit log | Admin | `/Governance/Audit` |
| 16 | ![Mobile dashboard](16-mobile-creator-dashboard.png) Mobile creator dashboard | Lina Studio | `/Workspace` |
| 17 | ![Mobile deliverables](17-mobile-deliverables.png) Mobile deliverables | Lina Studio | `?tab=deliverables` |

The interactive file [docs/design/Partnerly-Responsive.html](../design/Partnerly-Responsive.html) is the visual **design prototype**, not the application; it is not used as evidence of implemented features.
