using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProfilesAndRelationships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AvatarFileId",
                table: "Workspaces",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                table: "Workspaces",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CoverFileId",
                table: "Workspaces",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowRates",
                table: "Workspaces",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "PortfolioItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    FileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExternalUrl = table.Column<string>(type: "character varying(1800)", maxLength: 1800, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PortfolioItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PortfolioItems_Files_FileId",
                        column: x => x.FileId,
                        principalTable: "Files",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PortfolioItems_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RateCardItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Service = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "TND"),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RateCardItems", x => x.Id);
                    table.CheckConstraint("CK_RateCardItems_Amount", "\"Amount\" > 0");
                    table.ForeignKey(
                        name: "FK_RateCardItems_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SavedProfiles",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SavedWorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SavedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    SavedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedProfiles", x => new { x.WorkspaceId, x.SavedWorkspaceId });
                    table.CheckConstraint("CK_SavedProfiles_NotSelf", "\"WorkspaceId\" <> \"SavedWorkspaceId\"");
                    table.ForeignKey(
                        name: "FK_SavedProfiles_AspNetUsers_SavedByUserId",
                        column: x => x.SavedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SavedProfiles_Workspaces_SavedWorkspaceId",
                        column: x => x.SavedWorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SavedProfiles_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SocialAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Platform = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Handle = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Url = table.Column<string>(type: "character varying(1800)", maxLength: 1800, nullable: false),
                    Followers = table.Column<long>(type: "bigint", nullable: true),
                    MeasuredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SocialAccounts", x => x.Id);
                    table.CheckConstraint("CK_SocialAccounts_Followers", "\"Followers\" IS NULL OR \"Followers\" >= 0");
                    table.ForeignKey(
                        name: "FK_SocialAccounts_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserPreferences",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmailProposals = table.Column<bool>(type: "boolean", nullable: false),
                    EmailContent = table.Column<bool>(type: "boolean", nullable: false),
                    EmailPayments = table.Column<bool>(type: "boolean", nullable: false),
                    EmailMeetings = table.Column<bool>(type: "boolean", nullable: false),
                    EmailMessages = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserPreferences", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_UserPreferences_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkspaceCategories",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceCategories", x => new { x.WorkspaceId, x.Category });
                    table.ForeignKey(
                        name: "FK_WorkspaceCategories_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkspaceLanguages",
                columns: table => new
                {
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceLanguages", x => new { x.WorkspaceId, x.Code });
                    table.ForeignKey(
                        name: "FK_WorkspaceLanguages_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_AvatarFileId",
                table: "Workspaces",
                column: "AvatarFileId");

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_CoverFileId",
                table: "Workspaces",
                column: "CoverFileId");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioItems_FileId",
                table: "PortfolioItems",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioItems_WorkspaceId_SortOrder",
                table: "PortfolioItems",
                columns: new[] { "WorkspaceId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_RateCardItems_WorkspaceId",
                table: "RateCardItems",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedProfiles_SavedByUserId",
                table: "SavedProfiles",
                column: "SavedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedProfiles_SavedWorkspaceId",
                table: "SavedProfiles",
                column: "SavedWorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_SocialAccounts_WorkspaceId_Platform_Handle",
                table: "SocialAccounts",
                columns: new[] { "WorkspaceId", "Platform", "Handle" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceCategories_Category",
                table: "WorkspaceCategories",
                column: "Category");

            migrationBuilder.AddForeignKey(
                name: "FK_Workspaces_Files_AvatarFileId",
                table: "Workspaces",
                column: "AvatarFileId",
                principalTable: "Files",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Workspaces_Files_CoverFileId",
                table: "Workspaces",
                column: "CoverFileId",
                principalTable: "Files",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Workspaces_Files_AvatarFileId",
                table: "Workspaces");

            migrationBuilder.DropForeignKey(
                name: "FK_Workspaces_Files_CoverFileId",
                table: "Workspaces");

            migrationBuilder.DropTable(
                name: "PortfolioItems");

            migrationBuilder.DropTable(
                name: "RateCardItems");

            migrationBuilder.DropTable(
                name: "SavedProfiles");

            migrationBuilder.DropTable(
                name: "SocialAccounts");

            migrationBuilder.DropTable(
                name: "UserPreferences");

            migrationBuilder.DropTable(
                name: "WorkspaceCategories");

            migrationBuilder.DropTable(
                name: "WorkspaceLanguages");

            migrationBuilder.DropIndex(
                name: "IX_Workspaces_AvatarFileId",
                table: "Workspaces");

            migrationBuilder.DropIndex(
                name: "IX_Workspaces_CoverFileId",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "AvatarFileId",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "ContactEmail",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "CoverFileId",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "ShowRates",
                table: "Workspaces");
        }
    }
}
