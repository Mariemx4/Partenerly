using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step C1: mandates between an agency and a brand or creator client.</summary>
public sealed class V3MandateTests(World w) : IClassFixture<World>
{
    private static ActorContext Without(ActorContext actor, string permission) =>
        actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };

    private Task<T> M<T>(Func<MandateService, Task<T>> f) => w.Call(f);

    private MandateTerms Terms(params string[] caps) =>
        new(caps.Length == 0 ? ["campaigns", "proposals", "messages"] : caps, true, 10m, 250m, w.Today, null, "Hello");

    /// <summary>A fresh brand (owner) so each test has its own client.</summary>
    private async Task<(ActorContext Owner, string Email)> NewClientAsync(WorkspaceType type = WorkspaceType.Brand)
    {
        var email = $"client{Guid.NewGuid():N}@example.test";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, type, "Client " + Guid.NewGuid().ToString("N")[..4]);
        return (await w.Db.ActorAsync(user, ws), email);
    }

    private async Task<MandateDto> ClientMandate(ActorContext client, Guid? agency = null) =>
        (await M(s => s.ClientPageAsync(client))).Value!.Mandates.First(m => m.AgencyId == (agency ?? w.Agency.Workspace));

    private async Task<MandateDto> InvitedAsync(ActorContext client, string email, ActorContext? agency = null, MandateTerms? terms = null)
    {
        Assert.True((await M(s => s.InviteAsync(agency ?? w.Agency, email, terms ?? Terms()))).Succeeded);
        return await ClientMandate(client, (agency ?? w.Agency).Workspace);
    }

    private Task<Result> Answer(ActorContext client, MandateDto m, MandateAnswer answer = MandateAnswer.Accepted, bool confirm = true, int? version = null) =>
        M(s => s.AnswerAsync(client, m.Id, version ?? m.Pending!.VersionNo, m.Revision, answer, confirm));

    [Fact]
    public async Task Only_an_agency_with_mandate_manage_invites_and_the_answer_never_reveals_a_workspace()
    {
        var (client, email) = await NewClientAsync();
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.InviteAsync(w.Brand, email, Terms()))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.InviteAsync(Without(w.Agency, Permissions.MandateManage), email, Terms()))).Status);
        var unknown = await M(s => s.InviteAsync(w.Agency, "nobody@example.test", Terms()));
        var known = await M(s => s.InviteAsync(w.Agency, email, Terms()));
        var agencyItself = await M(s => s.InviteAsync(w.Agency, w.AgencyEmail, Terms()));
        Assert.All(new[] { unknown, known, agencyItself }, r => Assert.Equal((ResultStatus.Ok, MandateService.InviteMessage), (r.Status, r.Message)));
        Assert.True((await M(s => s.InviteAsync(w.Agency, email, Terms()))).Succeeded); // repeat: no second mandate
        Assert.Single((await M(s => s.ClientPageAsync(client))).Value!.Mandates);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.InviteAsync(w.Agency, email, Terms("everything")))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.InviteAsync(w.Agency, email, Terms() with { CommissionPct = 120m }))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.InviteAsync(w.Agency, email, Terms() with { EndsOn = w.Today }))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.InviteAsync(w.Agency, email, Terms() with { Capabilities = [] }))).Status);
    }

    [Fact]
    public async Task Only_a_direct_client_member_with_mandate_manage_authorizes_with_the_confirm_box()
    {
        var (client, email) = await NewClientAsync();
        var m = await InvitedAsync(client, email);
        Assert.Equal(("Invitation pending", 1), (m.StatusLabel, m.Pending!.VersionNo));
        Assert.Equal(ResultStatus.Forbidden, (await Answer(Without(client, Permissions.MandateManage), m)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Answer(w.Agency, m)).Status);      // the agency never accepts its own mandate
        Assert.Equal(ResultStatus.NotFound, (await Answer(w.Brand, m)).Status);        // another brand
        Assert.Equal(ResultStatus.ValidationFailed, (await Answer(client, m, confirm: false)).Status);
        Assert.Equal(ResultStatus.Conflict, (await Answer(client, m, version: 2)).Status);
        Assert.Equal(ResultStatus.Conflict, (await M(s => s.AnswerAsync(client, m.Id, 1, m.Revision + 3, MandateAnswer.Accepted, true))).Status);
        Assert.True((await Answer(client, m)).Succeeded);
        m = await ClientMandate(client);
        Assert.Equal(("Authorized", MandateStatus.Active, true), (m.StatusLabel, m.Status, m.Usable));
        Assert.Equal(["campaigns", "proposals", "messages"], m.Active!.Capabilities);
        // Answering again is stale.
        Assert.Equal(ResultStatus.Conflict, (await M(s => s.AnswerAsync(client, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Status);
        var agencySide = (await M(s => s.AgencyPageAsync(w.Agency))).Value!.Mandates.Single(x => x.Id == m.Id);
        Assert.Equal("Authorized", agencySide.StatusLabel);
        Assert.False(agencySide.CanAnswer);
    }

    [Fact]
    public async Task The_person_who_proposed_terms_cannot_authorize_them_even_as_a_client_owner()
    {
        var (client, email) = await NewClientAsync();
        await w.Db.AddMemberAsync(w.Agency.UserId, client.Workspace, WorkspaceType.Brand, "owner");
        var m = await InvitedAsync(client, email);
        var sameUser = await w.Db.ActorAsync(w.Agency.UserId, client.Workspace);
        Assert.Equal(ResultStatus.Forbidden, (await Answer(sameUser, m)).Status);
        Assert.True((await Answer(client, m)).Succeeded);
    }

    [Fact]
    public async Task Declining_ends_a_new_mandate_and_a_new_invitation_is_possible()
    {
        var (client, email) = await NewClientAsync(WorkspaceType.Creator);
        var m = await InvitedAsync(client, email, terms: Terms("proposals", "messages"));
        Assert.True((await Answer(client, m, MandateAnswer.Declined)).Succeeded);
        Assert.Equal(MandateStatus.Declined, (await ClientMandate(client)).Status);
        Assert.True((await M(s => s.InviteAsync(w.Agency, email, Terms()))).Succeeded);
        var all = (await M(s => s.ClientPageAsync(client))).Value!.Mandates;
        Assert.Equal(2, all.Count);
        Assert.Single(all, x => x.Status == MandateStatus.Pending);
    }

    [Fact]
    public async Task A_client_has_one_active_agency_and_two_simultaneous_accepts_have_one_winner()
    {
        var (client, email) = await NewClientAsync();
        var (otherUser, otherAgency) = await w.Db.CreateOwnerAsync($"ag{Guid.NewGuid():N}@example.test", WorkspaceType.Agency, "Second Agency");
        var other = await w.Db.ActorAsync(otherUser, otherAgency);
        var first = await InvitedAsync(client, email);
        var second = await InvitedAsync(client, email, other);
        var results = await Task.WhenAll(Task.Run(() => Answer(client, first)), Task.Run(() => Answer(client, second)));
        Assert.Single(results, r => r.Succeeded);
        Assert.Equal(1, await w.Db.Data(d => d.Mandates.CountAsync(x => x.ClientId == client.Workspace && x.Status == MandateStatus.Active)));
        var loser = results[0].Succeeded ? await ClientMandate(client, otherAgency) : await ClientMandate(client);
        Assert.Equal(ResultStatus.ValidationFailed, (await Answer(client, loser)).Status);
    }

    [Fact]
    public async Task Changed_terms_are_a_new_version_the_old_one_stays_active_until_accepted()
    {
        var (client, email) = await NewClientAsync();
        var m = await InvitedAsync(client, email);
        Assert.True((await Answer(client, m)).Succeeded);
        m = (await M(s => s.AgencyPageAsync(w.Agency))).Value!.Mandates.Single(x => x.Id == m.Id);
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.RequestChangesAsync(client, m.Id, m.Revision, Terms("finance")))).Status);
        Assert.Equal(ResultStatus.NotFound, (await M(s => s.RequestChangesAsync(w.Outsider with { WorkspaceType = WorkspaceType.Agency }, m.Id, m.Revision, Terms("finance")))).Status);
        Assert.True((await M(s => s.RequestChangesAsync(w.Agency, m.Id, m.Revision, Terms("campaigns", "proposals", "finance")))).Succeeded);
        m = (await M(s => s.AgencyPageAsync(w.Agency))).Value!.Mandates.Single(x => x.Id == m.Id);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.RequestChangesAsync(w.Agency, m.Id, m.Revision, Terms("reports")))).Status);
        var c = await ClientMandate(client);
        Assert.Equal((1, 2), (c.Active!.VersionNo, c.Pending!.VersionNo));
        Assert.DoesNotContain("finance", c.Active.Capabilities);
        // Declining the change keeps version 1.
        Assert.True((await Answer(client, c, MandateAnswer.Declined)).Succeeded);
        c = await ClientMandate(client);
        Assert.Equal((MandateStatus.Active, 1, (MandateVersionDto?)null), (c.Status, c.Active!.VersionNo, c.Pending));
        // A third version is accepted and supersedes version 1.
        m = (await M(s => s.AgencyPageAsync(w.Agency))).Value!.Mandates.Single(x => x.Id == m.Id);
        Assert.True((await M(s => s.RequestChangesAsync(w.Agency, m.Id, m.Revision, Terms("campaigns", "finance")))).Succeeded);
        c = await ClientMandate(client);
        Assert.True((await Answer(client, c)).Succeeded);
        c = await ClientMandate(client);
        Assert.Equal(3, c.Active!.VersionNo);
        Assert.True(c.Versions.Single(v => v.VersionNo == 1).IsSuperseded);
        Assert.Equal(MandateAnswer.Declined, c.Versions.Single(v => v.VersionNo == 2).Answer);
    }

    [Fact]
    public async Task Revoking_needs_the_confirm_box_and_keeps_the_history()
    {
        var (client, email) = await NewClientAsync();
        var m = await InvitedAsync(client, email);
        Assert.True((await Answer(client, m)).Succeeded);
        m = await ClientMandate(client);
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.RevokeAsync(w.Agency, m.Id, m.Revision, true))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.RevokeAsync(client, m.Id, m.Revision, false))).Status);
        Assert.True((await M(s => s.RevokeAsync(client, m.Id, m.Revision, true))).Succeeded);
        m = await ClientMandate(client);
        Assert.Equal((MandateStatus.Revoked, false, 1), (m.Status, m.Usable, m.Versions.Count));
        Assert.NotNull(m.RevokedUtc);
        Assert.Contains(await w.Db.Data(d => d.AuditEntries.Where(a => a.EntityId == m.Id.ToString()).Select(a => a.Action).ToListAsync()), a => a == AuditActions.MandateRevoked);
    }

    [Fact]
    public async Task Terms_end_on_their_end_date()
    {
        var (client, email) = await NewClientAsync();
        var m = await InvitedAsync(client, email, terms: Terms() with { EndsOn = w.Today.AddDays(3) });
        Assert.True((await Answer(client, m)).Succeeded);
        Assert.True((await ClientMandate(client)).Usable);
        // The shared test clock only moves forward; other tests use dates relative to it.
        w.Db.Clock.Advance(TimeSpan.FromDays(4));
        var expired = await ClientMandate(client);
        Assert.Equal(("Expired", false), (expired.StatusLabel, expired.Usable));
    }

    [Fact]
    public async Task Versions_permissions_and_answers_are_append_only()
    {
        var (client, email) = await NewClientAsync();
        var m = await InvitedAsync(client, email);
        Assert.True((await Answer(client, m)).Succeeded);
        var version = m.Pending!.Id;
        foreach (var sql in new[]
        {
            $"""UPDATE "MandateVersions" SET "RequiresApproval" = false WHERE "Id" = '{version}'""",
            $"""INSERT INTO "MandatePermissions" ("VersionId","PermissionCode") VALUES ('{version}','payment.confirm')""",
            $"""DELETE FROM "MandatePermissions" WHERE "VersionId" = '{version}'""",
            $"""UPDATE "MandateDecisions" SET "Answer" = 'declined' WHERE "VersionId" = '{version}'""",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.MessageText);
        }
    }

    [Fact]
    public void Effective_permissions_are_role_and_mandate_and_delegable_only()
    {
        var role = RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Agency && r.Code == "account_manager").Permissions;
        var mandate = MandateRules.Capabilities.Where(c => c.Key is "campaigns" or "finance").SelectMany(c => c.Codes).Append(Permissions.TeamManage);
        var effective = MandateRules.Effective(role, mandate);
        Assert.Contains(Permissions.CampaignCreate, effective);
        Assert.DoesNotContain(Permissions.FinanceRead, effective);   // the account manager role has no finance
        Assert.DoesNotContain(Permissions.TeamManage, effective);    // never delegable
        Assert.DoesNotContain(Permissions.ProposalSend, effective);  // not in the mandate
        Assert.DoesNotContain(Permissions.PaymentConfirm, MandateRules.Delegable);
        Assert.DoesNotContain(Permissions.CollaborationComplete, MandateRules.Delegable);
        Assert.DoesNotContain(Permissions.MandateManage, MandateRules.Delegable);
    }
}
