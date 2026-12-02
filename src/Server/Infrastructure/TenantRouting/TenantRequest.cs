using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Server.Infrastructure;

internal sealed class TenantRequest : IAsyncDisposable
{
    private TenantRoute? route;
    private NpgsqlConnection? connection;
    private TenantEndpoint? endpoint;
    private TenantCredential? credential;
    private Func<CancellationToken, Task>? confirmRouting;
    private Guid? provisioning;
    private bool verified;
    private bool identityPinned;

    internal TenantRoute Route => route ?? throw new TenantTargetException();
    internal TenantRoute? BoundRoute => route;

    internal async Task BindAsync(TenantRoute target, TenantEndpoint destination, TenantCredential access, CancellationToken token,
        Func<CancellationToken, Task>? confirmCurrentRouting = null, Guid? provisioningOperation = null)
    {
        if (connection is not null || target.TenantId != access.TenantId) throw new TenantTargetException();
        endpoint = destination;
        credential = access;
        confirmRouting = confirmCurrentRouting;
        provisioning = provisioningOperation;
        connection = destination.Openable(access.Database, access.Role, access.Password);
        connection.StateChange += (_, _) => verified = false;
        await connection.OpenAsync(token);
        await ValidateOpenConnectionAsync(connection, token);
        route = target;
    }

    internal AppDbContext CreateDbContext()
    {
        _ = Route;
        var active = connection ?? throw new TenantTargetException();
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(active)
            .AddInterceptors(new VerifyReopenedConnection(this), new VerifyCommandConnection(this))
            .Options);
    }

    private async Task ValidateOpenConnectionAsync(DbConnection candidate, CancellationToken token)
    {
        verified = false;
        if (candidate != connection || connection is null || endpoint is null || credential is null)
            throw new TenantTargetException();
        try
        {
            if (identityPinned) throw new TenantTargetException();
            await TenantDatabaseVerification.VerifyAsync(connection, endpoint, credential.Database, credential.Role, credential.TenantId, token, provisioning);
            if (confirmRouting is not null)
            {
                // Database-local, session-scoped. Pooling=false makes close and cancellation release it.
                await using var admission = new NpgsqlCommand("SELECT pg_try_advisory_lock_shared(70808, 1)", connection);
                if (await admission.ExecuteScalarAsync(token) is not true) throw new TenantTargetException();
                await confirmRouting(token);
            }
            verified = true;
        }
        catch
        {
            await connection.CloseAsync();
            throw;
        }
    }

    internal void PinIdentityConnection()
    {
        if (!verified || connection?.State != ConnectionState.Open) throw new TenantTargetException();
        // A reopened connection cannot carry an earlier session or transaction advisory lock.
        identityPinned = true;
    }

    internal async Task ConfirmCurrentAsync(CancellationToken token)
    {
        if (!verified || route is null || connection?.State != ConnectionState.Open || confirmRouting is null)
            throw new TenantTargetException();
        await confirmRouting(token);
    }

    private void RequireProof(DbCommand command)
    {
        if (!verified || route is null || command.Connection != connection || connection?.State != ConnectionState.Open)
            throw new TenantTargetException();
    }

    public async ValueTask DisposeAsync()
    {
        var active = connection;
        connection = null;
        verified = false;
        if (active is not null) await active.DisposeAsync();
    }

    private sealed class VerifyReopenedConnection(TenantRequest scope) : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result) => throw new TenantTargetException();

        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default) => scope.ValidateOpenConnectionAsync(connection, cancellationToken);
    }

    private sealed class VerifyCommandConnection(TenantRequest scope) : DbCommandInterceptor
    {
        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        { scope.RequireProof(command); return result; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) => ValueTask.FromResult(ReaderExecuting(command, eventData, result));

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result)
        { scope.RequireProof(command); return result; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) => ValueTask.FromResult(NonQueryExecuting(command, eventData, result));

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result)
        { scope.RequireProof(command); return result; }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result, CancellationToken cancellationToken = default) => ValueTask.FromResult(ScalarExecuting(command, eventData, result));
    }
}
