using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VersionedMeetings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The V2a table had a bigint id and only a subject and start time. Keep it aside, build the versioned model, copy.
            migrationBuilder.Sql("""
                ALTER TABLE "Meetings" DROP CONSTRAINT "FK_Meetings_Proposals_ProposalId";
                ALTER TABLE "Meetings" RENAME CONSTRAINT "PK_Meetings" TO "PK_LegacyMeetings";
                ALTER INDEX "IX_Meetings_ProposalId" RENAME TO "IX_LegacyMeetings_ProposalId";
                ALTER TABLE "Meetings" RENAME TO "LegacyMeetings";
                """);

            migrationBuilder.CreateTable(
                name: "Meetings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollaborationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    StartsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CancelledUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Meetings", x => x.Id);
                    table.CheckConstraint("CK_Meetings_Times", "\"EndsUtc\" > \"StartsUtc\"");
                    table.ForeignKey(name: "FK_Meetings_AspNetUsers_OrganizerUserId", column: x => x.OrganizerUserId,
                        principalTable: "AspNetUsers", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(name: "FK_Meetings_Collaborations_CollaborationId", column: x => x.CollaborationId,
                        principalTable: "Collaborations", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(name: "FK_Meetings_Workspaces_CancelledByWorkspaceId", column: x => x.CancelledByWorkspaceId,
                        principalTable: "Workspaces", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(name: "FK_Meetings_Workspaces_OrganizerWorkspaceId", column: x => x.OrganizerWorkspaceId,
                        principalTable: "Workspaces", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MeetingVersions",
                columns: table => new
                {
                    MeetingId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    StartsUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Link = table.Column<string>(type: "character varying(1800)", maxLength: 1800, nullable: true),
                    Agenda = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AuthorWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeetingVersions", x => new { x.MeetingId, x.VersionNo });
                    table.CheckConstraint("CK_MeetingVersions_Duration", "\"DurationMinutes\" > 0");
                    table.ForeignKey(
                        name: "FK_MeetingVersions_AspNetUsers_AuthorUserId",
                        column: x => x.AuthorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MeetingVersions_Meetings_MeetingId",
                        column: x => x.MeetingId,
                        principalTable: "Meetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MeetingVersions_Workspaces_AuthorWorkspaceId",
                        column: x => x.AuthorWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MeetingRsvps",
                columns: table => new
                {
                    MeetingId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Response = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RespondedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeetingRsvps", x => new { x.MeetingId, x.VersionNo, x.WorkspaceId });
                    table.ForeignKey(
                        name: "FK_MeetingRsvps_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MeetingRsvps_MeetingVersions_MeetingId_VersionNo",
                        columns: x => new { x.MeetingId, x.VersionNo },
                        principalTable: "MeetingVersions",
                        principalColumns: new[] { "MeetingId", "VersionNo" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MeetingRsvps_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Meetings_CancelledByWorkspaceId",
                table: "Meetings",
                column: "CancelledByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Meetings_CollaborationId_StartsUtc",
                table: "Meetings",
                columns: new[] { "CollaborationId", "StartsUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Meetings_OrganizerUserId",
                table: "Meetings",
                column: "OrganizerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MeetingRsvps_UserId",
                table: "MeetingRsvps",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_MeetingRsvps_WorkspaceId",
                table: "MeetingRsvps",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_MeetingVersions_AuthorUserId",
                table: "MeetingVersions",
                column: "AuthorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MeetingVersions_AuthorWorkspaceId",
                table: "MeetingVersions",
                column: "AuthorWorkspaceId");

            migrationBuilder.CreateIndex(name: "IX_Meetings_OrganizerWorkspaceId", table: "Meetings", column: "OrganizerWorkspaceId");

            // Each V2a meeting of a collaboration becomes version 1 (30 minutes, Africa/Tunis, proposed by the brand side).
            migrationBuilder.Sql("""
                CREATE TEMP TABLE meeting_map AS
                SELECT l."Id" AS legacy, gen_random_uuid() AS id, l."ProposalId" AS collaboration, left(l."Subject", 120) AS title, l."StartsUtc" AS starts, c."OwnerId" AS owner
                FROM "LegacyMeetings" l JOIN "Collaborations" c ON c."Id" = l."ProposalId";
                INSERT INTO "Meetings" ("Id","CollaborationId","OrganizerWorkspaceId","OrganizerUserId","CreatedUtc","VersionNo","Title","StartsUtc","EndsUtc","TimeZone","Status","Revision")
                SELECT id, collaboration, owner, NULL, LEAST(now(), starts), 1, title, starts, starts + interval '30 minutes', 'Africa/Tunis', 'scheduled', 0 FROM meeting_map;
                INSERT INTO "MeetingVersions" ("MeetingId","VersionNo","Title","StartsUtc","DurationMinutes","TimeZone","Link","Agenda","AuthorWorkspaceId","AuthorUserId","CreatedUtc")
                SELECT id, 1, title, starts, 30, 'Africa/Tunis', NULL, NULL, owner, NULL, LEAST(now(), starts) FROM meeting_map;
                DELETE FROM "LegacyMeetings" WHERE "Id" IN (SELECT legacy FROM meeting_map);
                DROP TABLE meeting_map;
                """);
            // Rows without a collaboration (never possible through the app) are kept aside rather than lost.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF NOT EXISTS (SELECT 1 FROM "LegacyMeetings") THEN DROP TABLE "LegacyMeetings"; END IF;
                END $$;
                CREATE TRIGGER "TR_MeetingVersions_AppendOnly" BEFORE UPDATE OR DELETE ON "MeetingVersions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_MeetingRsvps_AppendOnly" BEFORE UPDATE OR DELETE ON "MeetingRsvps"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to one row per scheduled meeting (current title and time); cancelled meetings have no V2a equivalent.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF to_regclass('"LegacyMeetings"') IS NULL THEN
                        CREATE TABLE "LegacyMeetings" (
                            "Id" bigint GENERATED BY DEFAULT AS IDENTITY,
                            "ProposalId" uuid NOT NULL,
                            "Subject" text NOT NULL,
                            "StartsUtc" timestamp with time zone NOT NULL,
                            CONSTRAINT "PK_LegacyMeetings" PRIMARY KEY ("Id"));
                        CREATE INDEX "IX_LegacyMeetings_ProposalId" ON "LegacyMeetings" ("ProposalId");
                    END IF;
                END $$;
                INSERT INTO "LegacyMeetings" ("ProposalId","Subject","StartsUtc")
                SELECT "CollaborationId", "Title", "StartsUtc" FROM "Meetings" WHERE "Status" = 'scheduled' ORDER BY "StartsUtc";
                """);
            migrationBuilder.DropTable(name: "MeetingRsvps");
            migrationBuilder.DropTable(name: "MeetingVersions");
            migrationBuilder.DropTable(name: "Meetings");
            migrationBuilder.Sql("""
                ALTER TABLE "LegacyMeetings" RENAME TO "Meetings";
                ALTER TABLE "Meetings" RENAME CONSTRAINT "PK_LegacyMeetings" TO "PK_Meetings";
                ALTER INDEX "IX_LegacyMeetings_ProposalId" RENAME TO "IX_Meetings_ProposalId";
                ALTER TABLE "Meetings" ADD CONSTRAINT "FK_Meetings_Proposals_ProposalId" FOREIGN KEY ("ProposalId") REFERENCES "Proposals" ("Id") ON DELETE CASCADE;
                """);
        }
    }
}
