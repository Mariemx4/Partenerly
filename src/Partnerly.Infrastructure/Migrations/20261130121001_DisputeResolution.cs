using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DisputeResolution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "ResolvedByWorkspaceId",
                table: "PaymentDisputeResolutions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<string>(
                name: "Outcome",
                table: "PaymentDisputeResolutions",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AddColumn<Guid>(
                name: "AcceptedReportId",
                table: "PaymentDisputeResolutions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CaseId",
                table: "PaymentDisputeResolutions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AgencyFeeDisputes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    OpenedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    OpenedFrom = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgencyFeeDisputes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputes_AgencyFees_FeeId",
                        column: x => x.FeeId,
                        principalTable: "AgencyFees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputes_AspNetUsers_OpenedByUserId",
                        column: x => x.OpenedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputes_Workspaces_OpenedByWorkspaceId",
                        column: x => x.OpenedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgencyFeeDisputeResolutions",
                columns: table => new
                {
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ResolvedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    AcceptedReportId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgencyFeeDisputeResolutions", x => x.DisputeId);
                    table.CheckConstraint("CK_AgencyFeeDisputeResolutions_Moderated", "(\"Outcome\" IN ('received','withdrawn') AND \"ResolvedByWorkspaceId\" IS NOT NULL AND \"CaseId\" IS NULL) OR (\"Outcome\" IN ('moderated_paid','moderated_pending') AND \"ResolvedByWorkspaceId\" IS NULL AND \"CaseId\" IS NOT NULL AND \"Note\" IS NOT NULL AND length(trim(\"Note\")) >= 10 AND (\"Outcome\" = 'moderated_pending' OR \"AcceptedReportId\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputeResolutions_AgencyFeeDisputes_DisputeId",
                        column: x => x.DisputeId,
                        principalTable: "AgencyFeeDisputes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputeResolutions_AgencyFeeReports_AcceptedReport~",
                        column: x => x.AcceptedReportId,
                        principalTable: "AgencyFeeReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputeResolutions_AspNetUsers_ResolvedByUserId",
                        column: x => x.ResolvedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputeResolutions_ModerationCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "ModerationCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDisputeResolutions_Workspaces_ResolvedByWorkspaceId",
                        column: x => x.ResolvedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputeResolutions_AcceptedReportId",
                table: "PaymentDisputeResolutions",
                column: "AcceptedReportId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentDisputeResolutions_CaseId",
                table: "PaymentDisputeResolutions",
                column: "CaseId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PaymentDisputeResolutions_Moderated",
                table: "PaymentDisputeResolutions",
                sql: "(\"Outcome\" IN ('received','withdrawn') AND \"ResolvedByWorkspaceId\" IS NOT NULL AND \"CaseId\" IS NULL) OR (\"Outcome\" IN ('moderated_paid','moderated_pending') AND \"ResolvedByWorkspaceId\" IS NULL AND \"CaseId\" IS NOT NULL AND \"Note\" IS NOT NULL AND length(trim(\"Note\")) >= 10 AND (\"Outcome\" = 'moderated_pending' OR \"AcceptedReportId\" IS NOT NULL))");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputeResolutions_AcceptedReportId",
                table: "AgencyFeeDisputeResolutions",
                column: "AcceptedReportId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputeResolutions_CaseId",
                table: "AgencyFeeDisputeResolutions",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputeResolutions_ResolvedByUserId",
                table: "AgencyFeeDisputeResolutions",
                column: "ResolvedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputeResolutions_ResolvedByWorkspaceId",
                table: "AgencyFeeDisputeResolutions",
                column: "ResolvedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputes_FeeId_CreatedUtc",
                table: "AgencyFeeDisputes",
                columns: new[] { "FeeId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputes_OpenedByUserId",
                table: "AgencyFeeDisputes",
                column: "OpenedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDisputes_OpenedByWorkspaceId",
                table: "AgencyFeeDisputes",
                column: "OpenedByWorkspaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentDisputeResolutions_ModerationCases_CaseId",
                table: "PaymentDisputeResolutions",
                column: "CaseId",
                principalTable: "ModerationCases",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentDisputeResolutions_PaymentReports_AcceptedReportId",
                table: "PaymentDisputeResolutions",
                column: "AcceptedReportId",
                principalTable: "PaymentReports",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);


            // Agency-fee disputes and their resolutions are append-only, like payment disputes (V2b).
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_AgencyFeeDisputes_AppendOnly" BEFORE UPDATE OR DELETE ON "AgencyFeeDisputes"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_AgencyFeeDisputeResolutions_AppendOnly" BEFORE UPDATE OR DELETE ON "AgencyFeeDisputeResolutions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT 1 FROM "PaymentDisputeResolutions" WHERE "Outcome" IN ('moderated_paid','moderated_pending'))
                       OR EXISTS (SELECT 1 FROM "AgencyFeeDisputes") THEN
                        RAISE EXCEPTION 'Cannot downgrade: V4 dispute history must be retained. Restore a pre-upgrade backup into a separate database instead.';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentDisputeResolutions_ModerationCases_CaseId",
                table: "PaymentDisputeResolutions");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentDisputeResolutions_PaymentReports_AcceptedReportId",
                table: "PaymentDisputeResolutions");

            migrationBuilder.DropTable(
                name: "AgencyFeeDisputeResolutions");

            migrationBuilder.DropTable(
                name: "AgencyFeeDisputes");

            migrationBuilder.DropIndex(
                name: "IX_PaymentDisputeResolutions_AcceptedReportId",
                table: "PaymentDisputeResolutions");

            migrationBuilder.DropIndex(
                name: "IX_PaymentDisputeResolutions_CaseId",
                table: "PaymentDisputeResolutions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PaymentDisputeResolutions_Moderated",
                table: "PaymentDisputeResolutions");

            migrationBuilder.DropColumn(
                name: "AcceptedReportId",
                table: "PaymentDisputeResolutions");

            migrationBuilder.DropColumn(
                name: "CaseId",
                table: "PaymentDisputeResolutions");

            migrationBuilder.AlterColumn<Guid>(
                name: "ResolvedByWorkspaceId",
                table: "PaymentDisputeResolutions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Outcome",
                table: "PaymentDisputeResolutions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(24)",
                oldMaxLength: 24);
        }
    }
}
