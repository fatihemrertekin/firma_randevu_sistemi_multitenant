using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Operator.Control.Migrations
{
    /// <inheritdoc />
    public partial class PlatformRoutingInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Installations_ServerId",
                schema: "control",
                table: "Installations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Installations_Status",
                schema: "control",
                table: "Installations");

            migrationBuilder.AlterColumn<string>(
                name: "ManagementReference",
                schema: "control",
                table: "Servers",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(63)",
                oldMaxLength: 63);

            migrationBuilder.AlterColumn<string>(
                name: "CoolifyServerUuid",
                schema: "control",
                table: "Servers",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.AddColumn<string>(
                name: "PostgresEndpointReference",
                schema: "control",
                table: "Servers",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DatabaseName",
                schema: "control",
                table: "Installations",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DomainVerified",
                schema: "control",
                table: "Installations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ObservedSchemaVersion",
                schema: "control",
                table: "Installations",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RoutingRevision",
                schema: "control",
                table: "Installations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "RuntimeSecretReference",
                schema: "control",
                table: "Installations",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Servers_CoolifyPair",
                schema: "control",
                table: "Servers",
                sql: " (\"CoolifyServerUuid\" IS NULL) = (\"ManagementReference\" IS NULL) ");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Servers_PostgresReference",
                schema: "control",
                table: "Servers",
                sql: "\"PostgresEndpointReference\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'");

            migrationBuilder.CreateIndex(
                name: "IX_Installations_ServerId_DatabaseName",
                schema: "control",
                table: "Installations",
                columns: new[] { "ServerId", "DatabaseName" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Installations_ActiveRoute",
                schema: "control",
                table: "Installations",
                sql: "\"Status\" <> 'Active' OR (\"Domain\" IS NOT NULL AND \"DomainVerified\" AND \"DatabaseName\" IS NOT NULL\n    AND \"RuntimeSecretReference\" IS NOT NULL AND \"ObservedSchemaVersion\" IS NOT NULL AND \"RoutingRevision\" > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Installations_ReservedRoute",
                schema: "control",
                table: "Installations",
                sql: "\"Code\" NOT IN ('admin','api','localhost','operator','randevu','www') AND (\"Domain\" IS NULL OR\n    (\"Domain\" NOT IN ('firmarandevu.com','firma.test') AND split_part(\"Domain\", '.', 1) NOT IN ('admin','api','localhost','operator','randevu','www')))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Installations_RoutingValues",
                schema: "control",
                table: "Installations",
                sql: "\"RoutingRevision\" >= 0 AND\n(\"DatabaseName\" IS NULL OR (\"DatabaseName\" COLLATE \"C\" ~ '^[a-z][a-z0-9_]{0,62}$'\n    AND \"DatabaseName\" NOT IN ('postgres','template0','template1'))) AND\n(\"RuntimeSecretReference\" IS NULL OR \"RuntimeSecretReference\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$') AND\n(\"ObservedSchemaVersion\" IS NULL OR \"ObservedSchemaVersion\" COLLATE \"C\" ~ '^[0-9]{14}_[A-Za-z0-9_]+$')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Installations_Status",
                schema: "control",
                table: "Installations",
                sql: " \"Status\" IN ('Draft','Provisioning','ReadyForActivation','Active','Maintenance','Suspended','Archived','Failed') ");

            migrationBuilder.Sql("""
                CREATE VIEW control."RoutingTargets" WITH (security_barrier = true) AS
                SELECT i."Id" AS "TenantId", i."Code" AS "Slug", i."DisplayName", i."Domain", i."ServerId",
                    s."PostgresEndpointReference", i."DatabaseName", i."RuntimeSecretReference",
                    i."ObservedSchemaVersion", i."RoutingRevision"
                FROM control."Installations" i
                JOIN control."Servers" s ON s."Id" = i."ServerId"
                WHERE i."Status" = 'Active' AND i."DomainVerified"
                    AND s."PostgresEndpointReference" IS NOT NULL AND i."DatabaseName" <> current_database();

                CREATE FUNCTION control.advance_installation_version() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog AS $body$
                BEGIN
                    IF NEW."Id" <> OLD."Id" THEN
                        RAISE EXCEPTION 'TenantId is immutable' USING ERRCODE = '23514';
                    END IF;
                    IF NEW."Version" = OLD."Version" THEN
                        RAISE EXCEPTION 'Installation updates require a new version' USING ERRCODE = '23514';
                    END IF;
                    NEW."RoutingRevision" := OLD."RoutingRevision" + 1;
                    RETURN NEW;
                END;
                $body$;

                CREATE TRIGGER "TR_Installations_Version" BEFORE UPDATE ON control."Installations"
                    FOR EACH ROW EXECUTE FUNCTION control.advance_installation_version();

                CREATE FUNCTION control.keep_postgres_endpoint_reference() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog AS $body$
                BEGIN
                    IF OLD."PostgresEndpointReference" IS NOT NULL AND
                        NEW."PostgresEndpointReference" IS DISTINCT FROM OLD."PostgresEndpointReference" THEN
                        RAISE EXCEPTION 'Register a new server before changing the routing endpoint' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $body$;

                CREATE TRIGGER "TR_Servers_PostgresEndpointReference" BEFORE UPDATE ON control."Servers"
                    FOR EACH ROW EXECUTE FUNCTION control.keep_postgres_endpoint_reference();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("Use a verified platform backup to reverse this migration.");
    }
}
