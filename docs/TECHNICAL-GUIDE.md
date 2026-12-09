# Partnerly — technical guide

A short, connected explanation of how the running application is built, written for presentation preparation. Every path below exists in this repository. For the full reference see [architecture.md](architecture.md), [security.md](security.md) and the [diagrams](diagrams/README.md).

## 1. The technologies and why they are there

| Technology | Role in Partnerly | Why this choice |
| --- | --- | --- |
| **.NET 10 / C#** | Language and runtime of all four projects | Strong typing, records, `async`/`await`; the module is ASP.NET |
| **ASP.NET Core MVC + Razor** | HTTP pipeline, controllers, server-rendered HTML | Pages are rendered on the server: no separate JavaScript front end, fewer security surfaces (no token in the browser, global antiforgery) |
| **ASP.NET Core Identity** | Accounts, password hashing, email confirmation, lockout, TOTP two-factor | Proven implementation instead of home-made authentication |
| **Entity Framework Core** | Object-relational mapping, LINQ queries, migrations | C# classes are the model; migrations version the schema |
| **Npgsql** | EF Core provider for PostgreSQL | Translates LINQ to PostgreSQL SQL, maps `Guid`, `DateOnly`, UTC times |
| **PostgreSQL 16** | Relational database | Transactions, foreign keys, partial unique indexes, CHECK constraints and triggers enforce business rules in the database too |
| **Docker Compose** | Runs PostgreSQL, Mailpit (local email), ClamAV (virus scan) and the app | One command reproduces the environment |
| **xUnit** | 3 test projects, 440 tests | Domain rules, services against a real throwaway PostgreSQL, full HTTP flows |

## 2. MVC inside a layered architecture

**MVC** is the pattern of the *web layer only*: a **Controller** receives the request, a **Model** carries data, a **View** (Razor) produces the HTML. In Partnerly the business logic is **not** in the controllers. The solution `Partnerly.sln` is split into four projects, each depending only on the ones below it:

```
Partnerly.Web            controllers, Razor views, security attributes, Program.cs
   │  calls
Partnerly.Application    use-case services, ActorContext, Result<T>, DTOs
   │  uses
Partnerly.Domain         entities + business rules (no dependency at all)
   ▲  implements IPartnerlyData, maps entities
Partnerly.Infrastructure EF Core DbContext, migrations, Identity, seed, file storage, ClamAV
```

![Architecture](diagrams/rendered/architecture.png)

So "M" in this MVC is split: **form models and view models** live in `src/Partnerly.Web/Models`, while the **business model** lives in `Partnerly.Domain`. This keeps the same rules usable from the web pages and from the API (`/api/v1`).

| Project | Responsibility | Representative files |
| --- | --- | --- |
| `src/Partnerly.Domain` | Entities with their invariants, enums, pure rule classes | `Campaign.cs` (`Publish`, `Close`), `Proposal.cs` (stage machine), `Collaboration.cs` (`AgreementFactory`), `Permissions.cs`, `RoleCatalog.cs` |
| `src/Partnerly.Application` | One service per area; every method takes the `ActorContext`, checks permissions and side, runs domain rules, saves, returns `Result<T>` | `CampaignService.cs`, `PartnershipService.cs`, `ActorResolver.cs`, `Result.cs`, `IPartnerlyData.cs` |
| `src/Partnerly.Infrastructure` | Database and outside world | `PartnerlyDbContext.cs`, `Migrations/`, `SampleCatalog.cs` (Development seed), `LocalFileStore.cs`, `ClamAvScanner.cs` |
| `src/Partnerly.Web` | HTTP: routing, controllers, views, authentication, security headers, rate limits | `Program.cs`, `Controllers/`, `Views/`, `Security/Authorization.cs`, `Models/Forms.cs` |

## 3. `Program.cs` — startup and the request pipeline

`src/Partnerly.Web/Program.cs` has two halves.

**Service registration (dependency injection).** Each layer exposes one extension method:

```csharp
services.AddPartnerlyInfrastructure(sp => sp.GetRequiredService<IConfiguration>().GetConnectionString("Partnerly"));
services.AddPartnerlyApplication();
services.AddIdentity<IdentityUser<Guid>, IdentityRole<Guid>>(options => { … })   // confirmed email, 10+ char passwords, lockout
        .AddEntityFrameworkStores<PartnerlyDbContext>().AddDefaultTokenProviders();
services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
```

`AddPartnerlyInfrastructure` (`src/Partnerly.Infrastructure/DependencyInjection.cs`) registers the DbContext with Npgsql and exposes it as `IPartnerlyData`:

```csharp
services.AddDbContext<PartnerlyDbContext>((sp, options) => options.UseNpgsql(connectionString(sp)));
services.AddScoped<IPartnerlyData>(sp => sp.GetRequiredService<PartnerlyDbContext>());
```

`AddPartnerlyApplication` (`src/Partnerly.Application/DependencyInjection.cs`) registers every service as **scoped** (one instance per HTTP request), e.g. `new CampaignService(Data(sp), Clock(sp), sp.GetRequiredService<Entitlements>())`. Controllers then simply ask for them in their constructor: `public sealed class CampaignsController(CampaignService campaigns, PartnershipService deals)`.

**Middleware pipeline** (order matters):

```csharp
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();                       // reads the auth cookie
app.UseMiddleware<ActorContextMiddleware>();   // builds the ActorContext from the database
app.UseRateLimiter();
app.UseAuthorization();                        // checks [RequirePermission] against the ActorContext
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
```

## 4. Routing and controller actions

Conventional routing maps `/{controller}/{action}/{id?}`. Examples:

| URL | Controller action |
| --- | --- |
| `GET /` | `HomeController.Index` (landing page) |
| `GET /Campaigns` | `CampaignsController.Index` |
| `POST /Campaigns/Create` | `CampaignsController.Create(CampaignForm form)` |
| `GET /Partnerships/Details/{id}` | `PartnershipsController.Details(Guid id)` |
| `POST /Partnerships/Accept/{id}` | `PartnershipsController.Accept(Guid id, int version, int revision)` |

Every action carries exactly one access attribute: `[RequirePermission(Permissions.X)]`, `[RequireWorkspace]`, `[RequirePlatformModerator]`, `[RequireSignedIn]` or `[AllowAnonymous]`. The fallback policy denies anything unmarked, and a reflection test (`tests/Partnerly.Web.Tests`) fails if an action has none. All state changes are `POST` with an antiforgery token, then **Post-Redirect-Get**.

All controllers inherit `PartnerlyController` (`src/Partnerly.Web/Controllers/PartnerlyController.cs`), which translates the service result into HTTP:

```csharp
protected IActionResult Show<T>(Result<T> result, Func<T, IActionResult> onSuccess) => result.Status switch
{
    ResultStatus.Ok => onSuccess(result.Value!),
    ResultStatus.NotFound => NotFound(),      // missing OR not visible to you
    ResultStatus.Forbidden => Forbid(),       // visible, but your role lacks the permission
    _ => BadRequest()
};
```

## 5. Razor views

Views are in `src/Partnerly.Web/Views/{Controller}/{Action}.cshtml`, with the shared layout `Views/Shared/_Layout.cshtml` (sidebar, header) and partials such as `_CampaignFields.cshtml`. Custom tag helpers (`src/Partnerly.Web/TagHelpers/Ui.cs`) give reusable elements like `<page-head>` and `<ui-dialog>`:

```cshtml
@model CampaignForm
<page-head title="Create campaign." lead="Publish now, or save a draft only your workspace can see." />
<form method="post" asp-action="Create" class="panel">
    <partial name="_Errors" />
    <partial name="_CampaignFields" model="Model" />
</form>
```

`asp-action` generates the URL and the antiforgery token. Razor HTML-encodes every value; the code never uses `Html.Raw` with user data, and the Content-Security-Policy in `src/Partnerly.Web/Security/SecurityHeaders.cs` (`script-src 'self'`) forbids inline scripts.

## 6. Application services

A service method always follows the same shape — this is the core idea to explain in a presentation. From `CampaignService.CreateAsync` (`src/Partnerly.Application/CampaignService.cs`):

```csharp
public async Task<Result<Guid>> CreateAsync(ActorContext actor, CreateCampaignRequest request)
{
    var context = await PrepareAsync(actor, request.Client);          // 1. who may act, for which workspace
    if (!context.Succeeded) return Result.Forbidden(context.Message);
    if (Validate(title, brief, request.Budget, request.Deadline) is { } invalid)
        return Result.Invalid(invalid);                                // 2. server-side validation
    var campaign = new Campaign { Id = Guid.NewGuid(), OwnerId = request.Client ?? actor.Workspace, … };
    await using var tx = await data.BeginTransactionAsync();
    if (request.Publish && await plans.CheckAsync(campaign.OwnerId, PlanFeatures.ActiveCampaigns) is { } full)
        return full;                                                   // 3. business limits
    data.Campaigns.Add(campaign);                                      // 4. persist
    await data.SaveChangesAsync();
    await tx.CommitAsync();
    return Result<Guid>.Ok(campaign.Id, "Your campaign is published.");  // 5. typed result, no exception
}
```

Services never return EF entities to the web layer (they return DTO records), and `IPartnerlyData` is `internal`, so a controller cannot query the database directly.

## 7. Domain rules

Rules that do not need the database live in the entities. `Proposal` (`src/Partnerly.Domain/Proposal.cs`) is a small state machine:

```csharp
public void Accept(Guid actor, int expectedVersion, DateTime nowUtc)
{
    EnsureOpen(nowUtc);                                            // still Proposed and not expired
    if (expectedVersion != VersionNo) throw new StaleVersionException();          // → 409
    if (!MayDecide(actor)) throw new WorkflowException("The author of an offer cannot accept it.");
    Stage = DealStage.Accepted;
    Revision++;
}
```

`AgreementFactory.Accept` then builds, without touching the database, the `Collaboration`, the `Agreement`, the `Deliverable`s and the deposit/balance `PaymentObligation`s (`deposit = round(total × pct / 100, 3)`, `balance = total − deposit`). The service saves them all in **one** `SaveChanges`. These rules are tested without a database in `tests/Partnerly.Domain.Tests`.

## 8. Database persistence

- `PartnerlyDbContext` extends `IdentityDbContext<IdentityUser<Guid>, IdentityRole<Guid>, Guid>`, so Identity tables and business tables share one database and one transaction.
- `OnModelCreating` maps each entity: keys, foreign keys, `numeric(12,3)` money, unique and partial unique indexes, CHECK constraints, enum-to-text conversion and `Revision` concurrency tokens.
- **Migrations** (`src/Partnerly.Infrastructure/Migrations`, 25 files) are the schema authority. Some add PostgreSQL triggers that make history tables append-only.
- In Development the app migrates at startup, then `SampleCatalog` loads fictional fixtures once (`database/seed/catalog.json`).

Details and the ERD: [database/ERD.md](../database/ERD.md).

## 9. Authentication and authorization

1. **Authentication** — ASP.NET Core Identity checks the password (email must be confirmed; 5 failed attempts lock the account for 15 minutes) and issues an HTTP-only cookie containing the user id and the current workspace id. Staff accounts must also complete TOTP two-factor sign-in.
2. **Actor resolution** — on every request `ActorContextMiddleware` (`src/Partnerly.Web/Security/Authorization.cs`) calls `ActorResolver.ResolveAsync`, which re-reads from PostgreSQL the active membership, the role's permission codes, any agency mandate and any platform-admin grant. The result is an immutable `ActorContext` record. Ids and roles sent by the browser are never trusted.
3. **Web check** — `[RequirePermission("campaign.create")]` becomes a policy evaluated by `ActorRequirementHandler`: `actor.Has(permission)`.
4. **Service check** — the service checks the permission again (`if (!actor.Has(Permissions.X)) return Result.Forbidden();`) and checks that the record belongs to the actor's workspace. A record you are not a party to answers **404**, not 403, so its existence is not revealed.

Roles and permissions are seeded from `RoleCatalog` (`src/Partnerly.Domain/RoleCatalog.cs`): brands and agencies have owner, manager, content, finance and viewer roles; creators have owner.

## 10. Principal business workflows

| Workflow | Controller → service | Main tables |
| --- | --- | --- |
| Create / publish a campaign | `CampaignsController.Create` → `CampaignService.CreateAsync` | `Campaigns` |
| Apply to a campaign | `CampaignsController.Apply` → `PartnershipService.ApplyAsync` | `Proposals`, `OfferVersions`, `OfferDeliverables` |
| Counteroffer / accept | `PartnershipsController.Counter` / `Accept` → `PartnershipService.CounterAsync` / `AcceptAsync` | `OfferVersions`, `Collaborations`, `Agreements`, `Deliverables`, `PaymentObligations` |
| Submit and review content | `CollaborationsController.Submit` / review → `ContentService` | `Submissions`, `ContentReviews`, `Publications` |
| Report and confirm a payment | `PaymentsController` → `PaymentService` | `PaymentReports`, `PaymentReportDecisions` |
| Complete or cancel | `CollaborationsController` → `CompletionService` | `CompletionDecisions`, `CancellationRequests`, `Reviews` |
| Agency acts for a client | `ClientsController`, `AccessController` → `MandateService`, `AgencyService` | `Mandates`, `MandateVersions`, `MandatePermissions`, `ClientAssignments` |
| Moderation and governance | `ModerationController`, `GovernanceController` → `CaseService`, `GovernanceService` | `ModerationCases`, `GovernanceDecisions`, `AuditEntries` |

Sequence diagrams: [campaign creation](diagrams/rendered/seq-campaign-creation.svg), [negotiation and acceptance](diagrams/rendered/seq-proposal-negotiation.svg).

## 11. One complete request, end to end: accepting an offer

The creator clicks **Accept terms** on `/Partnerships/Details/{id}`.

1. **Browser** — the Razor form posts `version`, `revision` and the antiforgery token: `POST /Partnerships/Accept/e004…`.
2. **Pipeline** — antiforgery is validated globally; `UseAuthentication` reads the cookie; `ActorContextMiddleware` builds the `ActorContext` (Lina Studio, role `owner`, permissions incl. `proposal.accept`).
3. **Routing** — `{controller}/{action}/{id}` selects `PartnershipsController.Accept(Guid id, int version, int revision)`.
4. **Authorization** — `[RequirePermission(Permissions.ProposalAccept)]` is checked against the actor.
5. **Controller** (`src/Partnerly.Web/Controllers/PartnershipsController.cs`):
   ```csharp
   var result = await deals.AcceptAsync(Actor, id, version, revision);
   return After(result, () => result.Succeeded ? RedirectToAction("Details", "Collaborations", new { id }) : Back(id, Origin.Proposal));
   ```
6. **Application service** — `PartnershipService.AcceptAsync` loads the proposal *only if the actor's workspace is a party* (else `NotFound`), re-checks `proposal.accept`, compares `revision` (else `Conflict`), opens a transaction, locks both workspaces and checks both plans.
7. **Domain** — `proposal.Accept(actor.Workspace, version, now)` enforces "the author cannot accept" and "only the latest version"; `AgreementFactory.Accept` creates the collaboration, agreement, deliverables and obligations.
8. **EF Core** — the service adds those objects plus a notification and two audit entries, then calls `SaveChangesAsync()`. EF Core generates `UPDATE "Proposals" … WHERE "Id" = @id AND "Revision" = @old` (concurrency check) and the `INSERT`s.
9. **PostgreSQL** — the unique indexes (`Agreements.ProposalId`, `OfferVersionId`) and the append-only triggers guarantee that a concurrent second accept fails; the service turns that `DbUpdateException` into a `Conflict`. The transaction commits.
10. **Back to the browser** — `Result.Ok("Agreement accepted…")` becomes a flash message and a `302` redirect to `/Collaborations/Details/{id}`; the browser `GET`s that page, `CollaborationsController` asks `CollaborationService` for a read model and Razor renders the collaboration workspace.

The same flow is exercised automatically by the HTTP tests in `tests/Partnerly.Web.Tests`.

## 12. Tests

| Project | What it proves |
| --- | --- |
| `tests/Partnerly.Domain.Tests` (24 tests) | Stage machine, invitations, role rules — no database |
| `tests/Partnerly.Application.Tests` (257 tests) | Each service with allowed and denied cases, concurrency races, append-only triggers, migrations Up → Down → Up, on a throwaway PostgreSQL database |
| `tests/Partnerly.Web.Tests` (159 tests) | The real app in memory: routing conventions, authentication, MFA, CSRF, headers, permissions, complete partnership/payment/agency flows |

Commands and the latest verified run are in the [README](../README.md#build-and-tests).
