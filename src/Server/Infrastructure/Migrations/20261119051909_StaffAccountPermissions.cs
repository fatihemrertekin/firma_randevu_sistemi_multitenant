using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StaffAccountPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PermissionTokenHash",
                table: "StaffInvitations",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StaffPermissions",
                table: "StaffInvitations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "StaffAccountPermissions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Permissions = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffAccountPermissions", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_StaffAccountPermissions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StaffPermissionAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Previous = table.Column<int>(type: "integer", nullable: false),
                    Current = table.Column<int>(type: "integer", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffPermissionAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StaffPermissionAudits_AspNetUsers_ActorId",
                        column: x => x.ActorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StaffPermissionAudits_AspNetUsers_StaffId",
                        column: x => x.StaffId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StaffPermissionAudits_ActorId",
                table: "StaffPermissionAudits",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_StaffPermissionAudits_OccurredAt_Id",
                table: "StaffPermissionAudits",
                columns: new[] { "OccurredAt", "Id" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_StaffPermissionAudits_StaffId",
                table: "StaffPermissionAudits",
                column: "StaffId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "StaffPermissionAudits")
                       OR EXISTS (SELECT 1 FROM "StaffAccountPermissions")
                       OR EXISTS (SELECT 1 FROM "StaffInvitations" WHERE "StaffPermissions" <> 0) THEN
                        RAISE EXCEPTION 'Staff permission history exists';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropTable(
                name: "StaffAccountPermissions");

            migrationBuilder.DropTable(
                name: "StaffPermissionAudits");

            migrationBuilder.DropColumn(
                name: "PermissionTokenHash",
                table: "StaffInvitations");

            migrationBuilder.DropColumn(
                name: "StaffPermissions",
                table: "StaffInvitations");
        }
    }
}
