using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TenantWhatsAppUtilityConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents",
                sql: "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND ((\"Source\" = 'PublicAccess' AND \"TextVersion\" = 'whatsapp-appointment-v1' AND \"RevokedAt\" IS NOT NULL) OR (\"Source\" = 'OptOut' AND \"TextVersion\" = 'whatsapp-appointment-v2' AND \"RevokedAt\" IS NOT NULL AND \"VerifiedAt\" IS NULL AND \"ProviderMessageHash\" IS NULL AND \"Generation\" IS NULL) OR (\"Source\" = 'WhatsAppWebhook' AND \"TextVersion\" IN ('whatsapp-appointment-v2','whatsapp-appointment-v3') AND \"VerifiedAt\" IS NOT NULL AND \"ProviderMessageHash\" IS NOT NULL AND \"Generation\" IS NOT NULL)) AND isfinite(\"AcceptedAt\") AND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"AcceptedAt\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WhatsAppConsents_Proof",
                table: "WhatsAppConsents",
                sql: "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND ((\"Source\" = 'PublicAccess' AND \"TextVersion\" = 'whatsapp-appointment-v1' AND \"RevokedAt\" IS NOT NULL) OR (\"Source\" = 'OptOut' AND \"TextVersion\" = 'whatsapp-appointment-v2' AND \"RevokedAt\" IS NOT NULL AND \"VerifiedAt\" IS NULL AND \"ProviderMessageHash\" IS NULL AND \"Generation\" IS NULL) OR (\"Source\" = 'WhatsAppWebhook' AND \"TextVersion\" = 'whatsapp-appointment-v2' AND \"VerifiedAt\" IS NOT NULL AND \"ProviderMessageHash\" IS NOT NULL AND \"Generation\" IS NOT NULL)) AND isfinite(\"AcceptedAt\") AND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"AcceptedAt\")");
        }
    }
}
