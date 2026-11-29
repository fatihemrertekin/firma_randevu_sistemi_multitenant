using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SubscriptionOperator.Control;

namespace Operator.Control.Migrations;

[DbContext(typeof(OperatorControlDb))]
[Migration(TenantProductReadiness.Id)]
public sealed class TenantProductReadiness : Migration
{
    internal const string Id = "20261129204000_TenantProductReadiness";

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE control."OperationAuditLogs" ADD COLUMN "ProofRevision" bigint
            CHECK ("ProofRevision" IS NULL OR ("ProofRevision" > 0 AND
                "CorrelationId" COLLATE "C" ~ '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'));

        CREATE FUNCTION control.require_trusted_product_proof() RETURNS trigger
        LANGUAGE plpgsql SET search_path = pg_catalog AS $proof$
        BEGIN
            IF (NEW."Operation" IN ('MT07Provision', 'MT08BMigration') AND current_user <> 'operator_control_owner')
                OR (NEW."ProofRevision" IS NOT NULL AND NOT (
                    NEW."Operation" = 'MT07Provision' AND NEW."Outcome" = 'Verified' OR
                    NEW."Operation" = 'MT08BMigration' AND NEW."Outcome" IN ('Maintenance', 'SchemaVerified', 'Activated', 'Finalized')
                )) THEN
                RAISE EXCEPTION 'Product proof requires the trusted provisioning or migration role.' USING ERRCODE = '42501';
            END IF;
            RETURN NEW;
        END;
        $proof$;
        CREATE TRIGGER "TR_OperationAuditLogs_TrustedProductProof"
            BEFORE INSERT OR UPDATE ON control."OperationAuditLogs"
            FOR EACH ROW EXECUTE FUNCTION control.require_trusted_product_proof();
        REVOKE ALL ON FUNCTION control.require_trusted_product_proof() FROM PUBLIC;

        CREATE VIEW control."ProductRoutingTargets" WITH (security_barrier = true) AS
        SELECT r."TenantId", p."CorrelationId"::uuid AS "ProvisioningOperation"
        FROM control."RoutingTargets" r
        JOIN control."OperationAuditLogs" p ON p."InstallationId" = r."TenantId"
            AND p."Operation" = 'MT07Provision' AND p."Outcome" = 'Verified'
            AND p."ProofRevision" IS NOT NULL
        WHERE r."RuntimeSecretReference" = 'mt07-' || replace(r."TenantId"::text, '-', '')
        AND (p."ProofRevision" = r."RoutingRevision" OR EXISTS (
            SELECT 1 FROM control."OperationAuditLogs" f
            WHERE f."InstallationId" = r."TenantId" AND f."Operation" = 'MT08BMigration'
                AND f."Outcome" = 'Finalized' AND f."ProofRevision" = r."RoutingRevision"
                AND EXISTS (
                    SELECT 1 FROM control."OperationAuditLogs" m
                    JOIN control."OperationAuditLogs" s ON s."InstallationId" = m."InstallationId"
                        AND s."Operation" = m."Operation" AND s."CorrelationId" = m."CorrelationId"
                        AND s."Outcome" = 'SchemaVerified' AND s."ProofRevision" = m."ProofRevision" + 1
                    JOIN control."OperationAuditLogs" a ON a."InstallationId" = m."InstallationId"
                        AND a."Operation" = m."Operation" AND a."CorrelationId" = m."CorrelationId"
                        AND a."Outcome" = 'Activated' AND a."ProofRevision" = f."ProofRevision" - 1
                    WHERE m."InstallationId" = f."InstallationId" AND m."Operation" = f."Operation"
                        AND m."CorrelationId" = f."CorrelationId" AND m."Outcome" = 'Maintenance'
                        AND m."ProofRevision" > p."ProofRevision" AND s."ProofRevision" < a."ProofRevision"
                )
        ));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Use a verified platform backup to reverse this migration.");
}
