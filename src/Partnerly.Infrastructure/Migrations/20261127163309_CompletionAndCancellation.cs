using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CompletionAndCancellation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Comment",
                table: "Reviews",
                type: "character varying(800)",
                maxLength: 800,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<Guid>(
                name: "ByUserId",
                table: "Reviews",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedUtc",
                table: "Reviews",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateTable(
                name: "CancellationRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollaborationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CancellationRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CancellationRequests_AspNetUsers_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CancellationRequests_Collaborations_CollaborationId",
                        column: x => x.CollaborationId,
                        principalTable: "Collaborations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CancellationRequests_Workspaces_RequestedByWorkspaceId",
                        column: x => x.RequestedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CompletionDecisions",
                columns: table => new
                {
                    CollaborationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompletionDecisions", x => new { x.CollaborationId, x.PartyWorkspaceId });
                    table.ForeignKey(
                        name: "FK_CompletionDecisions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CompletionDecisions_Collaborations_CollaborationId",
                        column: x => x.CollaborationId,
                        principalTable: "Collaborations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CompletionDecisions_Workspaces_PartyWorkspaceId",
                        column: x => x.PartyWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CancellationDecisions",
                columns: table => new
                {
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Answer = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    DecidedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CancellationDecisions", x => x.RequestId);
                    table.ForeignKey(
                        name: "FK_CancellationDecisions_AspNetUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CancellationDecisions_CancellationRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "CancellationRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CancellationDecisions_Workspaces_DecidedByWorkspaceId",
                        column: x => x.DecidedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_ByUserId",
                table: "Reviews",
                column: "ByUserId");

            // Existing V1 reviews: their date is unknown, so they take the completion date of their collaboration when there is one.
            migrationBuilder.Sql("""
                UPDATE "Reviews" r SET "CreatedUtc" = COALESCE(
                    (SELECT c."CompletedUtc" FROM "Collaborations" c WHERE c."Id" = r."ProposalId"),
                    (SELECT p."CreatedUtc" FROM "Proposals" p WHERE p."Id" = r."ProposalId"));
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reviews_NoSelfReview",
                table: "Reviews",
                sql: "\"AuthorId\" <> \"SubjectId\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reviews_Stars",
                table: "Reviews",
                sql: "\"Stars\" BETWEEN 1 AND 5");

            migrationBuilder.CreateIndex(
                name: "IX_CancellationDecisions_DecidedByUserId",
                table: "CancellationDecisions",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CancellationDecisions_DecidedByWorkspaceId",
                table: "CancellationDecisions",
                column: "DecidedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_CancellationRequests_CollaborationId_CreatedUtc",
                table: "CancellationRequests",
                columns: new[] { "CollaborationId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CancellationRequests_RequestedByUserId",
                table: "CancellationRequests",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CancellationRequests_RequestedByWorkspaceId",
                table: "CancellationRequests",
                column: "RequestedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_CompletionDecisions_PartyWorkspaceId",
                table: "CompletionDecisions",
                column: "PartyWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_CompletionDecisions_UserId",
                table: "CompletionDecisions",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_AspNetUsers_ByUserId",
                table: "Reviews",
                column: "ByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Completion and cancellation decisions and reviews are history: never edited or deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_CompletionDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "CompletionDecisions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_CancellationRequests_AppendOnly" BEFORE UPDATE OR DELETE ON "CancellationRequests"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_CancellationDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "CancellationDecisions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_Reviews_AppendOnly" BEFORE UPDATE OR DELETE ON "Reviews"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS "TR_Reviews_AppendOnly" ON "Reviews";""");
            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_AspNetUsers_ByUserId",
                table: "Reviews");

            migrationBuilder.DropTable(
                name: "CancellationDecisions");

            migrationBuilder.DropTable(
                name: "CompletionDecisions");

            migrationBuilder.DropTable(
                name: "CancellationRequests");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_ByUserId",
                table: "Reviews");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reviews_NoSelfReview",
                table: "Reviews");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reviews_Stars",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "ByUserId",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "CreatedUtc",
                table: "Reviews");

            migrationBuilder.AlterColumn<string>(
                name: "Comment",
                table: "Reviews",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(800)",
                oldMaxLength: 800);
        }
    }
}
