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
