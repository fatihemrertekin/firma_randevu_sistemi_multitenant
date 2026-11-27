using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class WhatsAppConsentProofTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    internal static async Task<HttpResponseMessage> Message(WhatsAppReminderTests.Fixture f, string content, string sender = "905000000001", string contact = "905000000001",
        string waba = "200", string phone = "300", string provider = "wamid.customer-proof", bool signed = true, DateTimeOffset? occurred = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            @object = "whatsapp_business_account",
            entry = new[] { new { id = waba, changes = new[] { new { field = "messages", value = new {
            messaging_product = "whatsapp", metadata = new { phone_number_id = phone }, contacts = new[] { new { wa_id = contact } },
            messages = new[] { new { from = sender, id = provider, type = "text", timestamp = (occurred ?? f.Base.Clock.Now).ToUnixTimeSeconds().ToString(), text = new { body = content } } }
        } } } } }
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/whatsapp-reminders/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        if (signed) request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("synthetic-app-secret-32-characters"), Encoding.UTF8.GetBytes(payload))));
        using var client = f.Base.Client(); return await client.SendAsync(request, Token);
    }
    internal static async Task<(PublicAppointmentEndpoints.Response Result, HttpClient Guest)> Book(WhatsAppReminderTests.Fixture f)
    {
        await using (var db = f.Base.Db()) { (await db.BookingPolicies.SingleAsync(Token)).RequiresBusinessApproval = false; await db.SaveChangesAsync(Token); }
        var guest = f.Base.Client(); var body = f.Base.Request() with { StartsAt = "2026-10-19T12:00:00+03:00" };
        using var created = await f.Post(guest, "/api/public-booking/appointments", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        guest.DefaultRequestHeaders.Authorization = new("Bearer", body.AccessSecret);
        return ((await created.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token))!, guest);
    }

    [Theory]
    [InlineData("sender")]
    [InlineData("contact")]
    [InlineData("waba")]
    [InlineData("phone")]
    [InlineData("signature")]
    [InlineData("nonce")]
    [InlineData("expired")]
    [InlineData("old-timestamp")]
    [InlineData("generation")]
    public async Task InvalidProofNeverGrantsPermissionOrSendsReminder(string invalid)
    {
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner);
        var booking = await Book(f); using var guest = booking.Guest; var path = $"/api/public-booking/appointments/{booking.Result.Id}/whatsapp-consent";
        using var checkbox = await f.Post(guest, path, new WhatsAppEndpoints.ConsentRequest(true, WhatsAppConsentEndpoints.TextVersion)); Assert.Equal(HttpStatusCode.Conflict, checkbox.StatusCode);
        using var start = await f.Post(guest, path + "/start", new { }); Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var challenge = await start.Content.ReadFromJsonAsync<JsonElement>(Token); var content = challenge.GetProperty("message").GetString()!;
        if (invalid == "expired") f.Base.Clock.Now = f.Base.Clock.Now.AddMinutes(15);
        if (invalid == "generation") { await using var db = f.Base.Db(); (await db.WhatsAppSettings.SingleAsync(Token)).Generation = Guid.NewGuid(); await db.SaveChangesAsync(Token); }
        using var response = await Message(f, invalid == "nonce" ? "RANDEVU IZIN " + new string('x', 43) : content,
            sender: invalid == "sender" ? "905000000002" : "905000000001", contact: invalid == "contact" ? "905000000002" : "905000000001",
            waba: invalid == "waba" ? "999" : "200", phone: invalid == "phone" ? "999" : "300", signed: invalid != "signature",
            occurred: invalid == "old-timestamp" ? f.Base.Clock.Now.AddMinutes(-1) : null);
        Assert.Equal(invalid == "signature" ? HttpStatusCode.Unauthorized : HttpStatusCode.OK, response.StatusCode);
        await f.Work(); Assert.Empty(f.Meta.Sent);
        await using var final = f.Base.Db(); Assert.Empty(await final.WhatsAppConsents.ToArrayAsync(Token)); Assert.Empty(await final.WhatsAppJobs.ToArrayAsync(Token));
        if (invalid == "expired") Assert.Empty((await final.WhatsAppConsentChallenges.SingleAsync(Token)).ProtectedToken);
        Assert.Single(await final.Appointments.ToArrayAsync(Token));
    }

    [Fact]
    public async Task OnlySignedMatchingCustomerMessageGrantsOnceAndRevocationStopsFutureSending()
    {
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner);
        var booking = await Book(f); using var guest = booking.Guest; var path = $"/api/public-booking/appointments/{booking.Result.Id}/whatsapp-consent";
        using var start = await f.Post(guest, path + "/start", new { }); var challenge = await start.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.StartsWith("https://wa.me/905000000042?text=", challenge.GetProperty("url").GetString());
        await f.Work(); await using (var db = f.Base.Db()) { Assert.Empty(await db.WhatsAppConsents.ToArrayAsync(Token)); Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(Token)); }
        var message = challenge.GetProperty("message").GetString()!;
        using var accepted = await Message(f, message); using var repeated = await Message(f, message);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode); Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using var newChallenge = await f.Post(guest, path + "/start", new { }); Assert.Equal(HttpStatusCode.Conflict, newChallenge.StatusCode);
        await using (var db = f.Base.Db())
        {
            var consent = await db.WhatsAppConsents.SingleAsync(Token); Assert.Equal("WhatsAppWebhook", consent.Source); Assert.NotNull(consent.VerifiedAt);
            Assert.NotNull(consent.ProviderMessageHash); Assert.DoesNotContain("wamid.", consent.ProviderMessageHash);
            Assert.Empty((await db.WhatsAppConsentChallenges.SingleAsync(Token)).ProtectedToken);
            Assert.Equal(2, await db.WhatsAppJobs.CountAsync(Token));
        }
        await f.Due(); await Task.WhenAll(f.Work(), f.Work()); Assert.Single(f.Meta.Sent);
        f.Base.App.Services.GetRequiredService<IConfiguration>()["WhatsApp:Enabled"] = "false";
        using var revoked = await f.Post(guest, path, new WhatsAppEndpoints.ConsentRequest(false, WhatsAppConsentEndpoints.TextVersion)); Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        f.Base.App.Services.GetRequiredService<IConfiguration>()["WhatsApp:Enabled"] = "true";
        using var replay = await Message(f, message, provider: "wamid.replayed-new-id"); Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        await f.Work(); Assert.Single(f.Meta.Sent);
        await using var final = f.Base.Db(); Assert.NotNull((await final.WhatsAppConsents.SingleAsync(Token)).RevokedAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OptOutBeforeProofPermanentlyConsumesChallengeWithoutClaimingCustomerConsent(bool ownerOptOut)
    {
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner);
        var booking = await Book(f); using var guest = booking.Guest; var path = $"/api/public-booking/appointments/{booking.Result.Id}/whatsapp-consent";
        using var start = await f.Post(guest, path + "/start", new { });
        var message = (await start.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("message").GetString()!;
        using var revoked = ownerOptOut
            ? await f.Post(owner, $"/api/appointments/{booking.Result.Id}/reminder/disable", new AppointmentReminders.DisableRequest(booking.Result.Version))
            : await f.Post(guest, path, new WhatsAppEndpoints.ConsentRequest(false, WhatsAppConsentEndpoints.TextVersion));
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using var late = await Message(f, message); Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        using var restart = await f.Post(guest, path + "/start", new { }); Assert.Equal(HttpStatusCode.Conflict, restart.StatusCode);
        await f.Work(); Assert.Empty(f.Meta.Sent);
        await using var db = f.Base.Db(); var consent = await db.WhatsAppConsents.SingleAsync(Token);
        Assert.Equal("OptOut", consent.Source); Assert.NotNull(consent.RevokedAt); Assert.Null(consent.VerifiedAt); Assert.Null(consent.ProviderMessageHash);
        Assert.NotNull((await db.WhatsAppConsentChallenges.SingleAsync(Token)).ConsumedAt); Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(Token));
        Assert.Empty((await db.WhatsAppConsentChallenges.SingleAsync(Token)).ProtectedToken);
    }

    [Fact]
    public async Task ProtectedConnectionTokenCannotBeExposedAsCustomerConsentCode()
    {
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner);
        var booking = await Book(f); using var guest = booking.Guest; var path = $"/api/public-booking/appointments/{booking.Result.Id}/whatsapp-consent/start";
        using var first = await f.Post(guest, path, new { }); Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var original = (await first.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("message").GetString();
        await using (var db = f.Base.Db())
        {
            (await db.WhatsAppConsentChallenges.SingleAsync(Token)).ProtectedToken = (await db.WhatsAppSettings.SingleAsync(Token)).ProtectedToken!;
            await db.SaveChangesAsync(Token);
        }
        using var next = await f.Post(guest, path, new { }); Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        var payload = await next.Content.ReadAsStringAsync(Token); Assert.DoesNotContain("synthetic-access-token", payload);
        var replacement = JsonSerializer.Deserialize<JsonElement>(payload).GetProperty("message").GetString();
        Assert.NotEqual(original, replacement); Assert.Equal(56, replacement!.Length);
        await using var final = f.Base.Db(); Assert.Empty(await final.WhatsAppConsents.ToArrayAsync(Token)); Assert.Empty(f.Meta.Sent);
    }
}
