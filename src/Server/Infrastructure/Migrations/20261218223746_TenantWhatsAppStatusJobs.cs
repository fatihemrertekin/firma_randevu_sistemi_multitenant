using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantWhatsAppStatusJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WhatsAppJobs_AppointmentId_StartsAt_LeadMinutes",
                table: "WhatsAppJobs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "WhatsAppJobs",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Reminder");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppJobs_AppointmentId_AppointmentVersion_Kind",
                table: "WhatsAppJobs",
                columns: new[] { "AppointmentId", "AppointmentVersion", "Kind" },
                unique: true,
                filter: "\"Kind\" <> 'Reminder'");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppJobs_AppointmentId_StartsAt_LeadMinutes",
                table: "WhatsAppJobs",
                columns: new[] { "AppointmentId", "StartsAt", "LeadMinutes" },
                unique: true,
                filter: "\"Kind\" = 'Reminder'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs",
                sql: "isfinite(\"StartsAt\") AND isfinite(\"DueAt\") AND isfinite(\"NextAttemptAt\") AND ((\"Kind\" = 'Reminder' AND \"LeadMinutes\" IN (120,1440) AND \"DueAt\" = \"StartsAt\" - \"LeadMinutes\" * INTERVAL '1 minute') OR (\"Kind\" IN ('Confirmation','Cancellation') AND \"LeadMinutes\" = 0 AND \"DueAt\" < \"StartsAt\" AND \"AccessHash\" IS NULL AND \"ProtectedAccess\" IS NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Durum işi ve bağlı teslimat/bütçe geçmişi eski şemaya kayıpsız çevrilemez.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "WhatsAppJobs" WHERE "Kind" <> 'Reminder') THEN
                        RAISE EXCEPTION 'Status delivery history requires the current WhatsApp schema' USING ERRCODE = '23514';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(
                name: "IX_WhatsAppJobs_AppointmentId_AppointmentVersion_Kind",
                table: "WhatsAppJobs");

            migrationBuilder.DropIndex(
                name: "IX_WhatsAppJobs_AppointmentId_StartsAt_LeadMinutes",
                table: "WhatsAppJobs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "WhatsAppJobs");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppJobs_AppointmentId_StartsAt_LeadMinutes",
                table: "WhatsAppJobs",
                columns: new[] { "AppointmentId", "StartsAt", "LeadMinutes" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs",
                sql: "\"LeadMinutes\" IN (120,1440) AND isfinite(\"StartsAt\") AND \"DueAt\" = \"StartsAt\" - \"LeadMinutes\" * INTERVAL '1 minute' AND isfinite(\"NextAttemptAt\")");
        }
    }
}
