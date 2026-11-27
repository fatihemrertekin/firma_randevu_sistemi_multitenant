using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Operator.Control.Migrations
{
    /// <inheritdoc />
    public partial class CentralTenantRoutes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Installations_ActiveRoute",
                schema: "control",
                table: "Installations");

            migrationBuilder.AddColumn<string>(
                name: "RoutingMode",
                schema: "control",
                table: "Installations",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Domain");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Installations_ActiveRoute",
                schema: "control",
                table: "Installations",
                sql: "\"Status\" <> 'Active' OR (\"DatabaseName\" IS NOT NULL AND \"RuntimeSecretReference\" IS NOT NULL\n    AND \"ObservedSchemaVersion\" IS NOT NULL AND \"RoutingRevision\" > 0\n    AND (\"RoutingMode\" = 'CentralPath' OR (\"Domain\" IS NOT NULL AND \"DomainVerified\")))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Installations_RoutingMode",
                schema: "control",
                table: "Installations",
                sql: "\"RoutingMode\" = 'Domain' OR (\"RoutingMode\" = 'CentralPath' AND \"Code\" NOT IN ('admin','api','assets','giris','health','isletme','localhost','operator','panel','randevu','www','favicon','robots','sitemap','hatirlatma','yonetim'))");

            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW control."RoutingTargets" WITH (security_barrier = true) AS
                SELECT i."Id" AS "TenantId", i."Code" AS "Slug", i."DisplayName", i."Domain", i."ServerId",
                    s."PostgresEndpointReference", i."DatabaseName", i."RuntimeSecretReference",
                    i."ObservedSchemaVersion", i."RoutingRevision"
                FROM control."Installations" i
                JOIN control."Servers" s ON s."Id" = i."ServerId"
                WHERE i."Status" = 'Active' AND i."RoutingMode" = 'CentralPath'
                    AND s."PostgresEndpointReference" IS NOT NULL AND i."DatabaseName" <> current_database();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("Use a verified platform backup to reverse this migration.");
    }
}
