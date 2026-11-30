using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AgencyFees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgencyFees",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AgencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    MandateId = table.Column<Guid>(type: "uuid", nullable: false),
                    MandateVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "TND"),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CancelledUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgencyFees", x => x.Id);
                    table.CheckConstraint("CK_AgencyFees_Amount", "\"Amount\" > 0");
                    table.CheckConstraint("CK_AgencyFees_Parties", "\"AgencyId\" <> \"ClientId\"");
                    table.ForeignKey(
                        name: "FK_AgencyFees_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFees_MandateVersions_MandateVersionId",
                        column: x => x.MandateVersionId,
                        principalTable: "MandateVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFees_Mandates_MandateId",
                        column: x => x.MandateId,
                        principalTable: "Mandates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFees_Workspaces_AgencyId",
                        column: x => x.AgencyId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFees_Workspaces_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgencyFeeReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FeeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TransferredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReportedByWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReportedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgencyFeeReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgencyFeeReports_AgencyFees_FeeId",
                        column: x => x.FeeId,
                        principalTable: "AgencyFees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeReports_AspNetUsers_ReportedByUserId",
                        column: x => x.ReportedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeReports_Workspaces_ReportedByWorkspaceId",
                        column: x => x.ReportedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgencyFeeDecisions",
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
                    table.PrimaryKey("PK_AgencyFeeDecisions", x => x.ReportId);
                    table.CheckConstraint("CK_AgencyFeeDecisions_Reason", "\"Decision\" = 'confirmed' OR (\"Reason\" IS NOT NULL AND length(trim(\"Reason\")) > 0)");
                    table.ForeignKey(
                        name: "FK_AgencyFeeDecisions_AgencyFeeReports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "AgencyFeeReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDecisions_AspNetUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgencyFeeDecisions_Workspaces_DecidedByWorkspaceId",
                        column: x => x.DecidedByWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDecisions_DecidedByUserId",
                table: "AgencyFeeDecisions",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeDecisions_DecidedByWorkspaceId",
                table: "AgencyFeeDecisions",
                column: "DecidedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeReports_FeeId_CreatedUtc",
                table: "AgencyFeeReports",
                columns: new[] { "FeeId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeReports_ReportedByUserId",
                table: "AgencyFeeReports",
                column: "ReportedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFeeReports_ReportedByWorkspaceId",
                table: "AgencyFeeReports",
                column: "ReportedByWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFees_AgencyId_MandateId",
                table: "AgencyFees",
                columns: new[] { "AgencyId", "MandateId" });

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFees_ClientId_DueOn",
                table: "AgencyFees",
                columns: new[] { "ClientId", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFees_CreatedByUserId",
                table: "AgencyFees",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFees_MandateId",
                table: "AgencyFees",
                column: "MandateId");

            migrationBuilder.CreateIndex(
                name: "IX_AgencyFees_MandateVersionId",
                table: "AgencyFees",
                column: "MandateVersionId");

            // Reports and decisions are history. A fee's amount, currency, parties and terms never change after it is
            // recorded (only its status, cancellation time and revision move), and a fee is never deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER "TR_AgencyFeeReports_AppendOnly" BEFORE UPDATE OR DELETE ON "AgencyFeeReports"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE TRIGGER "TR_AgencyFeeDecisions_AppendOnly" BEFORE UPDATE OR DELETE ON "AgencyFeeDecisions"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                CREATE OR REPLACE FUNCTION partnerly_agency_fee_fixed() RETURNS trigger LANGUAGE plpgsql AS $fn$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'AgencyFees rows are never deleted';
                    END IF;
                    IF NEW."Amount" IS DISTINCT FROM OLD."Amount" OR NEW."Currency" IS DISTINCT FROM OLD."Currency"
                        OR NEW."AgencyId" IS DISTINCT FROM OLD."AgencyId" OR NEW."ClientId" IS DISTINCT FROM OLD."ClientId"
                        OR NEW."MandateId" IS DISTINCT FROM OLD."MandateId" OR NEW."MandateVersionId" IS DISTINCT FROM OLD."MandateVersionId"
                        OR NEW."Kind" IS DISTINCT FROM OLD."Kind" OR NEW."Title" IS DISTINCT FROM OLD."Title"
                        OR NEW."DueOn" IS DISTINCT FROM OLD."DueOn" OR NEW."CreatedUtc" IS DISTINCT FROM OLD."CreatedUtc"
                        OR NEW."CreatedByUserId" IS DISTINCT FROM OLD."CreatedByUserId" THEN
                        RAISE EXCEPTION 'An agency fee''s amount and terms are immutable';
                    END IF;
                    RETURN NEW;
                END
                $fn$;
                CREATE TRIGGER "TR_AgencyFees_Fixed" BEFORE UPDATE OR DELETE ON "AgencyFees"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_agency_fee_fixed();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_AgencyFees_Fixed" ON "AgencyFees";
                DROP FUNCTION IF EXISTS partnerly_agency_fee_fixed();
                DROP TRIGGER IF EXISTS "TR_AgencyFeeDecisions_AppendOnly" ON "AgencyFeeDecisions";
                DROP TRIGGER IF EXISTS "TR_AgencyFeeReports_AppendOnly" ON "AgencyFeeReports";
                """);

            migrationBuilder.DropTable(
                name: "AgencyFeeDecisions");

            migrationBuilder.DropTable(
                name: "AgencyFeeReports");

            migrationBuilder.DropTable(
                name: "AgencyFees");
        }
    }
}
