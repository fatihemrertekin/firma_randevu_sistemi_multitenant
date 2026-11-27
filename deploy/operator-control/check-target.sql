-- Called inside the install and bootstrap transactions, before assuming ownership.
SELECT set_config('control.expected_database', :'database_name', true) AS database_guard,
       set_config('control.expected_instance', :'instance_id', true) AS instance_guard
\gset
DO $guard$
BEGIN
    IF current_user <> 'operator_control_migrator'
        OR session_user <> current_user
        OR current_database() <> current_setting('control.expected_database')
        OR current_setting('control.expected_instance') = ''
        OR NOT EXISTS (
            SELECT 1 FROM pg_database d
            JOIN pg_roles r ON r.oid = d.datdba
            JOIN pg_db_role_setting s ON s.setdatabase = d.oid AND s.setrole = 0
            WHERE d.datname = current_database() AND r.rolname = 'operator_control_owner' AND NOT r.rolcanlogin
              AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls)
              AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid)
              AND NOT EXISTS (SELECT 1 FROM aclexplode(COALESCE(d.datacl, acldefault('d', d.datdba))) a
                  WHERE a.grantee = 0 AND a.privilege_type IN ('CONNECT', 'TEMPORARY', 'CREATE'))
              AND ('app.platform_instance=' || current_setting('control.expected_instance')) = ANY(s.setconfig)
              AND NOT EXISTS (SELECT 1 FROM unnest(s.setconfig) v WHERE v LIKE 'app.operator_identity=%'
                  OR v LIKE 'app.subscription_instance=%' OR v LIKE 'app.mt_local=%')
        )
        OR EXISTS (SELECT 1 FROM pg_tables WHERE schemaname = 'public')
        OR NOT EXISTS (
            SELECT 1 FROM pg_roles
            WHERE rolname = current_user AND rolcanlogin AND NOT
                (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
        )
        OR EXISTS (
            SELECT 1 FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.roleid
            WHERE m.member = (SELECT oid FROM pg_roles WHERE rolname = current_user)
                AND (r.rolname <> 'operator_control_owner' OR m.admin_option)
        )
    THEN
        RAISE EXCEPTION 'Platform DB marker, owner, migration role or database identity does not match.';
    END IF;
END
$guard$;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70111, 1);
