using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ActingForClients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ReleasedFee",
                table: "Proposals",
                type: "numeric",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsClientApproval",
                table: "OfferVersions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "PreparedByAgencyId",
                table: "OfferVersions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ActingWorkspaceId",
                table: "AuditEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MandateVersionId",
                table: "AuditEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MembershipId",
                table: "AuditEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OfferApprovals",
                columns: table => new
                {
                    VersionId = table.Column<long>(type: "bigint", nullable: false),
                    Approved = table.Column<bool>(type: "boolean", nullable: false),
                    DecidedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfferApprovals", x => x.VersionId);
                    table.ForeignKey(
                        name: "FK_OfferApprovals_AspNetUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OfferApprovals_OfferVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "OfferVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OfferApprovals_Workspaces_DecidedByWorkspaceId",
                        column: x => x.DecidedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfferApprovals_DecidedByUserId",
                table: "OfferApprovals",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OfferApprovals_DecidedByWorkspaceId",
                table: "OfferApprovals",
                column: "DecidedByWorkspaceId");

            // Existing proposals were all sent directly: what the counterparty sees is the latest fee. Old audit entries
            // stay as written (the audit log is append-only); a null acting workspace means a direct action.
            migrationBuilder.Sql("""
                UPDATE "Proposals" SET "ReleasedFee" = "Fee";
                CREATE TRIGGER "TR_OfferApprovals_AppendOnly" BEFORE UPDATE OR DELETE ON "OfferApprovals"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // V2 has no client-approval stage: an offer that was never released counts as withdrawn (it was never sent).
            migrationBuilder.Sql("""UPDATE "Proposals" SET "Stage" = 'Withdrawn' WHERE "Stage" = 'ClientApproval';""");

            migrationBuilder.DropTable(
                name: "OfferApprovals");

            migrationBuilder.DropColumn(
                name: "ReleasedFee",
                table: "Proposals");

            migrationBuilder.DropColumn(
                name: "NeedsClientApproval",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "PreparedByAgencyId",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "ActingWorkspaceId",
                table: "AuditEntries");

            migrationBuilder.DropColumn(
                name: "MandateVersionId",
                table: "AuditEntries");

            migrationBuilder.DropColumn(
                name: "MembershipId",
                table: "AuditEntries");
        }
    }
}
