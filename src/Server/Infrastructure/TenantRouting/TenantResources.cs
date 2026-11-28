namespace Server.Infrastructure;

internal sealed class TenantResources<T>(Func<Guid, T> create) where T : class
{
    internal const int Limit = 128;
    private readonly Dictionary<Guid, T> resources = [];
    private readonly object gate = new();

    // Only call after verifying the platform route and the tenant entry in trusted local configuration.
    internal T For(Guid id)
    {
        lock (gate)
        {
            if (resources.TryGetValue(id, out var resource)) return resource;
            if (resources.Count >= Limit) throw new TenantTargetException();
            resource = create(id);
            resources.Add(id, resource);
            return resource;
        }
    }
}
