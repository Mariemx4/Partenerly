using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WorkspacesAndMemberships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Campaigns_Profiles_OwnerId",
                table: "Campaigns");

            migrationBuilder.DropForeignKey(
                name: "FK_Grants_Profiles_DelegateId",
                table: "Grants");

            migrationBuilder.DropForeignKey(
                name: "FK_Grants_Profiles_OwnerId",
                table: "Grants");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Profiles_SenderId",
                table: "Messages");

            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_Profiles_RecipientId",
                table: "Notifications");

            migrationBuilder.DropForeignKey(
                name: "FK_OfferVersions_Profiles_AuthorId",
                table: "OfferVersions");

            migrationBuilder.DropForeignKey(
                name: "FK_Proposals_Profiles_CreatorId",
                table: "Proposals");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Profiles_AuthorId",
                table: "Reviews");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Profiles_SubjectId",
                table: "Reviews");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "Proposals",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "TND");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "OfferVersions",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "TND");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "Campaigns",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "TND");

            migrationBuilder.CreateTable(
                name: "AuditEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OccurredUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Details = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "PlatformAdmins",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    GrantedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    GrantedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAdmins", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_PlatformAdmins_AspNetUsers_GrantedBy",
                        column: x => x.GrantedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PlatformAdmins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Roles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Roles", x => x.Id);
                });

            // Data migration: every existing Profile becomes a Workspace with the same Id, so every campaign,
            // proposal, partnership, message, grant, notification, meeting and review keeps pointing at it.
            migrationBuilder.DropForeignKey(name: "FK_Profiles_AspNetUsers_Id", table: "Profiles");
            migrationBuilder.DropPrimaryKey(name: "PK_Profiles", table: "Profiles");
            migrationBuilder.RenameTable(name: "Profiles", newName: "Workspaces");
            migrationBuilder.RenameColumn(name: "Kind", table: "Workspaces", newName: "Type");
            migrationBuilder.Sql("UPDATE \"Workspaces\" SET \"Type\" = lower(\"Type\");");
            migrationBuilder.AlterColumn<string>(name: "Type", table: "Workspaces", type: "character varying(16)", maxLength: 16, nullable: false, oldClrType: typeof(string), oldType: "text");
            migrationBuilder.AlterColumn<string>(name: "Name", table: "Workspaces", type: "character varying(80)", maxLength: 80, nullable: false, oldClrType: typeof(string), oldType: "text");
            migrationBuilder.AlterColumn<string>(name: "City", table: "Workspaces", type: "character varying(80)", maxLength: 80, nullable: false, oldClrType: typeof(string), oldType: "text");
            migrationBuilder.AlterColumn<string>(name: "Specialty", table: "Workspaces", type: "character varying(100)", maxLength: 100, nullable: false, oldClrType: typeof(string), oldType: "text");
            migrationBuilder.AlterColumn<string>(name: "Bio", table: "Workspaces", type: "character varying(1500)", maxLength: 1500, nullable: false, oldClrType: typeof(string), oldType: "text");
            migrationBuilder.AlterColumn<string>(name: "Photo", table: "Workspaces", type: "character varying(300)", maxLength: 300, nullable: true, oldClrType: typeof(string), oldType: "text", oldNullable: true);
            migrationBuilder.Sql("""
                ALTER TABLE "Workspaces" ADD COLUMN "Status" character varying(16) NOT NULL DEFAULT 'active';
                ALTER TABLE "Workspaces" ALTER COLUMN "Status" DROP DEFAULT;
                ALTER TABLE "Workspaces" ADD COLUMN "CreatedBy" uuid;
                UPDATE "Workspaces" SET "CreatedBy" = "Id";
                ALTER TABLE "Workspaces" ALTER COLUMN "CreatedBy" SET NOT NULL;
                ALTER TABLE "Workspaces" ADD COLUMN "CreatedUtc" timestamp with time zone NOT NULL DEFAULT now();
                ALTER TABLE "Workspaces" ALTER COLUMN "CreatedUtc" DROP DEFAULT;
                """);
            migrationBuilder.AddPrimaryKey(name: "PK_Workspaces", table: "Workspaces", column: "Id");
            migrationBuilder.AddForeignKey(name: "FK_Workspaces_AspNetUsers_CreatedBy", table: "Workspaces", column: "CreatedBy",
                principalTable: "AspNetUsers", principalColumn: "Id", onDelete: ReferentialAction.Restrict);

            migrationBuilder.CreateTable(
                name: "RolePermissions",
                columns: table => new
                {
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    PermissionCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermissions", x => new { x.RoleId, x.PermissionCode });
                    table.ForeignKey(
                        name: "FK_RolePermissions_Permissions_PermissionCode",
                        column: x => x.PermissionCode,
                        principalTable: "Permissions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RolePermissions_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Invitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InvitedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    AcceptedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitations", x => x.Id);
                    table.CheckConstraint("CK_Invitations_Accepted", "\"Status\" <> 'accepted' OR (\"AcceptedBy\" IS NOT NULL AND \"AcceptedUtc\" IS NOT NULL)");
                    table.CheckConstraint("CK_Invitations_Expiry", "\"ExpiresUtc\" > \"CreatedUtc\"");
                    table.ForeignKey(
                        name: "FK_Invitations_AspNetUsers_AcceptedBy",
                        column: x => x.AcceptedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invitations_AspNetUsers_InvitedByUserId",
                        column: x => x.InvitedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invitations_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invitations_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Memberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InvitedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    JoinedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memberships", x => x.Id);
                    table.CheckConstraint("CK_Memberships_RevokedUtc", "\"Status\" <> 'revoked' OR \"RevokedUtc\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_Memberships_AspNetUsers_InvitedBy",
                        column: x => x.InvitedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Memberships_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Memberships_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Memberships_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Code", "Description" },
                values: new object[,]
                {
                    { "agency_fee.manage", "Manage agency service records" },
                    { "application.send", "Apply to campaign" },
                    { "calendar.manage", "Manage events and RSVP" },
                    { "calendar.read", "Read calendar" },
                    { "campaign.create", "Create campaign" },
                    { "campaign.read", "View campaigns" },
                    { "campaign.update", "Edit campaign or review applications" },
                    { "case.report", "Report issue" },
                    { "client.assign", "Assign agency members to mandates" },
                    { "collaboration.cancel", "Request cancellation" },
                    { "collaboration.complete", "Confirm completion" },
                    { "collaboration.read", "View shared collaboration" },
                    { "content.approve", "Review content" },
                    { "content.submit", "Submit content and publication" },
                    { "deliverable.manage", "Add operational tasks" },
                    { "directory.read", "Discover and read public directory" },
                    { "directory.save", "Save profiles" },
                    { "file.share", "Share files" },
                    { "finance.read", "Read financial data" },
                    { "mandate.manage", "Approve or revoke agency delegation" },
                    { "message.read", "Read conversation" },
                    { "message.send", "Send message" },
                    { "payment.confirm", "Confirm receipt" },
                    { "payment.report", "Report transfer" },
                    { "proposal.accept", "Accept commercial terms" },
                    { "proposal.read", "View proposals" },
                    { "proposal.send", "Create or counteroffer" },
                    { "report.read", "Read results" },
                    { "report.submit", "Report results" },
                    { "review.write", "Leave review" },
                    { "subscription.manage", "Manage plan" },
                    { "team.invite", "Invite a member" },
                    { "team.manage", "Change memberships" },
                    { "workspace.manage", "Edit organization profile and settings" }
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Code", "Name", "WorkspaceType" },
                values: new object[,]
                {
                    { new Guid("2a000000-0000-4000-8000-000000000101"), "owner", "Owner", "brand" },
                    { new Guid("2a000000-0000-4000-8000-000000000102"), "marketing_manager", "Marketing Manager", "brand" },
                    { new Guid("2a000000-0000-4000-8000-000000000103"), "content_manager", "Content Manager", "brand" },
                    { new Guid("2a000000-0000-4000-8000-000000000104"), "finance", "Finance", "brand" },
                    { new Guid("2a000000-0000-4000-8000-000000000105"), "viewer", "Viewer", "brand" },
                    { new Guid("2a000000-0000-4000-8000-000000000201"), "owner", "Owner", "agency" },
                    { new Guid("2a000000-0000-4000-8000-000000000202"), "account_manager", "Account Manager", "agency" },
                    { new Guid("2a000000-0000-4000-8000-000000000203"), "content_manager", "Content Manager", "agency" },
                    { new Guid("2a000000-0000-4000-8000-000000000204"), "finance", "Finance", "agency" },
                    { new Guid("2a000000-0000-4000-8000-000000000205"), "viewer", "Viewer", "agency" },
                    { new Guid("2a000000-0000-4000-8000-000000000301"), "owner", "Owner", "creator" }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionCode", "RoleId" },
                values: new object[,]
                {
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "campaign.create", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "campaign.update", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "case.report", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "collaboration.cancel", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "collaboration.complete", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "content.approve", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "deliverable.manage", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "directory.save", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "finance.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "mandate.manage", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "payment.confirm", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "payment.report", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "proposal.accept", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "proposal.send", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "review.write", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "subscription.manage", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "team.invite", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "team.manage", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "workspace.manage", new Guid("2a000000-0000-4000-8000-000000000101") },
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "campaign.create", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "campaign.update", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "case.report", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "content.approve", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "deliverable.manage", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "directory.save", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "proposal.send", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000102") },
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "content.approve", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000103") },
                    { "finance.read", new Guid("2a000000-0000-4000-8000-000000000104") },
                    { "payment.confirm", new Guid("2a000000-0000-4000-8000-000000000104") },
                    { "payment.report", new Guid("2a000000-0000-4000-8000-000000000104") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000105") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000105") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000105") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000105") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000105") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000105") },
                    { "agency_fee.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "application.send", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "campaign.create", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "campaign.update", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "case.report", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "client.assign", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "collaboration.cancel", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "collaboration.complete", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "content.approve", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "content.submit", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "deliverable.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "directory.save", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "finance.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "mandate.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "payment.confirm", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "payment.report", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "proposal.accept", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "proposal.send", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "report.submit", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "review.write", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "subscription.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "team.invite", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "team.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "workspace.manage", new Guid("2a000000-0000-4000-8000-000000000201") },
                    { "application.send", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "campaign.create", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "campaign.update", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "case.report", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "content.approve", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "content.submit", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "deliverable.manage", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "directory.save", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "proposal.send", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "report.submit", new Guid("2a000000-0000-4000-8000-000000000202") },
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "content.approve", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "content.submit", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "report.submit", new Guid("2a000000-0000-4000-8000-000000000203") },
                    { "agency_fee.manage", new Guid("2a000000-0000-4000-8000-000000000204") },
                    { "finance.read", new Guid("2a000000-0000-4000-8000-000000000204") },
                    { "payment.confirm", new Guid("2a000000-0000-4000-8000-000000000204") },
                    { "payment.report", new Guid("2a000000-0000-4000-8000-000000000204") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000205") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000205") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000205") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000205") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000205") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000205") },
                    { "application.send", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "calendar.manage", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "calendar.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "campaign.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "case.report", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "collaboration.cancel", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "collaboration.complete", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "collaboration.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "content.submit", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "directory.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "directory.save", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "file.share", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "finance.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "mandate.manage", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "message.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "message.send", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "payment.confirm", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "payment.report", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "proposal.accept", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "proposal.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "proposal.send", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "report.read", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "report.submit", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "review.write", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "subscription.manage", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "team.invite", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "team.manage", new Guid("2a000000-0000-4000-8000-000000000301") },
                    { "workspace.manage", new Guid("2a000000-0000-4000-8000-000000000301") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_UserId_OccurredUtc",
                table: "AuditEntries",
                columns: new[] { "UserId", "OccurredUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_WorkspaceId_OccurredUtc",
                table: "AuditEntries",
                columns: new[] { "WorkspaceId", "OccurredUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_AcceptedBy",
                table: "Invitations",
                column: "AcceptedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_InvitedByUserId",
                table: "Invitations",
                column: "InvitedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_RoleId",
                table: "Invitations",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_TokenHash",
                table: "Invitations",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_WorkspaceId_Email_Status",
                table: "Invitations",
                columns: new[] { "WorkspaceId", "Email", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_InvitedBy",
                table: "Memberships",
                column: "InvitedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_RoleId",
                table: "Memberships",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_UserId_WorkspaceId",
                table: "Memberships",
                columns: new[] { "UserId", "WorkspaceId" },
                unique: true,
                filter: "\"Status\" <> 'revoked'");

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_WorkspaceId_Status",
                table: "Memberships",
                columns: new[] { "WorkspaceId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAdmins_GrantedBy",
                table: "PlatformAdmins",
                column: "GrantedBy");

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_PermissionCode",
                table: "RolePermissions",
                column: "PermissionCode");

            migrationBuilder.CreateIndex(
                name: "IX_Roles_WorkspaceType_Code",
                table: "Roles",
                columns: new[] { "WorkspaceType", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_CreatedBy",
                table: "Workspaces",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_Workspaces_Listed_HiddenByModerator",
                table: "Workspaces",
                columns: new[] { "Listed", "HiddenByModerator" });

            migrationBuilder.AddForeignKey(
                name: "FK_Campaigns_Workspaces_OwnerId",
                table: "Campaigns",
                column: "OwnerId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Grants_Workspaces_DelegateId",
                table: "Grants",
                column: "DelegateId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Grants_Workspaces_OwnerId",
                table: "Grants",
                column: "OwnerId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Workspaces_SenderId",
                table: "Messages",
                column: "SenderId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_Workspaces_RecipientId",
                table: "Notifications",
                column: "RecipientId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OfferVersions_Workspaces_AuthorId",
                table: "OfferVersions",
                column: "AuthorId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Proposals_Workspaces_CreatorId",
                table: "Proposals",
                column: "CreatorId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Workspaces_AuthorId",
                table: "Reviews",
                column: "AuthorId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Workspaces_SubjectId",
                table: "Reviews",
                column: "SubjectId",
                principalTable: "Workspaces",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // Each former profile owner becomes the active owner of their workspace.
            migrationBuilder.Sql("""
                INSERT INTO "Memberships" ("Id", "UserId", "WorkspaceId", "RoleId", "Status", "JoinedUtc")
                SELECT gen_random_uuid(), w."CreatedBy", w."Id", r."Id", 'active', w."CreatedUtc"
                FROM "Workspaces" w
                JOIN "Roles" r ON r."WorkspaceType" = w."Type" AND r."Code" = 'owner'
                WHERE NOT EXISTS (SELECT 1 FROM "Memberships" m WHERE m."UserId" = w."CreatedBy" AND m."WorkspaceId" = w."Id");
                """);
            // The Identity "Moderator" role is replaced by PlatformAdmins.
            migrationBuilder.Sql("""
                INSERT INTO "PlatformAdmins" ("UserId", "Role", "GrantedBy", "Active", "GrantedUtc")
                SELECT ur."UserId", 'moderator', NULL, TRUE, now()
                FROM "AspNetUserRoles" ur JOIN "AspNetRoles" ar ON ar."Id" = ur."RoleId"
                WHERE ar."NormalizedName" = 'MODERATOR'
                ON CONFLICT ("UserId") DO NOTHING;
                DELETE FROM "AspNetUserRoles" ur USING "AspNetRoles" ar WHERE ar."Id" = ur."RoleId" AND ar."NormalizedName" = 'MODERATOR';
                """);
            // The audit log is append-only at the database level too.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION partnerly_audit_append_only() RETURNS trigger LANGUAGE plpgsql AS $fn$
                BEGIN
                    RAISE EXCEPTION 'AuditEntries is append-only';
                END
                $fn$;
                CREATE TRIGGER "TR_AuditEntries_NoUpdateDelete" BEFORE UPDATE OR DELETE ON "AuditEntries"
                    FOR EACH ROW EXECUTE FUNCTION partnerly_audit_append_only();
                CREATE TRIGGER "TR_AuditEntries_NoTruncate" BEFORE TRUNCATE ON "AuditEntries"
                    FOR EACH STATEMENT EXECUTE FUNCTION partnerly_audit_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Campaigns_Workspaces_OwnerId",
                table: "Campaigns");

            migrationBuilder.DropForeignKey(
                name: "FK_Grants_Workspaces_DelegateId",
                table: "Grants");

            migrationBuilder.DropForeignKey(
                name: "FK_Grants_Workspaces_OwnerId",
                table: "Grants");

            migrationBuilder.DropForeignKey(
                name: "FK_Messages_Workspaces_SenderId",
                table: "Messages");

            migrationBuilder.DropForeignKey(
                name: "FK_Notifications_Workspaces_RecipientId",
                table: "Notifications");

            migrationBuilder.DropForeignKey(
                name: "FK_OfferVersions_Workspaces_AuthorId",
                table: "OfferVersions");

            migrationBuilder.DropForeignKey(
                name: "FK_Proposals_Workspaces_CreatorId",
                table: "Proposals");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Workspaces_AuthorId",
                table: "Reviews");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Workspaces_SubjectId",
                table: "Reviews");

            migrationBuilder.DropTable(
                name: "AuditEntries");

            migrationBuilder.DropTable(
                name: "Invitations");

            migrationBuilder.DropTable(
                name: "Memberships");

            migrationBuilder.DropTable(
                name: "PlatformAdmins");

            migrationBuilder.DropTable(
                name: "RolePermissions");

            migrationBuilder.DropTable(
                name: "Permissions");

            migrationBuilder.DropTable(
                name: "Roles");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "Proposals");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "OfferVersions");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "Campaigns");

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS partnerly_audit_append_only() CASCADE;");
            migrationBuilder.DropForeignKey(name: "FK_Workspaces_AspNetUsers_CreatedBy", table: "Workspaces");
            migrationBuilder.DropIndex(name: "IX_Workspaces_CreatedBy", table: "Workspaces");
            migrationBuilder.DropIndex(name: "IX_Workspaces_Listed_HiddenByModerator", table: "Workspaces");
            migrationBuilder.DropPrimaryKey(name: "PK_Workspaces", table: "Workspaces");
            migrationBuilder.Sql("""
                DELETE FROM "Workspaces" WHERE "Id" NOT IN (SELECT "Id" FROM "AspNetUsers");
                ALTER TABLE "Workspaces" DROP COLUMN "Status", DROP COLUMN "CreatedBy", DROP COLUMN "CreatedUtc";
                UPDATE "Workspaces" SET "Type" = initcap("Type");
                ALTER TABLE "Workspaces" ALTER COLUMN "Type" TYPE text, ALTER COLUMN "Name" TYPE text, ALTER COLUMN "City" TYPE text,
                    ALTER COLUMN "Specialty" TYPE text, ALTER COLUMN "Bio" TYPE text, ALTER COLUMN "Photo" TYPE text;
                """);
            migrationBuilder.RenameColumn(name: "Type", table: "Workspaces", newName: "Kind");
            migrationBuilder.RenameTable(name: "Workspaces", newName: "Profiles");
            migrationBuilder.AddPrimaryKey(name: "PK_Profiles", table: "Profiles", column: "Id");
            migrationBuilder.AddForeignKey(name: "FK_Profiles_AspNetUsers_Id", table: "Profiles", column: "Id",
                principalTable: "AspNetUsers", principalColumn: "Id", onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Campaigns_Profiles_OwnerId",
                table: "Campaigns",
                column: "OwnerId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Grants_Profiles_DelegateId",
                table: "Grants",
                column: "DelegateId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Grants_Profiles_OwnerId",
                table: "Grants",
                column: "OwnerId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Messages_Profiles_SenderId",
                table: "Messages",
                column: "SenderId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Notifications_Profiles_RecipientId",
                table: "Notifications",
                column: "RecipientId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OfferVersions_Profiles_AuthorId",
                table: "OfferVersions",
                column: "AuthorId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Proposals_Profiles_CreatorId",
                table: "Proposals",
                column: "CreatorId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Profiles_AuthorId",
                table: "Reviews",
                column: "AuthorId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Profiles_SubjectId",
                table: "Reviews",
                column: "SubjectId",
                principalTable: "Profiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
