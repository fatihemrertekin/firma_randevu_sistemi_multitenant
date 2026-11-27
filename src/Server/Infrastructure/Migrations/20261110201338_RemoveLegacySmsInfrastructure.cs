using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveLegacySmsInfrastructure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("SET LOCAL lock_timeout = '5s'; SET LOCAL statement_timeout = '30s';");
            migrationBuilder.DropTable(
                name: "AppointmentReminderJobs");

            migrationBuilder.DropTable(
                name: "BookingSmsAttempts");

            migrationBuilder.DropTable(
                name: "BookingSmsJobs");

            migrationBuilder.DropTable(
                name: "BookingSmsPeriods");

            migrationBuilder.DropTable(
                name: "BookingVerificationQuotaEvents");

            migrationBuilder.DropTable(
                name: "BookingSmsBudgetPolicies");

            migrationBuilder.DropTable(
                name: "BookingVerifications");

            migrationBuilder.Sql("DROP FUNCTION guard_appointment_reminder_history() RESTRICT;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("Silinen SMS tarihçesi Down ile geri getirilemez. Doğrulanmış yedek ve uyumlu imajla kontrollü geri yükleme kullanın.");
    }
}
