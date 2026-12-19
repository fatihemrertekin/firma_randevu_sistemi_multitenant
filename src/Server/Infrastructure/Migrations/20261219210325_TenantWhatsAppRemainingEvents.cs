using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantWhatsAppRemainingEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs",
                sql: "isfinite(\"StartsAt\") AND isfinite(\"DueAt\") AND isfinite(\"NextAttemptAt\") AND ((\"Kind\" = 'Reminder' AND \"LeadMinutes\" IN (120,1440) AND \"DueAt\" = \"StartsAt\" - \"LeadMinutes\" * INTERVAL '1 minute') OR (\"Kind\" IN ('Confirmation','Cancellation','Pending','Rescheduled') AND \"LeadMinutes\" = 0 AND (\"DueAt\" < \"StartsAt\" OR (\"Kind\" = 'Cancellation' AND \"DueAt\" = \"StartsAt\")) AND \"AccessHash\" IS NULL AND \"ProtectedAccess\" IS NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "WhatsAppJobs" WHERE "Kind" IN ('Pending','Rescheduled') OR
                        ("Kind" = 'Cancellation' AND "DueAt" >= "StartsAt")) THEN
                        RAISE EXCEPTION 'Utility event history requires the current WhatsApp schema' USING ERRCODE = '23514';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppJobs_Time",
                table: "WhatsAppJobs",
                sql: "isfinite(\"StartsAt\") AND isfinite(\"DueAt\") AND isfinite(\"NextAttemptAt\") AND ((\"Kind\" = 'Reminder' AND \"LeadMinutes\" IN (120,1440) AND \"DueAt\" = \"StartsAt\" - \"LeadMinutes\" * INTERVAL '1 minute') OR (\"Kind\" IN ('Confirmation','Cancellation') AND \"LeadMinutes\" = 0 AND \"DueAt\" < \"StartsAt\" AND \"AccessHash\" IS NULL AND \"ProtectedAccess\" IS NULL))");
        }
    }
}
