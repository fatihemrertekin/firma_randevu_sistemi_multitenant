DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'control') THEN
        CREATE SCHEMA control;
    END IF;
END $EF$;
CREATE TABLE IF NOT EXISTS control."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'control') THEN
            CREATE SCHEMA control;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE TABLE control."Servers" (
        "Id" uuid NOT NULL,
        "Code" character varying(63) NOT NULL,
        "DisplayName" character varying(160) NOT NULL,
        "CoolifyServerUuid" character varying(80) NOT NULL,
        "ManagementReference" character varying(63) NOT NULL,
        "EnabledForProvisioning" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        "Version" uuid NOT NULL,
        CONSTRAINT "PK_Servers" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Servers_Code" CHECK ("Code" COLLATE "C" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'),
        CONSTRAINT "CK_Servers_CoolifyServerUuid" CHECK ( "CoolifyServerUuid" COLLATE "C" ~ '^[A-Za-z0-9][A-Za-z0-9-]{0,79}$' ),
        CONSTRAINT "CK_Servers_ManagementReference" CHECK ("ManagementReference" COLLATE "C" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'),
        CONSTRAINT "CK_Servers_Name" CHECK (btrim("DisplayName") <> '')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE TABLE control."Installations" (
        "Id" uuid NOT NULL,
        "Code" character varying(63) NOT NULL,
        "DisplayName" character varying(160) NOT NULL,
        "ServerId" uuid NOT NULL,
        "Domain" character varying(253),
        "Status" character varying(16) NOT NULL,
        "SubscriptionTargetId" character varying(80),
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        "Version" uuid NOT NULL,
        CONSTRAINT "PK_Installations" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Installations_Code" CHECK ("Code" COLLATE "C" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'),
        CONSTRAINT "CK_Installations_Domain" CHECK ("Domain" COLLATE "C" ~ '^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+([a-z]([a-z0-9-]{0,61}[a-z0-9])?)$'),
        CONSTRAINT "CK_Installations_Name" CHECK (btrim("DisplayName") <> ''),
        CONSTRAINT "CK_Installations_Status" CHECK ( "Status" = 'Draft' ),
        CONSTRAINT "CK_Installations_SubscriptionTargetId" CHECK ( "SubscriptionTargetId" COLLATE "C" ~ '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$' ),
        CONSTRAINT "FK_Installations_Servers_ServerId" FOREIGN KEY ("ServerId") REFERENCES control."Servers" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE TABLE control."OperationAuditLogs" (
        "Id" uuid NOT NULL,
        "OperatorId" uuid NOT NULL,
        "InstallationId" uuid NOT NULL,
        "Operation" character varying(48) NOT NULL,
        "Outcome" character varying(24) NOT NULL,
        "OccurredAt" timestamp with time zone NOT NULL,
        "CorrelationId" character varying(128) NOT NULL,
        CONSTRAINT "PK_OperationAuditLogs" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_OperationAuditLogs_Installations_InstallationId" FOREIGN KEY ("InstallationId") REFERENCES control."Installations" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE INDEX "IX_Installations_ServerId" ON control."Installations" ("ServerId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE UNIQUE INDEX "UX_Installations_Code" ON control."Installations" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE UNIQUE INDEX "UX_Installations_Domain" ON control."Installations" ("Domain");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE UNIQUE INDEX "UX_Installations_SubscriptionTargetId" ON control."Installations" ("SubscriptionTargetId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE INDEX "IX_OperationAuditLogs_InstallationId" ON control."OperationAuditLogs" ("InstallationId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE UNIQUE INDEX "IX_Servers_Code" ON control."Servers" ("Code");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    CREATE UNIQUE INDEX "IX_Servers_ManagementReference_CoolifyServerUuid" ON control."Servers" ("ManagementReference", "CoolifyServerUuid");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261123014844_InitialOperatorControl') THEN
    INSERT INTO control."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261123014844_InitialOperatorControl', '10.0.12');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    DROP INDEX control."IX_Installations_ServerId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" DROP CONSTRAINT "CK_Installations_Status";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Servers" ALTER COLUMN "ManagementReference" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Servers" ALTER COLUMN "CoolifyServerUuid" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Servers" ADD "PostgresEndpointReference" character varying(63);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD "DatabaseName" character varying(63);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD "DomainVerified" boolean NOT NULL DEFAULT FALSE;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD "ObservedSchemaVersion" character varying(150);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD "RoutingRevision" bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD "RuntimeSecretReference" character varying(63);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Servers" ADD CONSTRAINT "CK_Servers_CoolifyPair" CHECK ( ("CoolifyServerUuid" IS NULL) = ("ManagementReference" IS NULL) );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Servers" ADD CONSTRAINT "CK_Servers_PostgresReference" CHECK ("PostgresEndpointReference" COLLATE "C" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    CREATE UNIQUE INDEX "IX_Installations_ServerId_DatabaseName" ON control."Installations" ("ServerId", "DatabaseName");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD CONSTRAINT "CK_Installations_ActiveRoute" CHECK ("Status" <> 'Active' OR ("Domain" IS NOT NULL AND "DomainVerified" AND "DatabaseName" IS NOT NULL
        AND "RuntimeSecretReference" IS NOT NULL AND "ObservedSchemaVersion" IS NOT NULL AND "RoutingRevision" > 0));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD CONSTRAINT "CK_Installations_ReservedRoute" CHECK ("Code" NOT IN ('admin','api','localhost','operator','randevu','www') AND ("Domain" IS NULL OR
        ("Domain" NOT IN ('firmarandevu.com','firma.test') AND split_part("Domain", '.', 1) NOT IN ('admin','api','localhost','operator','randevu','www'))));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD CONSTRAINT "CK_Installations_RoutingValues" CHECK ("RoutingRevision" >= 0 AND
    ("DatabaseName" IS NULL OR ("DatabaseName" COLLATE "C" ~ '^[a-z][a-z0-9_]{0,62}$'
        AND "DatabaseName" NOT IN ('postgres','template0','template1'))) AND
    ("RuntimeSecretReference" IS NULL OR "RuntimeSecretReference" COLLATE "C" ~ '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$') AND
    ("ObservedSchemaVersion" IS NULL OR "ObservedSchemaVersion" COLLATE "C" ~ '^[0-9]{14}_[A-Za-z0-9_]+$'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    ALTER TABLE control."Installations" ADD CONSTRAINT "CK_Installations_Status" CHECK ( "Status" IN ('Draft','Provisioning','ReadyForActivation','Active','Maintenance','Suspended','Archived','Failed') );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127135741_PlatformRoutingInventory') THEN
    INSERT INTO control."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261127135741_PlatformRoutingInventory', '10.0.12');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127161141_CentralTenantRoutes') THEN
    ALTER TABLE control."Installations" DROP CONSTRAINT "CK_Installations_ActiveRoute";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127161141_CentralTenantRoutes') THEN
    ALTER TABLE control."Installations" ADD "RoutingMode" character varying(16) NOT NULL DEFAULT 'Domain';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127161141_CentralTenantRoutes') THEN
    ALTER TABLE control."Installations" ADD CONSTRAINT "CK_Installations_ActiveRoute" CHECK ("Status" <> 'Active' OR ("DatabaseName" IS NOT NULL AND "RuntimeSecretReference" IS NOT NULL
        AND "ObservedSchemaVersion" IS NOT NULL AND "RoutingRevision" > 0
        AND ("RoutingMode" = 'CentralPath' OR ("Domain" IS NOT NULL AND "DomainVerified"))));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127161141_CentralTenantRoutes') THEN
    ALTER TABLE control."Installations" ADD CONSTRAINT "CK_Installations_RoutingMode" CHECK ("RoutingMode" = 'Domain' OR ("RoutingMode" = 'CentralPath' AND "Code" NOT IN ('admin','api','assets','giris','health','isletme','localhost','operator','panel','randevu','www','favicon','robots','sitemap','hatirlatma','yonetim')));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127161141_CentralTenantRoutes') THEN
    CREATE OR REPLACE VIEW control."RoutingTargets" WITH (security_barrier = true) AS
    SELECT i."Id" AS "TenantId", i."Code" AS "Slug", i."DisplayName", i."Domain", i."ServerId",
        s."PostgresEndpointReference", i."DatabaseName", i."RuntimeSecretReference",
        i."ObservedSchemaVersion", i."RoutingRevision"
    FROM control."Installations" i
    JOIN control."Servers" s ON s."Id" = i."ServerId"
    WHERE i."Status" = 'Active' AND i."RoutingMode" = 'CentralPath'
        AND s."PostgresEndpointReference" IS NOT NULL AND i."DatabaseName" <> current_database();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261127161141_CentralTenantRoutes') THEN
    INSERT INTO control."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261127161141_CentralTenantRoutes', '10.0.12');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM control."__EFMigrationsHistory" WHERE "MigrationId" = '20261129204000_TenantProductReadiness') THEN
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
    INSERT INTO control."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261129204000_TenantProductReadiness', '10.0.12');
    END IF;
END $EF$;
