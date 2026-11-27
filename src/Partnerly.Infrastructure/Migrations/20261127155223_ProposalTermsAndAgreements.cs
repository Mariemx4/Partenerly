using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProposalTermsAndAgreements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OfferVersions_ProposalId",
                table: "OfferVersions");

            migrationBuilder.RenameColumn(
                name: "Scope",
                table: "OfferVersions",
                newName: "Message");

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresUtc",
                table: "Proposals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VersionNo",
                table: "Proposals",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "AuthorUserId",
                table: "OfferVersions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DepositPct",
                table: "OfferVersions",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndsOn",
                table: "OfferVersions",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresUtc",
                table: "OfferVersions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RevisionLimit",
                table: "OfferVersions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartsOn",
                table: "OfferVersions",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<int>(
                name: "UsageDays",
                table: "OfferVersions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "UsageRights",
                table: "OfferVersions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "VersionNo",
                table: "OfferVersions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "Collaborations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Collaborations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Collaborations_Proposals_Id",
                        column: x => x.Id,
                        principalTable: "Proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Collaborations_Workspaces_CreatorId",
                        column: x => x.CreatorId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Collaborations_Workspaces_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OfferDeliverables",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OfferVersionId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferDeliverables", x => x.Id);
                    table.CheckConstraint("CK_OfferDeliverables_Quantity", "\"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_OfferDeliverables_OfferVersions_OfferVersionId",
                        column: x => x.OfferVersionId,
                        principalTable: "OfferVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Agreements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollaborationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    OfferVersionId = table.Column<long>(type: "bigint", nullable: false),
                    RevisionNo = table.Column<int>(type: "integer", nullable: false),
                    AcceptedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AcceptedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Agreements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Agreements_AspNetUsers_AcceptedByUserId",
                        column: x => x.AcceptedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Agreements_Collaborations_CollaborationId",
                        column: x => x.CollaborationId,
                        principalTable: "Collaborations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Agreements_OfferVersions_OfferVersionId",
                        column: x => x.OfferVersionId,
                        principalTable: "OfferVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Agreements_Proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "Proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Agreements_Workspaces_AcceptedByWorkspaceId",
                        column: x => x.AcceptedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Deliverables",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollaborationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgreementId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceSpecId = table.Column<long>(type: "bigint", nullable: true),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Deliverables", x => x.Id);
                    table.CheckConstraint("CK_Deliverables_Quantity", "\"Quantity\" > 0");
                    table.ForeignKey(
                        name: "FK_Deliverables_Agreements_AgreementId",
                        column: x => x.AgreementId,
                        principalTable: "Agreements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Deliverables_Collaborations_CollaborationId",
                        column: x => x.CollaborationId,
                        principalTable: "Collaborations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Deliverables_OfferDeliverables_SourceSpecId",
                        column: x => x.SourceSpecId,
                        principalTable: "OfferDeliverables",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentObligations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollaborationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgreementId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    PayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "TND"),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReportedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReportedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    PaidUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConfirmedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentObligations", x => x.Id);
                    table.CheckConstraint("CK_PaymentObligations_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_PaymentObligations_Parties", "\"PayerId\" <> \"PayeeId\"");
                    table.ForeignKey(
                        name: "FK_PaymentObligations_Agreements_AgreementId",
                        column: x => x.AgreementId,
                        principalTable: "Agreements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentObligations_AspNetUsers_ConfirmedByUserId",
                        column: x => x.ConfirmedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentObligations_AspNetUsers_ReportedByUserId",
                        column: x => x.ReportedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentObligations_Collaborations_CollaborationId",
                        column: x => x.CollaborationId,
                        principalTable: "Collaborations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PaymentObligations_Workspaces_PayeeId",
                        column: x => x.PayeeId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentObligations_Workspaces_PayerId",
                        column: x => x.PayerId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Existing V1 data. Every proposal keeps its offers as numbered versions; terms V1 never captured are recorded as
            // "not specified" (usage duration 0, deposit 0 %, so the whole fee stays one balance) rather than invented. Accepted,
            // submitted and completed V1 deals become collaborations with an agreement on their latest version.
            migrationBuilder.Sql("""
                INSERT INTO "OfferVersions" ("ProposalId", "AuthorId", "Message", "Fee", "Currency", "CreatedUtc")
                SELECT p."Id", CASE WHEN p."OwnerMadeLatestOffer" THEN c."OwnerId" ELSE p."CreatorId" END, p."Pitch", p."Fee", p."Currency", p."CreatedUtc"
                FROM "Proposals" p JOIN "Campaigns" c ON c."Id" = p."CampaignId"
                WHERE NOT EXISTS (SELECT 1 FROM "OfferVersions" v WHERE v."ProposalId" = p."Id");

                UPDATE "OfferVersions" v SET "VersionNo" = n.rn
                FROM (SELECT "Id", row_number() OVER (PARTITION BY "ProposalId" ORDER BY "CreatedUtc", "Id") AS rn FROM "OfferVersions") n
                WHERE n."Id" = v."Id";

                UPDATE "OfferVersions" v SET "StartsOn" = v."CreatedUtc"::date, "EndsOn" = GREATEST(c."Deadline", v."CreatedUtc"::date),
                    "UsageRights" = 'Not specified (V1 offer)', "UsageDays" = 0, "DepositPct" = 0, "RevisionLimit" = 2
                FROM "Proposals" p JOIN "Campaigns" c ON c."Id" = p."CampaignId"
                WHERE p."Id" = v."ProposalId";

                INSERT INTO "OfferDeliverables" ("OfferVersionId", "Position", "Type", "Platform", "Quantity", "DueOn", "Description")
                SELECT v."Id", 1, 'Other', 'Other', 1, v."EndsOn", 'V1 scope: see the offer message' FROM "OfferVersions" v;

                UPDATE "Proposals" p SET "VersionNo" = (SELECT max(v."VersionNo") FROM "OfferVersions" v WHERE v."ProposalId" = p."Id");

                INSERT INTO "Collaborations" ("Id", "OwnerId", "CreatorId", "Status", "CreatedUtc", "Revision")
                SELECT p."Id", c."OwnerId", p."CreatorId", CASE WHEN p."Stage" = 'Completed' THEN 'completed' ELSE 'in_progress' END, v."CreatedUtc", 0
                FROM "Proposals" p JOIN "Campaigns" c ON c."Id" = p."CampaignId"
                JOIN "OfferVersions" v ON v."ProposalId" = p."Id" AND v."VersionNo" = p."VersionNo"
                WHERE p."Stage" IN ('Accepted', 'Submitted', 'Completed');

                INSERT INTO "Agreements" ("Id", "CollaborationId", "ProposalId", "OfferVersionId", "RevisionNo", "AcceptedUtc", "AcceptedByWorkspaceId")
                SELECT gen_random_uuid(), p."Id", p."Id", v."Id", 1, v."CreatedUtc", CASE WHEN p."OwnerMadeLatestOffer" THEN p."CreatorId" ELSE c."OwnerId" END
                FROM "Proposals" p JOIN "Campaigns" c ON c."Id" = p."CampaignId"
                JOIN "OfferVersions" v ON v."ProposalId" = p."Id" AND v."VersionNo" = p."VersionNo"
                WHERE p."Stage" IN ('Accepted', 'Submitted', 'Completed');

                INSERT INTO "Deliverables" ("Id", "CollaborationId", "AgreementId", "SourceSpecId", "Type", "Platform", "Quantity", "DueOn", "Description", "Status", "CreatedUtc", "Revision")
                SELECT gen_random_uuid(), a."CollaborationId", a."Id", d."Id", d."Type", d."Platform", d."Quantity", d."DueOn", d."Description",
                    CASE p."Stage" WHEN 'Completed' THEN 'approved' WHEN 'Submitted' THEN 'submitted' ELSE 'pending' END, a."AcceptedUtc", 0
                FROM "Agreements" a JOIN "OfferDeliverables" d ON d."OfferVersionId" = a."OfferVersionId" JOIN "Proposals" p ON p."Id" = a."ProposalId";

                INSERT INTO "PaymentObligations" ("Id", "CollaborationId", "AgreementId", "Kind", "PayerId", "PayeeId", "Amount", "Currency", "DueOn", "Status", "CreatedUtc", "Revision")
                SELECT gen_random_uuid(), a."CollaborationId", a."Id", 'balance', c."OwnerId", p."CreatorId", v."Fee", v."Currency", v."EndsOn",
                    CASE p."Transfer" WHEN 'Confirmed' THEN 'paid' WHEN 'Reported' THEN 'reported' ELSE 'pending' END, a."AcceptedUtc", 0
                FROM "Agreements" a JOIN "Proposals" p ON p."Id" = a."ProposalId" JOIN "Campaigns" c ON c."Id" = p."CampaignId"
                JOIN "OfferVersions" v ON v."Id" = a."OfferVersionId"
                WHERE v."Fee" > 0;

                UPDATE "Proposals" SET "Stage" = 'Accepted' WHERE "Stage" IN ('Submitted', 'Completed');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_OfferVersions_AuthorUserId",
                table: "OfferVersions",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferVersions_ProposalId_VersionNo",
                table: "OfferVersions",
                columns: new[] { "ProposalId", "VersionNo" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_OfferVersions_Dates",
                table: "OfferVersions",
                sql: "\"EndsOn\" >= \"StartsOn\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OfferVersions_Deposit",
                table: "OfferVersions",
                sql: "\"DepositPct\" BETWEEN 0 AND 100");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OfferVersions_Fee",
                table: "OfferVersions",
                sql: "\"Fee\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OfferVersions_Revisions",
                table: "OfferVersions",
                sql: "\"RevisionLimit\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_Agreements_AcceptedByUserId",
                table: "Agreements",
                column: "AcceptedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Agreements_AcceptedByWorkspaceId",
                table: "Agreements",
                column: "AcceptedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Agreements_CollaborationId_RevisionNo",
                table: "Agreements",
                columns: new[] { "CollaborationId", "RevisionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Agreements_OfferVersionId",
                table: "Agreements",
                column: "OfferVersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Agreements_ProposalId",
                table: "Agreements",
                column: "ProposalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Collaborations_CreatorId_Status",
                table: "Collaborations",
                columns: new[] { "CreatorId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Collaborations_OwnerId_Status",
                table: "Collaborations",
                columns: new[] { "OwnerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Deliverables_AgreementId",
                table: "Deliverables",
                column: "AgreementId");

            migrationBuilder.CreateIndex(
                name: "IX_Deliverables_CollaborationId_DueOn",
                table: "Deliverables",
                columns: new[] { "CollaborationId", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Deliverables_SourceSpecId",
                table: "Deliverables",
                column: "SourceSpecId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferDeliverables_OfferVersionId_Position",
                table: "OfferDeliverables",
                columns: new[] { "OfferVersionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_AgreementId_Kind",
                table: "PaymentObligations",
                columns: new[] { "AgreementId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_CollaborationId",
                table: "PaymentObligations",
                column: "CollaborationId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_ConfirmedByUserId",
                table: "PaymentObligations",
                column: "ConfirmedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_PayeeId_Status",
                table: "PaymentObligations",
                columns: new[] { "PayeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_PayerId_Status",
                table: "PaymentObligations",
                columns: new[] { "PayerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_ReportedByUserId",
                table: "PaymentObligations",
                column: "ReportedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_OfferVersions_AspNetUsers_AuthorUserId",
                table: "OfferVersions",
                column: "AuthorUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.DropColumn(
                name: "Transfer",
                table: "Proposals");

            // History is append-only: offer versions, their specifications and agreements are never updated or deleted.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION partnerly_append_only() RETURNS trigger LANGUAGE plpgsql AS $fn$
                BEGIN
                    RAISE EXCEPTION '% is append-only', TG_TABLE_NAME;
                END
                $fn$;
                CREATE TRIGGER "TR_OfferVersions_AppendOnly" BEFORE UPDATE OR DELETE ON "OfferVersions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_OfferDeliverables_AppendOnly" BEFORE UPDATE OR DELETE ON "OfferDeliverables"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_Agreements_AppendOnly" BEFORE UPDATE OR DELETE ON "Agreements"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_OfferVersions_AppendOnly" ON "OfferVersions";
                DROP TRIGGER IF EXISTS "TR_OfferDeliverables_AppendOnly" ON "OfferDeliverables";
                DROP TRIGGER IF EXISTS "TR_Agreements_AppendOnly" ON "Agreements";
                DROP FUNCTION IF EXISTS partnerly_append_only();
                """);

            // Restore the V1 columns from the collaboration records before they are dropped.
            migrationBuilder.AddColumn<string>(
                name: "Transfer",
                table: "Proposals",
                type: "text",
                nullable: false,
                defaultValue: "Pending");

            migrationBuilder.Sql("""
                UPDATE "Proposals" p SET "Transfer" = CASE
                    WHEN NOT EXISTS (SELECT 1 FROM "PaymentObligations" o WHERE o."CollaborationId" = p."Id") THEN 'Pending'
                    WHEN NOT EXISTS (SELECT 1 FROM "PaymentObligations" o WHERE o."CollaborationId" = p."Id" AND o."Status" <> 'paid') THEN 'Confirmed'
                    WHEN EXISTS (SELECT 1 FROM "PaymentObligations" o WHERE o."CollaborationId" = p."Id" AND o."Status" IN ('reported', 'paid')) THEN 'Reported'
                    ELSE 'Pending' END;
                UPDATE "Proposals" p SET "Stage" = CASE
                    WHEN col."Status" = 'completed' THEN 'Completed'
                    WHEN col."Status" = 'cancelled' THEN 'Withdrawn'
                    WHEN EXISTS (SELECT 1 FROM "Deliverables" d WHERE d."CollaborationId" = col."Id" AND d."Status" IN ('submitted', 'approved', 'published')) THEN 'Submitted'
                    ELSE 'Accepted' END
                FROM "Collaborations" col WHERE col."Id" = p."Id";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_OfferVersions_AspNetUsers_AuthorUserId",
                table: "OfferVersions");

            migrationBuilder.DropTable(
                name: "Deliverables");

            migrationBuilder.DropTable(
                name: "PaymentObligations");

            migrationBuilder.DropTable(
                name: "OfferDeliverables");

            migrationBuilder.DropTable(
                name: "Agreements");

            migrationBuilder.DropTable(
                name: "Collaborations");

            migrationBuilder.DropIndex(
                name: "IX_OfferVersions_AuthorUserId",
                table: "OfferVersions");

            migrationBuilder.DropIndex(
                name: "IX_OfferVersions_ProposalId_VersionNo",
                table: "OfferVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OfferVersions_Dates",
                table: "OfferVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OfferVersions_Deposit",
                table: "OfferVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OfferVersions_Fee",
                table: "OfferVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OfferVersions_Revisions",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "ExpiresUtc",
                table: "Proposals");

            migrationBuilder.DropColumn(
                name: "VersionNo",
                table: "Proposals");

            migrationBuilder.DropColumn(
                name: "AuthorUserId",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "DepositPct",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "EndsOn",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "ExpiresUtc",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "RevisionLimit",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "StartsOn",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "UsageDays",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "UsageRights",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "VersionNo",
                table: "OfferVersions");

            migrationBuilder.RenameColumn(
                name: "Message",
                table: "OfferVersions",
                newName: "Scope");

            migrationBuilder.CreateIndex(
                name: "IX_OfferVersions_ProposalId",
                table: "OfferVersions",
                column: "ProposalId");
        }
    }
}
