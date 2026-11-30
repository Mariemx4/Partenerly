using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Partnerly.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ClientDetailsAndNetwork : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClientDetails",
                columns: table => new
                {
                    AgencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    AccountManagerMembershipId = table.Column<Guid>(type: "uuid", nullable: true),
                    Budget = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    AgencyFee = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false, defaultValue: "TND"),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientDetails", x => new { x.AgencyId, x.ClientId });
                    table.CheckConstraint("CK_ClientDetails_Budget", "\"Budget\" IS NULL OR \"Budget\" >= 0");
                    table.CheckConstraint("CK_ClientDetails_Fee", "\"AgencyFee\" IS NULL OR \"AgencyFee\" >= 0");
                    table.ForeignKey(
                        name: "FK_ClientDetails_AspNetUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClientDetails_Memberships_AccountManagerMembershipId",
                        column: x => x.AccountManagerMembershipId,
                        principalTable: "Memberships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ClientDetails_Workspaces_AgencyId",
                        column: x => x.AgencyId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClientDetails_Workspaces_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CreatorNetwork",
                columns: table => new
                {
                    AgencyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AddedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreatorNetwork", x => new { x.AgencyId, x.CreatorId });
                    table.ForeignKey(
                        name: "FK_CreatorNetwork_AspNetUsers_AddedByUserId",
                        column: x => x.AddedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreatorNetwork_Workspaces_AgencyId",
                        column: x => x.AgencyId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CreatorNetwork_Workspaces_CreatorId",
                        column: x => x.CreatorId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClientDetails_AccountManagerMembershipId",
                table: "ClientDetails",
                column: "AccountManagerMembershipId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDetails_ClientId",
                table: "ClientDetails",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDetails_UpdatedByUserId",
                table: "ClientDetails",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CreatorNetwork_AddedByUserId",
                table: "CreatorNetwork",
                column: "AddedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CreatorNetwork_CreatorId",
                table: "CreatorNetwork",
                column: "CreatorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClientDetails");

            migrationBuilder.DropTable(
                name: "CreatorNetwork");
        }
    }
}
