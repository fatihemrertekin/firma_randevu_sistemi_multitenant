using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SmsFreeBookingAndWhatsAppConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents");

            migrationBuilder.AddColumn<string>(
                name: "BusinessPhone",
                table: "WhatsAppSettings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "Generation",
                table: "WhatsAppConsents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderMessageHash",
                table: "WhatsAppConsents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "VerifiedAt",
                table: "WhatsAppConsents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PublicBookingQuotaEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IpHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicBookingQuotaEvents", x => x.Id);
                    table.CheckConstraint("CK_PublicBookingQuota_Proof", "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND \"IpHash\" ~ '^[0-9A-F]{64}$' AND isfinite(\"OccurredAt\")");
                });

            migrationBuilder.CreateTable(
                name: "WhatsAppConsentChallenges",
                columns: table => new
                {
                    AppointmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProtectedToken = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    PhoneHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Generation = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WhatsAppConsentChallenges", x => x.AppointmentId);
                    table.ForeignKey(
                        name: "FK_WhatsAppConsentChallenges_Appointments_AppointmentId",
                        column: x => x.AppointmentId,
                        principalTable: "Appointments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppConsents_ProviderMessageHash",
                table: "WhatsAppConsents",
                column: "ProviderMessageHash",
                unique: true);

            migrationBuilder.Sql("""
                UPDATE "WhatsAppConsents" SET "RevokedAt"=COALESCE("RevokedAt",GREATEST("AcceptedAt",clock_timestamp())) WHERE "Source"='PublicAccess';
                UPDATE "WhatsAppJobs" SET "Status"=CASE WHEN "Status"='Processing' THEN 'Unknown' ELSE 'Cancelled' END,"LeaseId"=NULL,"LeaseUntil"=NULL WHERE "Status" IN ('Pending','Processing');
                UPDATE "BookingSmsBudgetPolicies" SET "RevokedAt"=COALESCE("RevokedAt",clock_timestamp());
                UPDATE "BookingSmsJobs" SET "Status"=CASE WHEN "Status"='Processing' THEN 'Unknown' ELSE 'Cancelled' END,"LeaseId"=NULL,"LeaseUntil"=NULL,"ProtectedPayload"=NULL WHERE "Status" IN ('Pending','Processing');
                UPDATE "AppointmentReminderJobs" SET "Status"=CASE WHEN "Status"='Processing' THEN 'Unknown' ELSE 'Suppressed' END,"LeaseId"=NULL,"LeaseUntil"=NULL,"ProtectedPhone"=NULL,"SuppressedAt"=COALESCE("SuppressedAt",clock_timestamp());
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents",
                sql: "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND ((\"Source\" = 'PublicAccess' AND \"TextVersion\" = 'whatsapp-appointment-v1' AND \"RevokedAt\" IS NOT NULL) OR (\"Source\" = 'OptOut' AND \"TextVersion\" = 'whatsapp-appointment-v2' AND \"RevokedAt\" IS NOT NULL AND \"VerifiedAt\" IS NULL AND \"ProviderMessageHash\" IS NULL AND \"Generation\" IS NULL) OR (\"Source\" = 'WhatsAppWebhook' AND \"TextVersion\" = 'whatsapp-appointment-v2' AND \"VerifiedAt\" IS NOT NULL AND \"ProviderMessageHash\" IS NOT NULL AND \"Generation\" IS NOT NULL)) AND isfinite(\"AcceptedAt\") AND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"AcceptedAt\")");

            migrationBuilder.CreateIndex(
                name: "IX_PublicBookingQuotaEvents_OccurredAt",
                table: "PublicBookingQuotaEvents",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_WhatsAppConsentChallenges_TokenHash",
                table: "WhatsAppConsentChallenges",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS(SELECT 1 FROM "PublicBookingQuotaEvents") OR EXISTS(SELECT 1 FROM "WhatsAppConsentChallenges") OR
                     EXISTS(SELECT 1 FROM "WhatsAppConsents" WHERE "VerifiedAt" IS NOT NULL OR "Source"='OptOut') THEN
                    RAISE EXCEPTION 'P13 proof/quota data exists; preserve schema and use a sending-disabled compatible application rollback';
                  END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "PublicBookingQuotaEvents");

            migrationBuilder.DropTable(
                name: "WhatsAppConsentChallenges");

            migrationBuilder.DropIndex(
                name: "IX_WhatsAppConsents_ProviderMessageHash",
                table: "WhatsAppConsents");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents");

            migrationBuilder.DropColumn(
                name: "BusinessPhone",
                table: "WhatsAppSettings");

            migrationBuilder.DropColumn(
                name: "Generation",
                table: "WhatsAppConsents");

            migrationBuilder.DropColumn(
                name: "ProviderMessageHash",
                table: "WhatsAppConsents");

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "WhatsAppConsents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents",
                sql: "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND \"TextVersion\" = 'whatsapp-appointment-v1' AND \"Source\" = 'PublicAccess' AND isfinite(\"AcceptedAt\") AND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"AcceptedAt\")");
        }
    }
}
