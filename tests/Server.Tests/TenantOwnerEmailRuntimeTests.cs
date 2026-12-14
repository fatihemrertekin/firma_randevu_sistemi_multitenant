using Microsoft.Extensions.Configuration;
using Server.Features.Identity;
using Xunit;

namespace Server.Tests;

public sealed class TenantOwnerEmailRuntimeTests
{
    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(true, "2026-12-16", false)]
    [InlineData(true, "2026-12-15", true)]
    public void DisabledAndRestoredRuntimeWaitForTheApprovedUtcDay(bool enabled, string? notBefore, bool expected)
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Enabled"] = enabled.ToString(),
            ["NotBeforeUtcDay"] = notBefore
        }).Build();
        Assert.Equal(expected, TenantOwnerEmailOptions.IsEnabledForDay(settings, new DateOnly(2026, 12, 15)));
    }
}
