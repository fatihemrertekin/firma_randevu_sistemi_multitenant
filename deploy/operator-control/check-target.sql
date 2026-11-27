-- Yalnız install.sql ve bootstrap-server.sql transaction'ı içinden çağrılır.
SELECT set_config('control.expected_database', :'database_name', true) AS database_guard,
       set_config('control.expected_instance', :'instance_id', true) AS instance_guard
\gset
DO $guard$
BEGIN
    IF current_user <> 'operator_control_migrator'
        OR session_user <> current_user
        OR EXISTS (
            SELECT 1 FROM pg_roles WHERE rolname = current_user
                AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
        )
        OR current_database() <> current_setting('control.expected_database')
        OR current_setting('control.expected_instance') = ''
        OR NOT EXISTS (
            SELECT 1 FROM pg_db_role_setting s
            CROSS JOIN LATERAL unnest(s.setconfig) setting
            WHERE s.setdatabase = (SELECT oid FROM pg_database WHERE datname = current_database())
                AND s.setrole = 0
                AND setting = 'app.operator_identity=' || current_setting('control.expected_instance')
        )
        OR (
            SELECT array_agg(tablename::text ORDER BY tablename COLLATE "C")
            FROM pg_tables WHERE schemaname = 'public'
        ) IS DISTINCT FROM ARRAY[
            'AspNetRoleClaims', 'AspNetRoles', 'AspNetUserClaims', 'AspNetUserLogins',
            'AspNetUserRoles', 'AspNetUserTokens', 'AspNetUsers'
        ]
    THEN
        RAISE EXCEPTION 'Operatör DB hedefi, migration rolü veya Identity bootstrap sırası doğrulanamadı.';
    END IF;
END
$guard$;
SELECT pg_advisory_xact_lock(70111, 1);
