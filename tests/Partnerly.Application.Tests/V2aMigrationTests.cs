using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V2a schema changes migrate Up → Down → Up with existing V1 deals kept (and turned into collaborations on Up).</summary>
public sealed class V2aMigrationTests : IAsyncLifetime
{
    private const string V1 = "20261127115916_CampaignDraftsAndRevision";
    private readonly TestDb db = new() { Migrate = false };

    public Task InitializeAsync() => db.InitializeAsync();
    public Task DisposeAsync() => db.DisposeAsync();

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<T> Scalar<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private const string Submitted = "30000000-0000-4000-8000-000000000010", Open = "30000000-0000-4000-8000-000000000011";

    private async Task AssertV2Shape()
    {
        Assert.Equal("Accepted", await Scalar<string>($"""SELECT "Stage" FROM "Proposals" WHERE "Id" = '{Submitted}'"""));
        Assert.Equal(2, await Scalar<int>($"""SELECT "VersionNo" FROM "Proposals" WHERE "Id" = '{Submitted}'"""));
        Assert.Equal("in_progress", await Scalar<string>($"""SELECT "Status" FROM "Collaborations" WHERE "Id" = '{Submitted}'"""));
        Assert.Equal("submitted", await Scalar<string>($"""SELECT "Status" FROM "Deliverables" WHERE "CollaborationId" = '{Submitted}'"""));
        Assert.Equal("reported", await Scalar<string>($"""SELECT "Status" FROM "PaymentObligations" WHERE "CollaborationId" = '{Submitted}'"""));
        Assert.Equal(640m, await Scalar<decimal>($"""SELECT "Amount" FROM "PaymentObligations" WHERE "CollaborationId" = '{Submitted}'"""));
        // The agreement points at the latest of the two kept versions.
        Assert.Equal(640m, await Scalar<decimal>($"""SELECT v."Fee" FROM "Agreements" a JOIN "OfferVersions" v ON v."Id" = a."OfferVersionId" WHERE a."CollaborationId" = '{Submitted}'"""));
        Assert.Equal("Two stills", await Scalar<string>($"""SELECT "Message" FROM "OfferVersions" WHERE "ProposalId" = '{Submitted}' AND "VersionNo" = 2"""));
        // An open offer stays a proposal, with no collaboration.
        Assert.Equal("Proposed", await Scalar<string>($"""SELECT "Stage" FROM "Proposals" WHERE "Id" = '{Open}'"""));
        Assert.Equal(0L, await Scalar<long>($"""SELECT count(*) FROM "Collaborations" WHERE "Id" = '{Open}'"""));
        Assert.Equal(3L, await Scalar<long>("""SELECT count(*) FROM "OfferVersions" """));
        // The V1 delivery link is submission v1, awaiting review; the column is gone from proposals.
        Assert.Equal("https://example.test/v1", await Scalar<string>($"""SELECT s."Link" FROM "Submissions" s JOIN "Deliverables" d ON d."Id" = s."DeliverableId" WHERE d."CollaborationId" = '{Submitted}' AND s."VersionNo" = 1"""));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM "ContentReviews" """));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.columns WHERE table_name = 'Proposals' AND column_name = 'Delivery'"""));
    }

    [Fact]
    public async Task Proposal_terms_and_agreements_migrate_up_down_up_keeping_v1_deals()
    {
        await using var scope = db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(V1);
        await Exec($"""
            INSERT INTO "AspNetUsers" ("Id","UserName","NormalizedUserName","Email","NormalizedEmail","EmailConfirmed","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount")
            VALUES ('30000000-0000-4000-8000-000000000001','m@x.test','M@X.TEST','m@x.test','M@X.TEST',true,false,false,true,0);
            INSERT INTO "Workspaces" ("Id","Type","Name","City","Specialty","Bio","Listed","HiddenByModerator","Status","CreatedBy","CreatedUtc") VALUES
              ('30000000-0000-4000-8000-000000000002','brand','Kept Brand','Tunis','S','B',true,false,'active','30000000-0000-4000-8000-000000000001',now()),
              ('30000000-0000-4000-8000-000000000003','creator','Kept Creator','Tunis','S','B',true,false,'active','30000000-0000-4000-8000-000000000001',now());
            INSERT INTO "Campaigns" ("Id","OwnerId","Title","Brief","Budget","Currency","Deadline","IsOpen","IsDraft","Revision")
            VALUES ('30000000-0000-4000-8000-000000000004','30000000-0000-4000-8000-000000000002','Kept brief','B',1000,'TND','2030-01-01',true,false,0),
                   ('30000000-0000-4000-8000-000000000005','30000000-0000-4000-8000-000000000002','Open brief','B',1000,'TND','2030-01-01',true,false,0);
            INSERT INTO "Proposals" ("Id","CampaignId","CreatorId","Pitch","Fee","Currency","Stage","Delivery","CreatedUtc","Revision","Transfer","OwnerMadeLatestOffer") VALUES
              ('{Submitted}','30000000-0000-4000-8000-000000000004','30000000-0000-4000-8000-000000000003','Two stills',640,'TND','Submitted','https://example.test/v1','2026-11-01',4,'Reported',true),
              ('{Open}','30000000-0000-4000-8000-000000000005','30000000-0000-4000-8000-000000000003','Hello',300,'TND','Proposed',NULL,'2026-11-02',0,'Pending',false);
            INSERT INTO "OfferVersions" ("ProposalId","AuthorId","Scope","Fee","Currency","CreatedUtc") VALUES
              ('{Submitted}','30000000-0000-4000-8000-000000000003','Three stills',700,'TND','2026-11-01'),
              ('{Submitted}','30000000-0000-4000-8000-000000000002','Two stills',640,'TND','2026-11-03');
            """);

        await migrator.MigrateAsync();
        await AssertV2Shape();
        // The open V1 offer got its single version from the proposal row.
        Assert.Equal(1, await Scalar<int>($"""SELECT "VersionNo" FROM "Proposals" WHERE "Id" = '{Open}'"""));

        await migrator.MigrateAsync(V1);
        Assert.Equal("Submitted", await Scalar<string>($"""SELECT "Stage" FROM "Proposals" WHERE "Id" = '{Submitted}'"""));
        Assert.Equal("Reported", await Scalar<string>($"""SELECT "Transfer" FROM "Proposals" WHERE "Id" = '{Submitted}'"""));
        Assert.Equal("https://example.test/v1", await Scalar<string>($"""SELECT "Delivery" FROM "Proposals" WHERE "Id" = '{Submitted}'"""));
        Assert.Equal("Two stills", await Scalar<string>($"""SELECT "Scope" FROM "OfferVersions" WHERE "ProposalId" = '{Submitted}' ORDER BY "Id" DESC LIMIT 1"""));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'Collaborations'"""));

        await migrator.MigrateAsync();
        await AssertV2Shape();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }
}
