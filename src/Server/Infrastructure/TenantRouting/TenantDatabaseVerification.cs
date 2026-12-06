using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Server.Infrastructure;

internal static class TenantDatabaseVerification
{
    internal const string PlatformMigration = "20261127161141_CentralTenantRoutes";
    internal const string ProductPlatformMigration = "20261129204000_TenantProductReadiness";
    internal static readonly string[] PlatformMigrations =
        ["20261123014844_InitialOperatorControl", "20261127135741_PlatformRoutingInventory", PlatformMigration];
    internal static readonly string[] TenantMigrations = typeof(AppDbContext).Assembly.GetTypes()
        .Where(type => type.GetCustomAttribute<DbContextAttribute>()?.ContextType == typeof(AppDbContext))
        .Select(type => type.GetCustomAttribute<MigrationAttribute>()?.Id).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    internal static async Task VerifyAsync(NpgsqlConnection connection, TenantEndpoint endpoint, string database,
        string role, Guid? tenant, CancellationToken token, Guid? provisioning = null, bool productPlatform = false,
        TenantPerformance? performance = null, NpgsqlTransaction? batchTransaction = null)
    {
        const string sql = """
            SELECT current_database(), current_user::text, session_user::text, host(inet_server_addr()), inet_server_port(),
                r.rolcanlogin AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls OR r.rolinherit)
                AND r.oid <> d.datdba AND NOT owner.rolcanlogin
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid)
                AND NOT has_database_privilege(r.oid, d.oid, 'CREATE,TEMP')
                AND NOT EXISTS (SELECT 1 FROM pg_namespace s WHERE has_schema_privilege(r.oid, s.oid, 'CREATE'))
                AND NOT EXISTS (SELECT 1 FROM pg_namespace s WHERE s.nspowner = r.oid)
                AND NOT EXISTS (SELECT 1 FROM pg_class c WHERE c.relowner = r.oid)
                AND NOT EXISTS (SELECT 1 FROM pg_database other WHERE other.datallowconn AND other.oid <> d.oid
                    AND has_database_privilege(r.oid, other.oid, 'CONNECT'))
                AND NOT EXISTS (SELECT 1 FROM aclexplode(COALESCE(d.datacl, acldefault('d', d.datdba))) a
                    WHERE a.grantee = 0 AND a.privilege_type IN ('CONNECT', 'TEMPORARY', 'CREATE')),
                ARRAY(SELECT setting FROM pg_db_role_setting s CROSS JOIN LATERAL unnest(s.setconfig) setting
                    WHERE s.setdatabase = d.oid AND s.setrole = 0
                    AND split_part(setting, '=', 1) IN ('app.platform_instance', 'app.operator_identity',
                        'app.tenant_id', 'app.mt_local', 'app.subscription_instance', 'app.release_instance',
                        'app.mt07_operation_id'))
            FROM pg_roles r, pg_database d JOIN pg_roles owner ON owner.oid = d.datdba
            WHERE r.rolname = current_user AND d.datname = current_database()
            """;
        performance ??= TenantPerformance.Disabled;
        var historySql = tenant is null
            ? """SELECT "MigrationId" FROM control."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C" """
            : """SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C" """;
        if (batchTransaction is not null)
        {
            if (tenant is not null || batchTransaction.IsolationLevel != System.Data.IsolationLevel.RepeatableRead)
                throw new TenantTargetException();
            await using var batch = new NpgsqlBatch(connection, batchTransaction);
            batch.BatchCommands.Add(new(sql));
            batch.BatchCommands.Add(new(historySql));
            using var elapsed = performance.Measure("platform.batch_proof");
            await using var results = await batch.ExecuteReaderAsync(token);
            await VerifyMarkerAsync(results);
            if (!await results.NextResultAsync(token)) throw new TenantTargetException();
            await VerifyHistoryAsync(results);
            return;
        }

        using (performance.Measure(tenant is null ? "platform.marker_role" : "tenant.marker_role"))
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync(token);
            await VerifyMarkerAsync(reader);
        }
        using (performance.Measure(tenant is null ? "platform.history" : "tenant.history"))
        {
            await using var history = new NpgsqlCommand(historySql, connection);
            await using var results = await history.ExecuteReaderAsync(token);
            await VerifyHistoryAsync(results);
        }

        async Task VerifyMarkerAsync(NpgsqlDataReader reader)
        {
            var marker = tenant is null ? $"app.platform_instance={endpoint.PlatformMarker}" : $"app.tenant_id={tenant:D}";
            if (!await reader.ReadAsync(token) || reader.GetString(0) != database || reader.GetString(1) != role ||
                reader.GetString(2) != role || reader.IsDBNull(3) || reader.GetString(3) != endpoint.ServerAddress ||
                reader.GetInt32(4) != 5432 || !reader.GetBoolean(5))
                throw new TenantTargetException();
            var markers = reader.GetFieldValue<string[]>(6);
            var operation = markers.SingleOrDefault(value => value.StartsWith("app.mt07_operation_id=", StringComparison.Ordinal));
            if (!markers.Where(value => value != operation).SequenceEqual([marker], StringComparer.Ordinal) ||
                tenant is null && operation is not null ||
                provisioning is { } expectedOperation && operation != $"app.mt07_operation_id={expectedOperation:D}")
                throw new TenantTargetException();
        }

        async Task VerifyHistoryAsync(NpgsqlDataReader results)
        {
            var expected = tenant is null ? PlatformMigrations : TenantMigrations;
            foreach (var id in expected)
                if (!await results.ReadAsync(token) || results.GetString(0) != id) throw new TenantTargetException();
            if (expected.Length == 0) throw new TenantTargetException();
            var extra = await results.ReadAsync(token);
            if (tenant is null && extra && results.GetString(0) == ProductPlatformMigration)
            {
                if (await results.ReadAsync(token)) throw new TenantTargetException();
            }
            else if (extra || productPlatform) throw new TenantTargetException();
        }
    }
}
