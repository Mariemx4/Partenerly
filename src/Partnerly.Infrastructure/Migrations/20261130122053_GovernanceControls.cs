using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GovernanceControls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GovernanceRevision",
                table: "Workspaces",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Verification",
                table: "Workspaces",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "unverified");

            migrationBuilder.CreateTable(
                name: "GovernanceDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    SubjectUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GovernanceDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GovernanceDecisions_AspNetUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GovernanceDecisions_AspNetUsers_SubjectUserId",
                        column: x => x.SubjectUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GovernanceDecisions_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserAccessStates",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Suspended = table.Column<bool>(type: "boolean", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAccessStates", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_UserAccessStates_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GovernanceDecisions_StaffUserId",
                table: "GovernanceDecisions",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GovernanceDecisions_SubjectUserId",
                table: "GovernanceDecisions",
                column: "SubjectUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GovernanceDecisions_WorkspaceId",
                table: "GovernanceDecisions",
                column: "WorkspaceId");
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_GovernanceDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "GovernanceDecisions"
                FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        // Governance decisions are immutable at the database boundary.
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT 1 FROM "GovernanceDecisions") OR EXISTS (SELECT 1 FROM "UserAccessStates")
                       OR EXISTS (SELECT 1 FROM "Workspaces" WHERE "Verification" <> 'unverified') THEN
                        RAISE EXCEPTION 'Cannot downgrade: V4 governance history or access decisions must be retained. Restore a pre-upgrade backup into a separate database instead.';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.DropTable(
                name: "GovernanceDecisions");

            migrationBuilder.DropTable(
                name: "UserAccessStates");

            migrationBuilder.DropColumn(
                name: "GovernanceRevision",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "Verification",
                table: "Workspaces");
        }
    }
}
