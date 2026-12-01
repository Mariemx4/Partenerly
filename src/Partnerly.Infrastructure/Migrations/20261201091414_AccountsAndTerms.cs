using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccountsAndTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedUtc",
                table: "UserAccessStates",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SentByUserId",
                table: "Messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ErasedUtc",
                table: "Files",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DataExports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TokenHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DownloadedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataExports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DataExports_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TermsAcceptances",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AcceptedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TermsAcceptances", x => new { x.UserId, x.DocumentType, x.Version });
                    table.CheckConstraint("CK_TermsAcceptances_Document", "\"DocumentType\" IN ('terms','privacy')");
                    table.ForeignKey(
                        name: "FK_TermsAcceptances_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DataExports_UserId_CreatedUtc",
                table: "DataExports",
                columns: new[] { "UserId", "CreatedUtc" });

            // File rows stay append-only except one narrow change: erasing the display name of a file whose blob was deleted
            // with its uploader's account (V4b E1). Terms acceptances are append-only.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION partnerly_files_guard() RETURNS trigger LANGUAGE plpgsql AS $fn$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'Files rows are never deleted';
                    END IF;
                    IF NEW."Id" IS DISTINCT FROM OLD."Id" OR NEW."OwnerWorkspaceId" IS DISTINCT FROM OLD."OwnerWorkspaceId"
                        OR NEW."UploadedByUserId" IS DISTINCT FROM OLD."UploadedByUserId" OR NEW."StorageKey" IS DISTINCT FROM OLD."StorageKey"
                        OR NEW."Kind" IS DISTINCT FROM OLD."Kind" OR NEW."ContentType" IS DISTINCT FROM OLD."ContentType"
                        OR NEW."SizeBytes" IS DISTINCT FROM OLD."SizeBytes" OR NEW."Sha256" IS DISTINCT FROM OLD."Sha256"
                        OR NEW."ScanStatus" IS DISTINCT FROM OLD."ScanStatus" OR NEW."CreatedUtc" IS DISTINCT FROM OLD."CreatedUtc" THEN
                        RAISE EXCEPTION 'File records are append-only';
                    END IF;
                    IF NEW."FileName" IS DISTINCT FROM OLD."FileName" AND (NEW."FileName" <> 'deleted-file' OR NEW."ErasedUtc" IS NULL) THEN
                        RAISE EXCEPTION 'A file name changes only when the file is erased';
                    END IF;
                    IF OLD."ErasedUtc" IS NOT NULL AND NEW."ErasedUtc" IS DISTINCT FROM OLD."ErasedUtc" THEN
                        RAISE EXCEPTION 'An erasure is final';
                    END IF;
                    RETURN NEW;
                END $fn$;
                DROP TRIGGER IF EXISTS "TR_Files_AppendOnly" ON "Files";
                CREATE TRIGGER "TR_Files_Guard" BEFORE UPDATE OR DELETE ON "Files"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_files_guard();
                CREATE TRIGGER "TR_TermsAcceptances_AppendOnly" BEFORE UPDATE OR DELETE ON "TermsAcceptances"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "TR_Files_Guard" ON "Files";
                DROP FUNCTION IF EXISTS partnerly_files_guard();
                CREATE TRIGGER "TR_Files_AppendOnly" BEFORE UPDATE OR DELETE ON "Files"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_append_only();
                """);

            migrationBuilder.DropTable(
                name: "DataExports");

            migrationBuilder.DropTable(
                name: "TermsAcceptances");

            migrationBuilder.DropColumn(
                name: "DeletedUtc",
                table: "UserAccessStates");

            migrationBuilder.DropColumn(
                name: "SentByUserId",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "ErasedUtc",
                table: "Files");
        }
    }
}
