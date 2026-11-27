using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DeliverableContentReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PerformanceReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliverableId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    Views = table.Column<long>(type: "bigint", nullable: true),
                    Reach = table.Column<long>(type: "bigint", nullable: true),
                    Likes = table.Column<long>(type: "bigint", nullable: true),
                    Comments = table.Column<long>(type: "bigint", nullable: true),
                    Saves = table.Column<long>(type: "bigint", nullable: true),
                    Clicks = table.Column<long>(type: "bigint", nullable: true),
                    MeasuredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PerformanceReports", x => x.Id);
                    table.CheckConstraint("CK_PerformanceReports_Clicks", "\"Clicks\" IS NULL OR \"Clicks\" >= 0");
                    table.CheckConstraint("CK_PerformanceReports_Comments", "\"Comments\" IS NULL OR \"Comments\" >= 0");
                    table.CheckConstraint("CK_PerformanceReports_Likes", "\"Likes\" IS NULL OR \"Likes\" >= 0");
                    table.CheckConstraint("CK_PerformanceReports_Reach", "\"Reach\" IS NULL OR \"Reach\" >= 0");
                    table.CheckConstraint("CK_PerformanceReports_Saves", "\"Saves\" IS NULL OR \"Saves\" >= 0");
                    table.CheckConstraint("CK_PerformanceReports_Views", "\"Views\" IS NULL OR \"Views\" >= 0");
                    table.ForeignKey(
                        name: "FK_PerformanceReports_AspNetUsers_ByUserId",
                        column: x => x.ByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PerformanceReports_Deliverables_DeliverableId",
                        column: x => x.DeliverableId,
                        principalTable: "Deliverables",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Submissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliverableId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    SubmittedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmittedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Link = table.Column<string>(type: "character varying(1800)", maxLength: 1800, nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Submissions", x => x.Id);
                    table.CheckConstraint("CK_Submissions_Version", "\"VersionNo\" > 0");
                    table.ForeignKey(
                        name: "FK_Submissions_AspNetUsers_SubmittedByUserId",
                        column: x => x.SubmittedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Submissions_Deliverables_DeliverableId",
                        column: x => x.DeliverableId,
                        principalTable: "Deliverables",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Submissions_Workspaces_SubmittedByWorkspaceId",
                        column: x => x.SubmittedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContentReviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewerWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Decision = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Feedback = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentReviews", x => x.Id);
                    table.CheckConstraint("CK_ContentReviews_Feedback", "\"Decision\" <> 'changes_requested' OR length(trim(coalesce(\"Feedback\", ''))) > 0");
                    table.ForeignKey(
                        name: "FK_ContentReviews_AspNetUsers_ReviewerUserId",
                        column: x => x.ReviewerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContentReviews_Submissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalTable: "Submissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ContentReviews_Workspaces_ReviewerWorkspaceId",
                        column: x => x.ReviewerWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Publications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliverableId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Url = table.Column<string>(type: "character varying(1800)", maxLength: 1800, nullable: false),
                    PublishedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Publications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Publications_AspNetUsers_ByUserId",
                        column: x => x.ByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Publications_Deliverables_DeliverableId",
                        column: x => x.DeliverableId,
                        principalTable: "Deliverables",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Publications_Submissions_SubmissionId",
                        column: x => x.SubmissionId,
                        principalTable: "Submissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContentReviews_ReviewerUserId",
                table: "ContentReviews",
                column: "ReviewerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentReviews_ReviewerWorkspaceId",
                table: "ContentReviews",
                column: "ReviewerWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_ContentReviews_SubmissionId",
                table: "ContentReviews",
                column: "SubmissionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PerformanceReports_ByUserId",
                table: "PerformanceReports",
                column: "ByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PerformanceReports_DeliverableId_VersionNo",
                table: "PerformanceReports",
                columns: new[] { "DeliverableId", "VersionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Publications_ByUserId",
                table: "Publications",
                column: "ByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Publications_DeliverableId_CreatedUtc",
                table: "Publications",
                columns: new[] { "DeliverableId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Publications_SubmissionId",
                table: "Publications",
                column: "SubmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_DeliverableId_VersionNo",
                table: "Submissions",
                columns: new[] { "DeliverableId", "VersionNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_SubmittedByUserId",
                table: "Submissions",
                column: "SubmittedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_SubmittedByWorkspaceId",
                table: "Submissions",
                column: "SubmittedByWorkspaceId");

            // V1 delivery links become submission v1 of the collaboration's single legacy deliverable. Completed V1 deals were
            // approved; accepted deals that still had a link had been sent back for changes.
            migrationBuilder.Sql("""
                INSERT INTO "Submissions" ("Id", "DeliverableId", "VersionNo", "SubmittedByWorkspaceId", "Link", "Note", "CreatedUtc")
                SELECT gen_random_uuid(), d."Id", 1, p."CreatorId", left(p."Delivery", 1800), 'Submitted in V1', d."CreatedUtc"
                FROM "Proposals" p JOIN "Deliverables" d ON d."CollaborationId" = p."Id"
                WHERE p."Delivery" IS NOT NULL;

                INSERT INTO "ContentReviews" ("Id", "SubmissionId", "ReviewerWorkspaceId", "Decision", "Feedback", "CreatedUtc")
                SELECT gen_random_uuid(), s."Id", c."OwnerId",
                    CASE WHEN d."Status" = 'approved' THEN 'approved' ELSE 'changes_requested' END,
                    CASE WHEN d."Status" = 'approved' THEN NULL ELSE 'Changes requested in V1' END, s."CreatedUtc"
                FROM "Submissions" s JOIN "Deliverables" d ON d."Id" = s."DeliverableId" JOIN "Collaborations" c ON c."Id" = d."CollaborationId"
                WHERE d."Status" IN ('approved', 'pending');

                UPDATE "Deliverables" d SET "Status" = 'changes_requested'
                WHERE d."Status" = 'pending' AND EXISTS (SELECT 1 FROM "Submissions" s WHERE s."DeliverableId" = d."Id");
                """);

            migrationBuilder.DropColumn(
                name: "Delivery",
                table: "Proposals");

            // Submissions, reviews, publications and results are history: corrections add records, nothing is edited or deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_Submissions_AppendOnly" BEFORE UPDATE OR DELETE ON "Submissions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_ContentReviews_AppendOnly" BEFORE UPDATE OR DELETE ON "ContentReviews"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_Publications_AppendOnly" BEFORE UPDATE OR DELETE ON "Publications"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_PerformanceReports_AppendOnly" BEFORE UPDATE OR DELETE ON "PerformanceReports"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Delivery",
                table: "Proposals",
                type: "text",
                nullable: true);

            // Keep the latest submitted link on the proposal, as V1 did.
            migrationBuilder.Sql("""
                UPDATE "Proposals" p SET "Delivery" = (
                    SELECT s."Link" FROM "Submissions" s JOIN "Deliverables" d ON d."Id" = s."DeliverableId"
                    WHERE d."CollaborationId" = p."Id" AND s."Link" IS NOT NULL ORDER BY s."CreatedUtc" DESC LIMIT 1);
                UPDATE "Deliverables" SET "Status" = 'approved' WHERE "Status" = 'published';
                """);

            migrationBuilder.DropTable(
                name: "ContentReviews");

            migrationBuilder.DropTable(
                name: "PerformanceReports");

            migrationBuilder.DropTable(
                name: "Publications");

            migrationBuilder.DropTable(
                name: "Submissions");
        }
    }
}
