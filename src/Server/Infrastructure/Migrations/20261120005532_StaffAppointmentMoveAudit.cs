using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StaffAppointmentMoveAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AppointmentMoveCommands_AuditId",
                table: "AppointmentMoveCommands");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits");

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousStaffMemberId",
                table: "AppointmentMoveCommands",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PreviousStartsAt",
                table: "AppointmentMoveCommands",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppointmentMoveCommands_AuditSnapshot",
                table: "AppointmentMoveCommands",
                column: "AuditId",
                unique: true,
                filter: "\"PreviousStaffMemberId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AppointmentMoveCommands_Previous",
                table: "AppointmentMoveCommands",
                sql: "(\"PreviousStaffMemberId\" IS NULL AND \"PreviousStartsAt\" IS NULL) OR (\"PreviousStaffMemberId\" IS NOT NULL AND \"PreviousStartsAt\" IS NOT NULL AND isfinite(\"PreviousStartsAt\") AND (\"PreviousStaffMemberId\" <> \"StaffMemberId\" OR \"PreviousStartsAt\" <> \"StartsAt\"))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits",
                sql: "\"Kind\" IN ('Created','StaffCreated','PublicCreated','PublicCancelled','Cancelled','Completed','NoShow','Moved','Confirmed','Expired','StaffConfirmed','StaffCancelled','StaffCompleted','StaffNoShow','StaffMoved')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "AppointmentMoveCommands" WHERE "PreviousStaffMemberId" IS NOT NULL)
                        OR EXISTS (SELECT 1 FROM "AppointmentAudits" WHERE "Kind" = 'StaffMoved') THEN
                        RAISE EXCEPTION 'Appointment move history exists';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropIndex(
                name: "IX_AppointmentMoveCommands_AuditSnapshot",
                table: "AppointmentMoveCommands");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AppointmentMoveCommands_Previous",
                table: "AppointmentMoveCommands");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits");

            migrationBuilder.DropColumn(
                name: "PreviousStaffMemberId",
                table: "AppointmentMoveCommands");

            migrationBuilder.DropColumn(
                name: "PreviousStartsAt",
                table: "AppointmentMoveCommands");

            migrationBuilder.CreateIndex(
                name: "IX_AppointmentMoveCommands_AuditId",
                table: "AppointmentMoveCommands",
                column: "AuditId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits",
                sql: "\"Kind\" IN ('Created','StaffCreated','PublicCreated','PublicCancelled','Cancelled','Completed','NoShow','Moved','Confirmed','Expired','StaffConfirmed','StaffCancelled','StaffCompleted','StaffNoShow')");
        }
    }
}
