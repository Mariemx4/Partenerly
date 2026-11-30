using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>Step C4: agency team, client assignments, invitations carrying client mandates, and the permission model.</summary>
public sealed class V3TeamTests(World w) : IClassFixture<World>
{
    private Task<T> T<T>(Func<TeamService, Task<T>> f) => w.Call(f);
    private Task<T> M<T>(Func<MandateService, Task<T>> f) => w.Call(f);
    private static Guid Role(WorkspaceType type, string code) => RoleCatalog.Roles.Single(r => r.WorkspaceType == type && r.Code == code).Id;

    private sealed record Client(ActorContext Owner, Guid MandateId, Guid ClientId, string Name);

    private async Task<Client> ClientAsync(ActorContext? agency = null)
    {
        agency ??= w.Agency;
        var email = $"cl{Guid.NewGuid():N}@example.test";
        var name = $"Client {Guid.NewGuid().ToString("N")[..5]}";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, WorkspaceType.Brand, name);
        var owner = await w.Db.ActorAsync(user, ws);
        Assert.True((await M(s => s.InviteAsync(agency, email, new MandateTerms(["campaigns", "proposals"], true, null, null, w.Today, null, null)))).Succeeded);
        var m = (await M(s => s.ClientPageAsync(owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.AnswerAsync(owner, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Succeeded);
        return new Client(owner, m.Id, ws, name);
    }

    private async Task RevokeAsync(Client c)
    {
        var m = (await M(s => s.ClientPageAsync(c.Owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.RevokeAsync(c.Owner, m.Id, m.Revision, true))).Succeeded);
    }

    private async Task<(Guid User, Guid Membership)> MemberAsync(string role)
    {
        var user = await w.Db.CreateUserAsync($"{role}{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(user, w.Agency.Workspace, WorkspaceType.Agency, role);
        return (user, await w.Db.Data(d => d.Memberships.Where(m => m.UserId == user).Select(m => m.Id).SingleAsync()));
    }

    private Task<bool> ActsFor(Guid user, Guid client) =>
        w.Db.ActorAsync(user, w.Agency.Workspace, client).ContinueWith(t => t.Result.IsDelegated && t.Result.WorkspaceId == client);

    [Fact]
    public async Task Owner_assigns_and_unassigns_and_access_follows_on_the_next_request()
    {
        var a = await ClientAsync();
        var b = await ClientAsync();
        var (user, membership) = await MemberAsync("account_manager");
        Assert.False(await ActsFor(user, a.ClientId));

        Assert.True((await T(s => s.SetAssignmentsAsync(w.Agency, membership, [a.MandateId, b.MandateId]))).Succeeded);
        Assert.True(await ActsFor(user, a.ClientId));
        var page = (await T(s => s.GetAsync(w.Agency))).Value!;
        var row = page.Members.Single(m => m.MembershipId == membership);
        Assert.Equal(new[] { a.Name, b.Name }.Order(), row.Clients.Select(c => c.Name).Order());
        Assert.True(row.CanManage);
        Assert.False(page.Members.Single(m => m.IsYou).CanManage); // the owner row has no "Manage"

        Assert.True((await T(s => s.SetAssignmentsAsync(w.Agency, membership, [b.MandateId]))).Succeeded);
        Assert.False(await ActsFor(user, a.ClientId));
        Assert.True(await ActsFor(user, b.ClientId));
        var log = await w.Db.Data(d => d.AuditEntries.Where(e => e.EntityId == membership.ToString()).Select(e => e.Action).ToListAsync());
        Assert.Equal(2, log.Count(x => x == AuditActions.ClientAssigned));
        Assert.Single(log, x => x == AuditActions.ClientUnassigned);

        // Re-assigning reactivates the same row; owners never need assignments.
        Assert.True((await T(s => s.SetAssignmentsAsync(w.Agency, membership, [a.MandateId, b.MandateId]))).Succeeded);
        Assert.True(await ActsFor(user, a.ClientId));
        var ownerMembership = w.Agency.MembershipId!.Value;
        Assert.Equal(ResultStatus.ValidationFailed, (await T(s => s.SetAssignmentsAsync(w.Agency, ownerMembership, [a.MandateId]))).Status);
    }

    [Fact]
    public async Task Cannot_assign_a_mandate_of_another_agency_or_a_revoked_one()
    {
        var (otherUser, otherAgency) = await w.Db.CreateOwnerAsync($"oa{Guid.NewGuid():N}@example.test", WorkspaceType.Agency, "Other Agency");
        var foreign = await ClientAsync(await w.Db.ActorAsync(otherUser, otherAgency));
        var revoked = await ClientAsync();
        await RevokeAsync(revoked);
        var (user, membership) = await MemberAsync("viewer");

        Assert.Equal(ResultStatus.NotFound, (await T(s => s.SetAssignmentsAsync(w.Agency, membership, [foreign.MandateId]))).Status);
        Assert.Equal(ResultStatus.NotFound, (await T(s => s.SetAssignmentsAsync(w.Agency, membership, [revoked.MandateId]))).Status);
        Assert.Equal(ResultStatus.NotFound, (await T(s => s.InviteAsync(w.Agency,
            new InviteMemberRequest($"x{Guid.NewGuid():N}@example.test", Role(WorkspaceType.Agency, "viewer"), [foreign.MandateId])))).Status);
        Assert.False(await w.Db.Data(d => d.ClientAssignments.AnyAsync(a => a.MembershipId == membership)));
        Assert.False(await ActsFor(user, foreign.ClientId));
        // A member of another agency is not visible either.
        var otherOwner = await w.Db.Data(d => d.Memberships.Where(m => m.WorkspaceId == otherAgency).Select(m => m.Id).SingleAsync());
        Assert.Equal(ResultStatus.NotFound, (await T(s => s.SetAssignmentsAsync(w.Agency, otherOwner, []))).Status);
        Assert.DoesNotContain((await T(s => s.GetAsync(w.Agency))).Value!.AssignableClients, c => c.MandateId == revoked.MandateId);
    }

    [Theory]
    [InlineData("account_manager")]
    [InlineData("content_manager")]
    [InlineData("finance")]
    [InlineData("viewer")]
    public async Task Non_owner_roles_cannot_open_the_team_invite_or_assign(string role)
    {
        var c = await ClientAsync();
        var (user, membership) = await MemberAsync(role);
        var actor = await w.Db.ActorAsync(user, w.Agency.Workspace);
        Assert.Equal(ResultStatus.Forbidden, (await T(s => s.GetAsync(actor))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await T(s => s.SetAssignmentsAsync(actor, membership, [c.MandateId]))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await T(s => s.InviteAsync(actor,
            new InviteMemberRequest($"x{Guid.NewGuid():N}@example.test", Role(WorkspaceType.Agency, "viewer"), [c.MandateId])))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await T(s => s.ChangeRoleAsync(actor, membership, Role(WorkspaceType.Agency, "owner")))).Status);
        Assert.False(await ActsFor(user, c.ClientId));
    }

    [Fact]
    public async Task Owner_role_and_roles_of_another_workspace_type_are_never_invited()
    {
        var email = $"x{Guid.NewGuid():N}@example.test";
        Assert.Equal(ResultStatus.ValidationFailed, (await T(s => s.InviteAsync(w.Agency, new InviteMemberRequest(email, Role(WorkspaceType.Agency, "owner"))))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await T(s => s.InviteAsync(w.Agency, new InviteMemberRequest(email, Role(WorkspaceType.Brand, "viewer"))))).Status);
        var page = (await T(s => s.GetAsync(w.Agency))).Value!;
        Assert.DoesNotContain(page.InvitableRoles, r => r.Code == RoleCatalog.OwnerCode);
        Assert.DoesNotContain(page.AssignableRoles, r => r.Code == RoleCatalog.OwnerCode);
        // A brand member without team permissions cannot grant anything (no role with permissions they lack).
        Assert.Equal(ResultStatus.Forbidden, (await T(s => s.InviteAsync(w.BrandMarketing, new InviteMemberRequest(email, Role(WorkspaceType.Brand, "viewer"))))).Status);
        // Client mandates are an agency concept: a brand cannot attach one to an invitation.
        var c = await ClientAsync();
        Assert.Equal(ResultStatus.Forbidden, (await T(s => s.InviteAsync(w.Brand, new InviteMemberRequest(email, Role(WorkspaceType.Brand, "viewer"), [c.MandateId])))).Status);
    }

    [Fact]
    public async Task Invitation_mandates_become_assignments_only_while_still_active()
    {
        var keep = await ClientAsync();
        var gone = await ClientAsync();
        var email = $"inv{Guid.NewGuid():N}@example.test";
        var user = await w.Db.CreateUserAsync(email);
        var issued = await T(s => s.InviteAsync(w.Agency, new InviteMemberRequest(email, Role(WorkspaceType.Agency, "account_manager"), [keep.MandateId, gone.MandateId])));
        Assert.True(issued.Succeeded);
        var pending = (await T(s => s.GetAsync(w.Agency))).Value!.Invitations.Single(i => i.Email == Invitation.NormalizeEmail(email));
        Assert.Equal(2, pending.Clients.Count);

        await RevokeAsync(gone);
        Assert.True((await T(s => s.AcceptAsync(user, issued.Value!.Token, "127.0.0.1"))).Succeeded);
        Assert.True(await ActsFor(user, keep.ClientId));
        Assert.False(await ActsFor(user, gone.ClientId));
        var rows = await w.Db.Data(d => d.ClientAssignments.Where(a => a.AgencyId == w.Agency.Workspace
            && d.Memberships.Any(m => m.Id == a.MembershipId && m.UserId == user)).Select(a => a.MandateId).ToListAsync());
        Assert.Equal([keep.MandateId], rows);
    }

    [Fact]
    public async Task Revoking_the_mandate_or_removing_the_member_ends_access_on_the_next_request()
    {
        var c = await ClientAsync();
        var (user, membership) = await MemberAsync("content_manager");
        Assert.True((await T(s => s.SetAssignmentsAsync(w.Agency, membership, [c.MandateId]))).Succeeded);
        Assert.True(await ActsFor(user, c.ClientId));
        await RevokeAsync(c);
        Assert.False(await ActsFor(user, c.ClientId));
        // The assignment row is history; it is not deleted.
        Assert.True(await w.Db.Data(d => d.ClientAssignments.AnyAsync(a => a.MembershipId == membership && a.MandateId == c.MandateId)));

        var d2 = await ClientAsync();
        var (user2, membership2) = await MemberAsync("viewer");
        Assert.True((await T(s => s.SetAssignmentsAsync(w.Agency, membership2, [d2.MandateId]))).Succeeded);
        Assert.True((await T(s => s.RevokeAsync(w.Agency, membership2))).Succeeded);
        Assert.False(await ActsFor(user2, d2.ClientId));
        Assert.False(await w.Db.Data(d => d.ClientAssignments.AnyAsync(a => a.MembershipId == membership2 && a.Active)));
    }

    [Fact]
    public async Task Team_stays_the_agency_team_while_acting_for_a_client()
    {
        var c = await ClientAsync();
        var scoped = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, c.ClientId);
        Assert.True(scoped.IsDelegated);
        Assert.False(scoped.Has(Permissions.TeamInvite)); // never delegable
        var page = (await T(s => s.GetAsync(scoped))).Value!;
        Assert.True(page.IsAgency);
        Assert.Contains(page.Members, m => m.UserId == w.Agency.UserId);
        Assert.DoesNotContain(page.Members, m => m.UserId == c.Owner.UserId);
        // An invitation sent from client scope joins the agency, never the client.
        var email = $"sc{Guid.NewGuid():N}@example.test";
        Assert.True((await T(s => s.InviteAsync(scoped, new InviteMemberRequest(email, Role(WorkspaceType.Agency, "viewer"))))).Succeeded);
        Assert.Equal(w.Agency.Workspace, await w.Db.Data(d => d.Invitations.Where(i => i.Email == Invitation.NormalizeEmail(email)).Select(i => i.WorkspaceId).SingleAsync()));
    }

    [Fact]
    public void Permission_model_is_computed_from_the_role_catalog()
    {
        var agency = TeamService.Model(WorkspaceType.Agency);
        var roles = RoleCatalog.Roles.Where(r => r.WorkspaceType == WorkspaceType.Agency).ToList();
        Assert.Equal(roles.Select(r => r.Name), agency.Roles);
        Assert.All(agency.Rows, r => Assert.Equal(roles.Count, r.Cells.Count));
        string Cell(PermissionModel m, string function, string role) => m.Rows.Single(r => r.Function == function).Cells[m.Roles.ToList().IndexOf(role)];
        Assert.All(agency.Rows, r => Assert.Equal("Yes", r.Cells[0])); // owner
        Assert.Equal("View", Cell(agency, "Campaigns", "Viewer"));
        Assert.Equal("—", Cell(agency, "Finance", "Viewer"));
        Assert.Equal("Yes", Cell(agency, "Finance", "Finance"));
        Assert.Equal("—", Cell(agency, "Client assignments", "Account Manager"));
        var brand = TeamService.Model(WorkspaceType.Brand);
        Assert.DoesNotContain(brand.Rows, r => r.Function == "Client assignments");
        Assert.Equal("—", Cell(brand, "Finance", "Marketing Manager"));
    }
}

public sealed class V3TeamMigrationTests(World w) : IClassFixture<World>
{
    private async Task<long> Count(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Invitation_mandates_table_is_added_up_down_up_keeping_invitations_and_mandates()
    {
        Assert.True((await w.Call<MandateService, Result>(s => s.InviteAsync(w.Agency, w.BrandEmail,
            new MandateTerms(["campaigns"], true, null, null, w.Today, null, null)))).Succeeded);
        Assert.True((await w.Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(w.Agency,
            new InviteMemberRequest($"m{Guid.NewGuid():N}@example.test", RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Agency && r.Code == "viewer").Id)))).Succeeded);
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_InvitationMandates")).Last();
        await migrator.MigrateAsync(previous);
        Assert.Equal(0L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'InvitationMandates'"""));
        Assert.Equal(1L, await Count("""SELECT count(*) FROM "Mandates" """));
        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(1L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'InvitationMandates'"""));
        Assert.Equal(1L, await Count("""SELECT count(*) FROM "Mandates" """));
        Assert.True(await Count("""SELECT count(*) FROM "Invitations" """) >= 1);
    }
}
