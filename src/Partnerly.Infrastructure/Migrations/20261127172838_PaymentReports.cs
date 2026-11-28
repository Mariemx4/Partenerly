using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PaymentDisputes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ObligationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    OpenedFrom = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentDisputes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentDisputes_AspNetUsers_OpenedByUserId",
                        column: x => x.OpenedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentDisputes_PaymentObligations_ObligationId",
                        column: x => x.ObligationId,
                        principalTable: "PaymentObligations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PaymentDisputes_Workspaces_OpenedByWorkspaceId",
                        column: x => x.OpenedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ObligationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TransferredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ProofFileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReportedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReportedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentReports_AspNetUsers_ReportedByUserId",
                        column: x => x.ReportedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentReports_Files_ProofFileId",
                        column: x => x.ProofFileId,
                        principalTable: "Files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentReports_PaymentObligations_ObligationId",
                        column: x => x.ObligationId,
                        principalTable: "PaymentObligations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PaymentReports_Workspaces_ReportedByWorkspaceId",
                        column: x => x.ReportedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentDisputeResolutions",
                columns: table => new
                {
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ResolvedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResolvedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentDisputeResolutions", x => x.DisputeId);
                    table.ForeignKey(
                        name: "FK_PaymentDisputeResolutions_AspNetUsers_ResolvedByUserId",
                        column: x => x.ResolvedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentDisputeResolutions_PaymentDisputes_DisputeId",
                        column: x => x.DisputeId,
                        principalTable: "PaymentDisputes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PaymentDisputeResolutions_Workspaces_ResolvedByWorkspaceId",
                        column: x => x.ResolvedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentReportDecisions",
                columns: table => new
                {
                    ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    Decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DecidedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentReportDecisions", x => x.ReportId);
                    table.CheckConstraint("CK_PaymentReportDecisions_Reason", "\"Decision\" = 'confirmed' OR (\"Reason\" IS NOT NULL AND length(trim(\"Reason\")) > 0)");
                    table.ForeignKey(
                        name: "FK_PaymentReportDecisions_AspNetUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentReportDecisions_PaymentReports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "PaymentReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PaymentReportDecisions_Workspaces_DecidedByWorkspaceId",
                        column: x => x.DecidedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputeResolutions_ResolvedByUserId",
                table: "PaymentDisputeResolutions",
                column: "ResolvedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputeResolutions_ResolvedByWorkspaceId",
                table: "PaymentDisputeResolutions",
                column: "ResolvedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputes_ObligationId_CreatedUtc",
                table: "PaymentDisputes",
                columns: new[] { "ObligationId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputes_OpenedByUserId",
                table: "PaymentDisputes",
                column: "OpenedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputes_OpenedByWorkspaceId",
                table: "PaymentDisputes",
                column: "OpenedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReportDecisions_DecidedByUserId",
                table: "PaymentReportDecisions",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReportDecisions_DecidedByWorkspaceId",
                table: "PaymentReportDecisions",
                column: "DecidedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReports_ObligationId_CreatedUtc",
                table: "PaymentReports",
                columns: new[] { "ObligationId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReports_ProofFileId",
                table: "PaymentReports",
                column: "ProofFileId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReports_ReportedByUserId",
                table: "PaymentReports",
                column: "ReportedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReports_ReportedByWorkspaceId",
                table: "PaymentReports",
                column: "ReportedByWorkspaceId");

            // Interim V2a reports/confirmations become real records (method "other", the original times and users kept).
            migrationBuilder.Sql("""
                INSERT INTO "PaymentReports" ("Id","ObligationId","Method","Reference","TransferredOn","Note","ProofFileId","ReportedByWorkspaceId","ReportedByUserId","CreatedUtc")
                SELECT gen_random_uuid(), o."Id", 'other', 'Recorded before payment reports',
                       COALESCE(o."ReportedUtc", o."PaidUtc", o."CreatedUtc")::date, 'Migrated from the earlier report/confirm step.', NULL,
                       o."PayerId", o."ReportedByUserId", COALESCE(o."ReportedUtc", o."PaidUtc", o."CreatedUtc")
                FROM "PaymentObligations" o WHERE o."Status" IN ('reported','paid');
                INSERT INTO "PaymentReportDecisions" ("ReportId","Decision","Reason","DecidedByWorkspaceId","DecidedByUserId","DecidedUtc")
                SELECT r."Id", 'confirmed', NULL, o."PayeeId", o."ConfirmedByUserId", COALESCE(o."PaidUtc", r."CreatedUtc")
                FROM "PaymentReports" r JOIN "PaymentObligations" o ON o."Id" = r."ObligationId" WHERE o."Status" = 'paid';
                """);
            // Payment history is append-only, like the V2a records.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_PaymentReports_AppendOnly" BEFORE UPDATE OR DELETE ON "PaymentReports"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_PaymentReportDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "PaymentReportDecisions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_PaymentDisputes_AppendOnly" BEFORE UPDATE OR DELETE ON "PaymentDisputes"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_PaymentDisputeResolutions_AppendOnly" BEFORE UPDATE OR DELETE ON "PaymentDisputeResolutions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentObligations_AspNetUsers_ConfirmedByUserId",
                table: "PaymentObligations");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentObligations_AspNetUsers_ReportedByUserId",
                table: "PaymentObligations");

            migrationBuilder.DropIndex(
                name: "IX_PaymentObligations_ConfirmedByUserId",
                table: "PaymentObligations");

            migrationBuilder.DropIndex(
                name: "IX_PaymentObligations_ReportedByUserId",
                table: "PaymentObligations");

            migrationBuilder.DropColumn(
                name: "ConfirmedByUserId",
                table: "PaymentObligations");

            migrationBuilder.DropColumn(
                name: "PaidUtc",
                table: "PaymentObligations");

            migrationBuilder.DropColumn(
                name: "ReportedByUserId",
                table: "PaymentObligations");

            migrationBuilder.DropColumn(
                name: "ReportedUtc",
                table: "PaymentObligations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ConfirmedByUserId",
                table: "PaymentObligations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidUtc",
                table: "PaymentObligations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReportedByUserId",
                table: "PaymentObligations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReportedUtc",
                table: "PaymentObligations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_ConfirmedByUserId",
                table: "PaymentObligations",
                column: "ConfirmedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentObligations_ReportedByUserId",
                table: "PaymentObligations",
                column: "ReportedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentObligations_AspNetUsers_ConfirmedByUserId",
                table: "PaymentObligations",
                column: "ConfirmedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentObligations_AspNetUsers_ReportedByUserId",
                table: "PaymentObligations",
                column: "ReportedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Back to the interim columns: the latest non-rejected report and its confirmation.
            migrationBuilder.Sql("""
                UPDATE "PaymentObligations" o SET "ReportedUtc" = r."CreatedUtc", "ReportedByUserId" = r."ReportedByUserId"
                FROM (SELECT DISTINCT ON (x."ObligationId") x.* FROM "PaymentReports" x
                      WHERE NOT EXISTS (SELECT 1 FROM "PaymentReportDecisions" d WHERE d."ReportId" = x."Id" AND d."Decision" = 'rejected')
                      ORDER BY x."ObligationId", x."CreatedUtc" DESC) r
                WHERE r."ObligationId" = o."Id" AND o."Status" IN ('reported','paid');
                UPDATE "PaymentObligations" o SET "PaidUtc" = d."DecidedUtc", "ConfirmedByUserId" = d."DecidedByUserId"
                FROM "PaymentReportDecisions" d JOIN "PaymentReports" r ON r."Id" = d."ReportId"
                WHERE r."ObligationId" = o."Id" AND d."Decision" = 'confirmed' AND o."Status" = 'paid';
                """);

            migrationBuilder.DropTable(
                name: "PaymentDisputeResolutions");

            migrationBuilder.DropTable(
                name: "PaymentReportDecisions");

            migrationBuilder.DropTable(
                name: "PaymentDisputes");

            migrationBuilder.DropTable(
                name: "PaymentReports");
        }
    }
}
