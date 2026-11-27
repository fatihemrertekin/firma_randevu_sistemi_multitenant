using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class SmsFreeBookingBrowserTests
{
    [Fact]
    public async Task CustomerCreatesWithoutAnyMessagingAndOwnerSeesItInActualPanel()
    {
        if (Environment.GetEnvironmentVariable("WHATSAPP_BROWSER_ACCEPTANCE") != "1") return;
        var token = TestContext.Current.CancellationToken;
        await using var f = new WhatsAppReminderTests.Fixture { Feature = false }; await f.Start(); f.Base.App.UseKestrel(0);
        using var owner = await f.Owner();
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var info = new System.Diagnostics.ProcessStartInfo("node") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        info.ArgumentList.Add("tests/Web.E2E/p13-booking.cjs");
        info.Environment["WHATSAPP_TEST_ORIGIN"] = owner.BaseAddress!.GetLeftPart(UriPartial.Authority); info.Environment["WHATSAPP_TEST_COOKIE"] = f.AuthCookie;
        using var process = System.Diagnostics.Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync(token); var errors = process.StandardError.ReadToEndAsync(token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); } finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        Assert.True(process.ExitCode == 0, (await output) + (await errors));
        await using var db = f.Base.Db(); Assert.Single(await db.Appointments.ToArrayAsync(token));
        await BookingTestFixture.AssertNoLegacySchemaAsync(db);
        Assert.Empty(await db.WhatsAppConsents.ToArrayAsync(token)); Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(token)); Assert.Empty(f.Meta.Sent);
    }
}
