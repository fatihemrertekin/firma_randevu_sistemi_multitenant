using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SubscriptionOperator.Control;

public sealed class OperatorControlDesignFactory : IDesignTimeDbContextFactory<OperatorControlDb>
{
    public OperatorControlDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<OperatorControlDb>();
        OperatorControlDb.Configure(options, "Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1");
        return new OperatorControlDb(options.Options);
    }
}
