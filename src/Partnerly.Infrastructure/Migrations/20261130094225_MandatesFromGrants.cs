using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MandatesFromGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClientAssignments",
                columns: table => new
                {
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    MandateId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    AssignedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RemovedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientAssignments", x => new { x.MembershipId, x.MandateId });
                    table.ForeignKey(
                        name: "FK_ClientAssignments_AspNetUsers_AssignedByUserId",
                        column: x => x.AssignedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClientAssignments_Memberships_MembershipId",
                        column: x => x.MembershipId,
                        principalTable: "Memberships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClientAssignments_Workspaces_AgencyId",
                        column: x => x.AgencyId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MandateDecisions",
                columns: table => new
                {
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Answer = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    DecidedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MandateDecisions", x => x.VersionId);
                    table.ForeignKey(
                        name: "FK_MandateDecisions_AspNetUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MandateDecisions_Workspaces_DecidedByWorkspaceId",
                        column: x => x.DecidedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MandatePermissions",
                columns: table => new
                {
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PermissionCode = table.Column<string>(type: "character varying(64)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MandatePermissions", x => new { x.VersionId, x.PermissionCode });
                    table.ForeignKey(
                        name: "FK_MandatePermissions_Permissions_PermissionCode",
                        column: x => x.PermissionCode,
                        principalTable: "Permissions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Mandates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AgencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActiveVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Mandates", x => x.Id);
                    table.CheckConstraint("CK_Mandates_NotSelf", "\"AgencyId\" <> \"ClientId\"");
                    table.ForeignKey(
                        name: "FK_Mandates_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Mandates_AspNetUsers_RevokedByUserId",
                        column: x => x.RevokedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Mandates_Workspaces_AgencyId",
                        column: x => x.AgencyId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Mandates_Workspaces_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MandateVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MandateId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    RequiresApproval = table.Column<bool>(type: "boolean", nullable: false),
                    CommissionPct = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    ServiceFee = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "TND"),
                    StartsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ProposedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MandateVersions", x => x.Id);
                    table.CheckConstraint("CK_MandateVersions_Commission", "\"CommissionPct\" IS NULL OR (\"CommissionPct\" >= 0 AND \"CommissionPct\" <= 100)");
                    table.CheckConstraint("CK_MandateVersions_Dates", "\"EndsUtc\" IS NULL OR \"EndsUtc\" > \"StartsUtc\"");
                    table.CheckConstraint("CK_MandateVersions_Fee", "\"ServiceFee\" IS NULL OR \"ServiceFee\" >= 0");
                    table.ForeignKey(
                        name: "FK_MandateVersions_AspNetUsers_ProposedByUserId",
                        column: x => x.ProposedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MandateVersions_Mandates_MandateId",
                        column: x => x.MandateId,
                        principalTable: "Mandates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClientAssignments_AgencyId",
                table: "ClientAssignments",
                column: "AgencyId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientAssignments_AssignedByUserId",
                table: "ClientAssignments",
                column: "AssignedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientAssignments_MandateId_Active",
                table: "ClientAssignments",
                columns: new[] { "MandateId", "Active" });

            migrationBuilder.CreateIndex(
                name: "IX_MandateDecisions_DecidedByUserId",
                table: "MandateDecisions",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MandateDecisions_DecidedByWorkspaceId",
                table: "MandateDecisions",
                column: "DecidedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_MandatePermissions_PermissionCode",
                table: "MandatePermissions",
                column: "PermissionCode");

            migrationBuilder.CreateIndex(
                name: "IX_Mandates_ActiveVersionId",
                table: "Mandates",
                column: "ActiveVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_Mandates_CreatedByUserId",
                table: "Mandates",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Mandates_RevokedByUserId",
                table: "Mandates",
                column: "RevokedByUserId");

            migrationBuilder.CreateIndex(
                name: "UX_Mandates_ActiveClient",
                table: "Mandates",
                column: "ClientId",
                unique: true,
                filter: "\"Status\" = 'active'");

            migrationBuilder.CreateIndex(
                name: "UX_Mandates_OpenPair",
                table: "Mandates",
                columns: new[] { "AgencyId", "ClientId" },
                unique: true,
                filter: "\"Status\" IN ('pending','active')");

            migrationBuilder.CreateIndex(
                name: "IX_MandateVersions_MandateId_VersionNo",
                table: "MandateVersions",
                columns: new[] { "MandateId", "VersionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MandateVersions_ProposedByUserId",
                table: "MandateVersions",
                column: "ProposedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_ClientAssignments_Mandates_MandateId",
                table: "ClientAssignments",
                column: "MandateId",
                principalTable: "Mandates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_MandateDecisions_MandateVersions_VersionId",
                table: "MandateDecisions",
                column: "VersionId",
                principalTable: "MandateVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_MandatePermissions_MandateVersions_VersionId",
                table: "MandatePermissions",
                column: "VersionId",
                principalTable: "MandateVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Mandates_MandateVersions_ActiveVersionId",
                table: "Mandates",
                column: "ActiveVersionId",
                principalTable: "MandateVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Agency publishing grants become mandates: accepted → active (campaigns only, prior approval on), pending → pending.
            // If a client had accepted several agencies, only one stays active (one active agency per client); the others
            // become pending so the client chooses. Then the agency grant kind is removed; team grants stay.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE grant_map AS
                SELECT g."Id" AS grant_id, gen_random_uuid() AS mandate_id, gen_random_uuid() AS version_id,
                       g."DelegateId" AS agency, g."OwnerId" AS client, o."Type" AS client_type,
                       g."Accepted" AND row_number() OVER (PARTITION BY g."OwnerId", g."Accepted" ORDER BY g."DelegateId") = 1 AS active
                FROM "Grants" g
                JOIN "Workspaces" o ON o."Id" = g."OwnerId"
                JOIN "Workspaces" a ON a."Id" = g."DelegateId"
                WHERE g."Kind" = 'Agency' AND a."Type" = 'agency' AND o."Type" IN ('brand','creator') AND g."OwnerId" <> g."DelegateId";
                INSERT INTO "Mandates" ("Id","AgencyId","ClientId","ClientType","Status","ActiveVersionId","CreatedByUserId","CreatedUtc","RevokedUtc","RevokedByUserId","Revision")
                SELECT mandate_id, agency, client, client_type, CASE WHEN active THEN 'active' ELSE 'pending' END, NULL, NULL, now(), NULL, NULL, 0 FROM grant_map;
                INSERT INTO "MandateVersions" ("Id","MandateId","VersionNo","RequiresApproval","CommissionPct","ServiceFee","Currency","StartsUtc","EndsUtc","Note","ProposedByUserId","CreatedUtc")
                SELECT version_id, mandate_id, 1, true, NULL, NULL, 'TND', date_trunc('day', now()), NULL, 'Migrated from a publishing grant.', NULL, now() FROM grant_map;
                INSERT INTO "MandatePermissions" ("VersionId","PermissionCode")
                SELECT version_id, code FROM grant_map
                CROSS JOIN (VALUES ('application.send'),('campaign.create'),('campaign.read'),('campaign.update'),('directory.read')) AS c(code);
                INSERT INTO "MandateDecisions" ("VersionId","Answer","DecidedByWorkspaceId","DecidedByUserId","DecidedUtc")
                SELECT version_id, 'accepted', client, NULL, now() FROM grant_map WHERE active;
                UPDATE "Mandates" m SET "ActiveVersionId" = g.version_id FROM grant_map g WHERE m."Id" = g.mandate_id AND g.active;
                DELETE FROM "Grants" WHERE "Kind" = 'Agency';
                DROP TABLE grant_map;
                """);
            // Mandate terms, their permission sets and the client's answers are history.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_MandateVersions_AppendOnly" BEFORE UPDATE OR DELETE ON "MandateVersions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_MandatePermissions_AppendOnly" BEFORE UPDATE OR DELETE ON "MandatePermissions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_MandateDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "MandateDecisions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE OR REPLACE FUNCTION partnerly_mandate_permissions_frozen() RETURNS trigger LANGUAGE plpgsql AS $fn$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "MandateDecisions" WHERE "VersionId" = NEW."VersionId") THEN
                        RAISE EXCEPTION 'MandatePermissions is append-only: version % was already answered', NEW."VersionId";
                    END IF;
                    RETURN NEW;
                END
                $fn$;
                CREATE TRIGGER "TR_MandatePermissions_Frozen" BEFORE INSERT ON "MandatePermissions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_mandate_permissions_frozen();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to agency publishing grants: open mandates become grants (active → accepted). Terms, versions and
            // answers have no V2 equivalent and are dropped with their tables.
            migrationBuilder.Sql("""
                INSERT INTO "Grants" ("Id","OwnerId","DelegateId","Kind","Accepted")
                SELECT m."Id", m."ClientId", m."AgencyId", 'Agency', m."Status" = 'active'
                FROM "Mandates" m
                WHERE m."Status" IN ('pending','active')
                  AND NOT EXISTS (SELECT 1 FROM "Grants" g WHERE g."OwnerId" = m."ClientId" AND g."DelegateId" = m."AgencyId");
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_MandateVersions_Mandates_MandateId",
                table: "MandateVersions");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS partnerly_mandate_permissions_frozen() CASCADE;");

            migrationBuilder.DropTable(
                name: "ClientAssignments");

            migrationBuilder.DropTable(
                name: "MandateDecisions");

            migrationBuilder.DropTable(
                name: "MandatePermissions");

            migrationBuilder.DropTable(
                name: "Mandates");

            migrationBuilder.DropTable(
                name: "MandateVersions");
        }
    }
}
