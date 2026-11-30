using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>Legacy fixture: a database at the last pre-V0 migration, filled with one-account-per-profile data.</summary>
public sealed class LegacyDb : IAsyncLifetime
{
    public const string LastLegacyMigration = "20261126141218_WorkspaceAccess";
    public static readonly Guid Brand = Guid.Parse("10370000-0000-4000-8000-000000000001");
    public static readonly Guid Creator = Guid.Parse("10370000-0000-4000-8000-000000000002");
    public static readonly Guid Agency = Guid.Parse("10370000-0000-4000-8000-000000000004");
    public static readonly Guid Campaign = Guid.Parse("10370000-0000-4000-8000-000000000006");
    public static readonly Guid Proposal = Guid.Parse("10370000-0000-4000-8000-000000000009");
    public TestDb Db { get; } = new() { Migrate = false };

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        await using var scope = Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        await context.GetService<IMigrator>().MigrateAsync(LastLegacyMigration);
        await using var conn = new NpgsqlConnection(Db.ConnectionString);
        await conn.OpenAsync();
        var sql = $"""
            INSERT INTO "AspNetUsers" ("Id","UserName","NormalizedUserName","Email","NormalizedEmail","EmailConfirmed","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount")
            VALUES ('{Brand}','b@x.test','B@X.TEST','b@x.test','B@X.TEST',true,false,false,true,0),
                   ('{Creator}','c@x.test','C@X.TEST','c@x.test','C@X.TEST',true,false,false,true,0),
                   ('{Agency}','a@x.test','A@X.TEST','a@x.test','A@X.TEST',true,false,false,true,0);
            INSERT INTO "Profiles" ("Id","Name","Kind","City","Specialty","Bio","Photo","Listed","HiddenByModerator")
            VALUES ('{Brand}','Maison Bloom','Brand','Tunis','Skincare','Bio',NULL,true,false),
                   ('{Creator}','Lina Studio','Creator','La Marsa','Beauty','Bio','/images/skincare.jpg',true,false),
                   ('{Agency}','Grain Collective','Agency','Tunis','Food','Bio',NULL,false,true);
            INSERT INTO "Campaigns" ("Id","OwnerId","Title","Brief","Budget","Deadline","IsOpen") VALUES ('{Campaign}','{Brand}','Winter','Brief',1450,'2026-12-31',true);
            INSERT INTO "Proposals" ("Id","CampaignId","CreatorId","Pitch","Fee","Stage","Delivery","CreatedUtc","Revision","Transfer","OwnerMadeLatestOffer")
            VALUES ('{Proposal}','{Campaign}','{Creator}','Pitch',1200,'Completed',NULL,now(),3,'Reported',false);
            INSERT INTO "OfferVersions" ("ProposalId","AuthorId","Scope","Fee","CreatedUtc") VALUES ('{Proposal}','{Creator}','Pitch',1200,now());
            INSERT INTO "Messages" ("ProposalId","SenderId","Body","SentUtc") VALUES ('{Proposal}','{Brand}','Hello',now());
            INSERT INTO "Notifications" ("RecipientId","ProposalId","Text","IsRead","CreatedUtc") VALUES ('{Creator}','{Proposal}','Accepted',false,now());
            INSERT INTO "Meetings" ("ProposalId","Subject","StartsUtc") VALUES ('{Proposal}','Kick-off',now());
            INSERT INTO "Reviews" ("ProposalId","AuthorId","SubjectId","Stars","Comment") VALUES ('{Proposal}','{Brand}','{Creator}',5,'Great');
            INSERT INTO "Grants" ("Id","OwnerId","DelegateId","Kind","Accepted") VALUES (gen_random_uuid(),'{Brand}','{Agency}','Agency',true);
            INSERT INTO "AspNetRoles" ("Id","Name","NormalizedName") VALUES (gen_random_uuid(),'Moderator','MODERATOR');
            INSERT INTO "AspNetUserRoles" ("UserId","RoleId") SELECT '{Agency}', "Id" FROM "AspNetRoles" WHERE "NormalizedName"='MODERATOR';
            """;
        await using (var cmd = new NpgsqlCommand(sql, conn)) await cmd.ExecuteNonQueryAsync();
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Db.DisposeAsync();
}

public sealed class MigrationTests(LegacyDb legacy) : IClassFixture<LegacyDb>
{
    private TestDb Db => legacy.Db;

    [Fact]
    public async Task Each_profile_becomes_a_workspace_with_an_active_owner_membership()
    {
        var rows = await Db.Data(d => d.Memberships.Include(m => m.Role).Include(m => m.Workspace)
            .OrderBy(m => m.Workspace.Name).ToListAsync());
        Assert.Equal(3, rows.Count);
        Assert.All(rows, m =>
        {
            Assert.Equal(m.WorkspaceId, m.UserId);
            Assert.Equal(MembershipStatus.Active, m.Status);
            Assert.True(m.Role.IsOwner);
            Assert.Equal(m.Workspace.Type, m.Role.WorkspaceType);
        });
        var workspaces = await Db.Data(d => d.Workspaces.OrderBy(w => w.Name).ToListAsync());
        Assert.Equal([WorkspaceType.Agency, WorkspaceType.Creator, WorkspaceType.Brand], workspaces.Select(w => w.Type));
        var agency = workspaces[0];
        Assert.True(agency.HiddenByModerator);
        Assert.False(agency.Listed);
        Assert.Equal(LegacyDb.Agency, agency.CreatedBy);
    }

    [Fact]
    public async Task Business_records_keep_pointing_at_the_same_workspaces()
    {
        var campaign = await Db.Data(d => d.Campaigns.Include(c => c.Owner).SingleAsync());
        Assert.Equal("Maison Bloom", campaign.Owner.Name);
        Assert.Equal("TND", campaign.Currency);
        var proposal = await Db.Data(d => d.Proposals.Include(p => p.Creator).SingleAsync());
        Assert.Equal("Lina Studio", proposal.Creator.Name);
        // V2a: the completed V1 deal is an accepted proposal with a completed collaboration; its reported transfer is kept.
        Assert.Equal(DealStage.Accepted, proposal.Stage);
        Assert.Equal(3, proposal.Revision);
        Assert.Equal(CollaborationStatus.Completed, await Db.Data(d => d.Collaborations.Where(c => c.Id == proposal.Id).Select(c => c.Status).SingleAsync()));
        var obligation = await Db.Data(d => d.Obligations.SingleAsync());
        Assert.Equal((ObligationKind.Balance, ObligationStatus.Reported, proposal.Fee), (obligation.Kind, obligation.Status, obligation.Amount));
        Assert.Equal(LegacyDb.Brand, await Db.Data(d => d.Messages.Select(m => m.SenderId).SingleAsync()));
        Assert.Equal(LegacyDb.Creator, await Db.Data(d => d.Notifications.Select(n => n.RecipientId).SingleAsync()));
        Assert.Equal(LegacyDb.Creator, await Db.Data(d => d.Reviews.Select(r => r.SubjectId).SingleAsync()));
        Assert.Equal(LegacyDb.Proposal, await Db.Data(d => d.Meetings.Select(m => m.CollaborationId).SingleAsync()));
        // V3: the accepted agency publishing grant became an active mandate (campaigns only, prior approval on).
        Assert.Empty(await Db.Data(d => d.Grants.ToListAsync()));
        var mandate = await Db.Data(d => d.Mandates.SingleAsync());
        Assert.Equal((LegacyDb.Agency, LegacyDb.Brand, MandateStatus.Active), (mandate.AgencyId, mandate.ClientId, mandate.Status));
        var codes = await Db.Data(d => d.MandatePermissions.Where(p => p.VersionId == mandate.ActiveVersionId).Select(p => p.PermissionCode).ToListAsync());
        Assert.Equal(["campaigns"], MandateRules.Granted(codes).Select(c => c.Key));
    }

    [Fact]
    public async Task Identity_moderators_become_platform_admins()
    {
        var admin = await Db.Data(d => d.PlatformAdmins.SingleAsync());
        Assert.Equal((LegacyDb.Agency, PlatformRole.Moderator, true), (admin.UserId, admin.Role, admin.Active));
        var remaining = await Db.Run(sp => sp.GetRequiredService<PartnerlyDbContext>().UserRoles.CountAsync());
        Assert.Equal(0, remaining);
        // The grant is kept; since V4a D1 it applies only to a two-factor sign-in.
        Assert.True((await Db.ActorAsync(LegacyDb.Agency, LegacyDb.Agency)).StaffMfaRequired);
    }

    [Fact]
    public async Task Migrated_owners_hold_the_seeded_owner_permissions()
    {
        var brand = await Db.ActorAsync(LegacyDb.Brand, LegacyDb.Brand);
        Assert.True(brand.Has(Permissions.CampaignCreate));
        Assert.False(brand.Has(Permissions.ApplicationSend));
        var creator = await Db.ActorAsync(LegacyDb.Creator, LegacyDb.Creator);
        Assert.True(creator.Has(Permissions.ApplicationSend));
        Assert.False(creator.Has(Permissions.CampaignCreate));
        Assert.False((await Db.ActorAsync(LegacyDb.Creator, LegacyDb.Brand)).HasWorkspace);
    }
}

public sealed class RoleCatalogTests(TestDb db) : IClassFixture<TestDb>
{
    private static string SeedSql()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Partnerly.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var candidates = new[] { "docs/architecture/02-database/002_seed_roles.sql" };
        var path = candidates.Select(c => Path.Combine(dir!.FullName, c)).First(File.Exists);
        return File.ReadAllText(path);
    }

    [Fact]
    public void Catalog_matches_the_planned_seed_file()
    {
        var sql = SeedSql();
        var permissions = Regex.Matches(sql, @"INSERT INTO permissions\(code,description\) VALUES \('([^']+)','([^']+)'\)")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();
        Assert.Equal(permissions, RoleCatalog.Permissions.Select(p => (p.Code, p.Description)));
        var roles = Regex.Matches(sql, @"VALUES \('(\w+)','(\w+)','([^']+)'\);\s*INSERT INTO role_permissions.*?p\.code IN \(([^)]*)\)", RegexOptions.Singleline)
            .Select(m => (Type: m.Groups[1].Value, Code: m.Groups[2].Value, Name: m.Groups[3].Value,
                Perms: Regex.Matches(m.Groups[4].Value, "'([^']+)'").Select(x => x.Groups[1].Value).Order().ToList())).ToList();
        Assert.Equal(11, roles.Count);
        foreach (var role in roles)
        {
            var def = RoleCatalog.Roles.Single(r => r.WorkspaceType.ToString().Equals(role.Type, StringComparison.OrdinalIgnoreCase) && r.Code == role.Code);
            Assert.Equal(role.Name, def.Name);
            Assert.Equal(role.Perms, def.Permissions.Order().ToList());
        }
    }

    [Fact]
    public async Task Migrations_seed_roles_and_permissions()
    {
        Assert.Equal(RoleCatalog.Permissions.Length, await db.Data(d => d.Permissions.CountAsync()));
        var roles = await db.Data(d => d.Roles.Include(r => r.Permissions).ToListAsync());
        Assert.Equal(RoleCatalog.Roles.Length, roles.Count);
        foreach (var def in RoleCatalog.Roles)
            Assert.Equal(def.Permissions.Order(), roles.Single(r => r.Id == def.Id).Permissions.Select(p => p.PermissionCode).Order());
    }
}
