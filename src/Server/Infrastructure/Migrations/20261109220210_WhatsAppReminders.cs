using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WhatsAppReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WhatsAppConsents",
                columns: table => new
                {
                    AppointmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TextVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppConsents", x => x.AppointmentId);
                    table.CheckConstraint("CK_WhatsAppConsents_Proof", "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND \"TextVersion\" = 'whatsapp-appointment-v1' AND \"Source\" = 'PublicAccess' AND isfinite(\"AcceptedAt\") AND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"AcceptedAt\")");
                    table.ForeignKey(
                        name: "FK_WhatsAppConsents_Appointments_AppointmentId",
                        column: x => x.AppointmentId,
                        principalTable: "Appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WhatsAppJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    AppointmentVersion = table.Column<Guid>(type: "uuid", nullable: false),
                    Generation = table.Column<Guid>(type: "uuid", nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LeadMinutes = table.Column<int>(type: "integer", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProviderId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ReservedCost = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    RateReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AccessHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProtectedAccess = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppJobs", x => x.Id);
                    table.CheckConstraint("CK_WhatsAppJobs_Lease", "(\"Status\" = 'Processing') = (\"LeaseId\" IS NOT NULL AND \"LeaseUntil\" IS NOT NULL)");
                    table.CheckConstraint("CK_WhatsAppJobs_Status", "\"Status\" IN ('Pending','Processing','Accepted','Delivered','Read','Unknown','Failed','Cancelled','Expired','Budget') AND \"Attempts\" BETWEEN 0 AND 3 AND \"ReservedCost\" >= 0");
                    table.CheckConstraint("CK_WhatsAppJobs_Time", "\"LeadMinutes\" IN (120,1440) AND isfinite(\"StartsAt\") AND \"DueAt\" = \"StartsAt\" - \"LeadMinutes\" * INTERVAL '1 minute' AND isfinite(\"NextAttemptAt\")");
                    table.ForeignKey(
                        name: "FK_WhatsAppJobs_Appointments_AppointmentId",
                        column: x => x.AppointmentId,
                        principalTable: "Appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WhatsAppSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    Generation = table.Column<Guid>(type: "uuid", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Schedule = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    WabaId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    PhoneId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    MaskedPhone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ProtectedToken = table.Column<string>(type: "character varying(8192)", maxLength: 8192, nullable: true),
                    Coexistence = table.Column<bool>(type: "boolean", nullable: false),
                    TemplateApproved = table.Column<bool>(type: "boolean", nullable: false),
                    StateHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StateOwnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    StateExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CostAcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcceptedRateVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    DailyLimit = table.Column<int>(type: "integer", nullable: false),
                    MonthlyLimit = table.Column<int>(type: "integer", nullable: false),
                    MonthlyCostLimit = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppSettings", x => x.Id);
                    table.CheckConstraint("CK_WhatsAppSettings_Enabled", "NOT \"Enabled\" OR (\"ProtectedToken\" IS NOT NULL AND \"CostAcceptedAt\" IS NOT NULL AND \"TemplateApproved\" AND \"Status\" = 'Connected')");
                    table.CheckConstraint("CK_WhatsAppSettings_Singleton", "\"Id\" = 1");
                    table.CheckConstraint("CK_WhatsAppSettings_Values", "\"Schedule\" IN ('Day','TwoHours','Both') AND \"DailyLimit\" BETWEEN 1 AND 10000 AND \"MonthlyLimit\" BETWEEN 1 AND 100000 AND \"MonthlyCostLimit\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "WhatsAppAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReservedCost = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ProviderId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WhatsAppAttempts_WhatsAppJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "WhatsAppJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WhatsAppDeliveryEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppDeliveryEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WhatsAppDeliveryEvents_WhatsAppJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "WhatsAppJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppAttempts_JobId_Number",
                table: "WhatsAppAttempts",
                columns: new[] { "JobId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppAttempts_StartedAt",
                table: "WhatsAppAttempts",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppDeliveryEvents_JobId",
                table: "WhatsAppDeliveryEvents",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppJobs_AppointmentId_StartsAt_LeadMinutes",
                table: "WhatsAppJobs",
                columns: new[] { "AppointmentId", "StartsAt", "LeadMinutes" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppJobs_ProviderId",
                table: "WhatsAppJobs",
                column: "ProviderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppJobs_Status_NextAttemptAt",
                table: "WhatsAppJobs",
                columns: new[] { "Status", "NextAttemptAt" });
            migrationBuilder.Sql("""
                INSERT INTO "WhatsAppSettings" ("Id","Version","Generation","Enabled","Schedule","Status","Coexistence","TemplateApproved","DailyLimit","MonthlyLimit","MonthlyCostLimit")
                VALUES (1,gen_random_uuid(),gen_random_uuid(),false,'Both','Disconnected',false,false,100,2000,0);
                CREATE FUNCTION whatsapp_history_guard() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'WhatsApp delivery history cannot be deleted'; END $$;
                CREATE TRIGGER "TR_WhatsAppJobs_History" BEFORE DELETE ON "WhatsAppJobs" FOR EACH ROW EXECUTE FUNCTION whatsapp_history_guard();
                CREATE TRIGGER "TR_WhatsAppAttempts_History" BEFORE DELETE ON "WhatsAppAttempts" FOR EACH ROW EXECUTE FUNCTION whatsapp_history_guard();
                CREATE TRIGGER "TR_WhatsAppDeliveryEvents_History" BEFORE UPDATE OR DELETE ON "WhatsAppDeliveryEvents" FOR EACH ROW EXECUTE FUNCTION whatsapp_history_guard();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM "WhatsAppJobs") OR EXISTS (SELECT 1 FROM "WhatsAppConsents") OR
                     EXISTS (SELECT 1 FROM "WhatsAppSettings" WHERE "ProtectedToken" IS NOT NULL OR "CostAcceptedAt" IS NOT NULL)
                  THEN RAISE EXCEPTION 'WhatsApp data exists; preserve additive schema and roll back the application only'; END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "WhatsAppAttempts");

            migrationBuilder.DropTable(
                name: "WhatsAppConsents");

            migrationBuilder.DropTable(
                name: "WhatsAppDeliveryEvents");

            migrationBuilder.DropTable(
                name: "WhatsAppSettings");

            migrationBuilder.DropTable(
                name: "WhatsAppJobs");
            migrationBuilder.Sql("DROP FUNCTION whatsapp_history_guard();");
        }
    }
}
