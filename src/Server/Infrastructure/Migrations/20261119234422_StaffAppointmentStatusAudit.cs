using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StaffAppointmentStatusAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits",
                sql: "\"Kind\" IN ('Created','StaffCreated','PublicCreated','PublicCancelled','Cancelled','Completed','NoShow','Moved','Confirmed','Expired','StaffConfirmed','StaffCancelled','StaffCompleted','StaffNoShow')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "AppointmentAudits" WHERE "Kind" IN
                        ('StaffConfirmed','StaffCancelled','StaffCompleted','StaffNoShow')) THEN
                        RAISE EXCEPTION 'Staff appointment status history exists';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AppointmentAudits_Kind",
                table: "AppointmentAudits",
                sql: "\"Kind\" IN ('Created','StaffCreated','PublicCreated','PublicCancelled','Cancelled','Completed','NoShow','Moved','Confirmed','Expired')");
        }
    }
}
