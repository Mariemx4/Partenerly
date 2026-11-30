using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ModerationCases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_Proposals_ProposalId",
                table: "Notifications");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProposalId",
                table: "Notifications",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "RecipientUserId",
                table: "Notifications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ResourceId",
                table: "Notifications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ModerationCases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Detail = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    SubjectWorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    SubjectType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SubjectId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SubjectLabel = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ReporterUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReporterWorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AssigneeUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationCases", x => x.Id);
                    table.CheckConstraint("CK_ModerationCases_Subject", "\"SubjectWorkspaceId\" IS NOT NULL OR \"SubjectId\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_ModerationCases_AspNetUsers_AssigneeUserId",
                        column: x => x.AssigneeUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationCases_AspNetUsers_ReporterUserId",
                        column: x => x.ReporterUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationCases_Workspaces_ReporterWorkspaceId",
                        column: x => x.ReporterWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationCases_Workspaces_SubjectWorkspaceId",
                        column: x => x.SubjectWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ModerationDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ModerationDecisions_AspNetUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationDecisions_ModerationCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ModerationCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ModerationEvidence",
                columns: table => new
                {
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationEvidence", x => new { x.CaseId, x.FileId });
                    table.ForeignKey(
                        name: "FK_ModerationEvidence_AspNetUsers_AddedByUserId",
                        column: x => x.AddedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationEvidence_Files_FileId",
                        column: x => x.FileId,
                        principalTable: "Files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationEvidence_ModerationCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ModerationCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ModerationNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ModerationNotes_AspNetUsers_AuthorUserId",
                        column: x => x.AuthorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ModerationNotes_ModerationCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ModerationCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_RecipientUserId",
                table: "Notifications",
                column: "RecipientUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_AssigneeUserId",
                table: "ModerationCases",
                column: "AssigneeUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_ReporterUserId_CreatedUtc",
                table: "ModerationCases",
                columns: new[] { "ReporterUserId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_ReporterWorkspaceId",
                table: "ModerationCases",
                column: "ReporterWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_Status_Kind_CreatedUtc",
                table: "ModerationCases",
                columns: new[] { "Status", "Kind", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationCases_SubjectWorkspaceId",
                table: "ModerationCases",
                column: "SubjectWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "UX_ModerationCases_Dispute",
                table: "ModerationCases",
                columns: new[] { "Kind", "SubjectType", "SubjectId" },
                unique: true,
                filter: "\"Kind\" IN ('payment_dispute','agency_fee_dispute')");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationDecisions_CaseId_CreatedUtc",
                table: "ModerationDecisions",
                columns: new[] { "CaseId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationDecisions_StaffUserId",
                table: "ModerationDecisions",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationEvidence_AddedByUserId",
                table: "ModerationEvidence",
                column: "AddedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationEvidence_FileId",
                table: "ModerationEvidence",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationNotes_AuthorUserId",
                table: "ModerationNotes",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationNotes_CaseId_CreatedUtc",
                table: "ModerationNotes",
                columns: new[] { "CaseId", "CreatedUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_AspNetUsers_RecipientUserId",
                table: "Notifications",
                column: "RecipientUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_Proposals_ProposalId",
                table: "Notifications",
                column: "ProposalId",
                principalTable: "Proposals",
                principalColumn: "Id");

            // Notes, decisions and evidence are append-only. A case keeps who reported what and why: only its status,
            // assignee, last-change time and revision may change, and it is never deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_ModerationNotes_AppendOnly" BEFORE UPDATE OR DELETE ON "ModerationNotes"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_ModerationDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "ModerationDecisions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_ModerationEvidence_AppendOnly" BEFORE UPDATE OR DELETE ON "ModerationEvidence"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE OR REPLACE FUNCTION partnerly_moderation_case_fixed() RETURNS trigger LANGUAGE plpgsql AS $fn$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'ModerationCases rows are never deleted';
                    END IF;
                    IF NEW."Kind" IS DISTINCT FROM OLD."Kind" OR NEW."Category" IS DISTINCT FROM OLD."Category"
                        OR NEW."Detail" IS DISTINCT FROM OLD."Detail" OR NEW."SubjectWorkspaceId" IS DISTINCT FROM OLD."SubjectWorkspaceId"
                        OR NEW."SubjectType" IS DISTINCT FROM OLD."SubjectType" OR NEW."SubjectId" IS DISTINCT FROM OLD."SubjectId"
                        OR NEW."SubjectLabel" IS DISTINCT FROM OLD."SubjectLabel" OR NEW."ReporterUserId" IS DISTINCT FROM OLD."ReporterUserId"
                        OR NEW."ReporterWorkspaceId" IS DISTINCT FROM OLD."ReporterWorkspaceId" OR NEW."CreatedUtc" IS DISTINCT FROM OLD."CreatedUtc" THEN
                        RAISE EXCEPTION 'A moderation case keeps its reporter, subject and description';
                    END IF;
                    RETURN NEW;
                END $fn$;
                CREATE TRIGGER "TR_ModerationCases_Fixed" BEFORE UPDATE OR DELETE ON "ModerationCases"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_moderation_case_fixed();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Workspace-level notifications did not exist before: remove them (and their read marks) so ProposalId can be required again.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_ModerationCases_Fixed" ON "ModerationCases";
                DROP FUNCTION IF EXISTS partnerly_moderation_case_fixed();
                DROP TRIGGER IF EXISTS "TR_ModerationEvidence_AppendOnly" ON "ModerationEvidence";
                DROP TRIGGER IF EXISTS "TR_ModerationDecisions_AppendOnly" ON "ModerationDecisions";
                DROP TRIGGER IF EXISTS "TR_ModerationNotes_AppendOnly" ON "ModerationNotes";
                DELETE FROM "NotificationReads" WHERE "NotificationId" IN (SELECT "Id" FROM "Notifications" WHERE "ProposalId" IS NULL);
                DELETE FROM "Notifications" WHERE "ProposalId" IS NULL;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_AspNetUsers_RecipientUserId",
                table: "Notifications");

            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_Proposals_ProposalId",
                table: "Notifications");

            migrationBuilder.DropTable(
                name: "ModerationDecisions");

            migrationBuilder.DropTable(
                name: "ModerationEvidence");

            migrationBuilder.DropTable(
                name: "ModerationNotes");

            migrationBuilder.DropTable(
                name: "ModerationCases");

            migrationBuilder.DropIndex(
                name: "IX_Notifications_RecipientUserId",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "RecipientUserId",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "ResourceId",
                table: "Notifications");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProposalId",
                table: "Notifications",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_Proposals_ProposalId",
                table: "Notifications",
                column: "ProposalId",
                principalTable: "Proposals",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
