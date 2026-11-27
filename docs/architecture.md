# Architecture and coverage

## Trace one request

**Accept proposal** is a POST from `Views/Partnerships/Details.cshtml`. The MVC antiforgery filter validates the form token. `PartnershipsController` loads the specific agreement through `VisibleTo(Actor)`, which limits results to the signed-in workspace’s partnerships. `PartnershipService.ChangeStageAsync` checks the submitted revision and calls `Proposal.Transition`. The domain checks who owns the latest terms and whether the requested transition is valid. The service adds the counterparty notification and saves both changes in one database transaction. A redirect reloads the authoritative state.

| Project | Responsibility | Dependency |
| --- | --- | --- |
| Domain | Workspaces, campaigns, grants, deal terms and transition rules | .NET runtime |
| Application | Partnership use cases, participant-scoped reads and persistence contract | Domain, EF Core query API |
| Infrastructure | Identity persistence, PostgreSQL mapping, migrations and development fixture loading | Application, Npgsql, ASP.NET Core Identity |
| Web | Razor views, controllers, form validation, local SMTP and dependency registration | Application and Infrastructure |

The application layer intentionally exposes EF Core queryable sets through `IPartnerlyData`. This keeps provider configuration in Infrastructure and avoids a repository wrapper for every table. MVC handles simple page queries directly. The domain remains independent of MVC, Identity, EF and PostgreSQL.

## Workspace permissions

- Visitors can read listed profiles. Each signed-in owner can edit their own workspace. Profiles hidden by a moderator stay out of discovery even if their owner selects “listed.”
- A brand or agency can publish a brief. A creator or agency can propose terms on another workspace’s brief. The author of the latest terms cannot accept their own offer.
- The two participants can message. The creator submits an HTTPS delivery link. The publisher requests revisions or completes the partnership. The payer reports an external transfer and the payee confirms receipt.
- A team invitation or agency mandate grants one explicit permission to an existing confirmed account: publish campaign briefs for the owner. The owner and the delegate can revoke it. Other workspace actions remain tied to the signed-in identity.
- Moderators can restrict public discovery. To grant that role from the local machine, use `docker compose exec web dotnet Partnerly.Web.dll grant-moderator email@example.org` with the email of an existing confirmed account. Sign out and in again. Public registration has no moderation option.

## From the responsive design to the application

The public hero, floating profile cards, color palette, editorial type, responsive workspace sidebar and mobile bottom navigation come from the final V3.1 HTML. Razor renders page state from PostgreSQL. Navigation uses regular routes, links and forms. JavaScript handles the mobile menus. The prototype identity switcher and design-review tools were removed.

| Available in this build | Earlier blueprint items still open |
| --- | --- |
| Verified-email registration, recovery, sign-in, workspace profile and public discovery | Social sign-in, richer media-kit and audience analytics |
| Brief publication and closure, applications, versioned counteroffers, acceptance and decline | Campaign assignment, private invitations and shortlists |
| Shared conversation, delivery links, revisions, completion and reviews | Binary uploads, multiple independently assigned deliverables, amendments and cancellation requests |
| Calendar meetings, agreed fees and external transfer acknowledgement | RSVP, invoice documents, agency fee splits and performance reports |
| Named team and agency publishing grants, directory moderation | Granular team roles, full client dashboards, disputes and moderation case history |
| Local Docker deployment, offline photography and transaction-backed fixture loading | Paid subscriptions, payment processing, production email and hosting |

Prototype plan prices were proposals. This build does not advertise paid plans or charge a subscription.
