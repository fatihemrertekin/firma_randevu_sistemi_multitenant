using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class WhatsAppBudgetTests
{
    [Theory]
    [InlineData("daily")]
    [InlineData("monthly")]
    [InlineData("cost")]
    public async Task ParallelDistinctAppointmentsCannotOverspendAndUnknownDeliveryKeepsItsReservation(string ceiling)
    {
        var token = TestContext.Current.CancellationToken;
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner);
        await f.Book(owner);
        var secondStaff = Guid.NewGuid();
        await using (var db = f.Base.Db())
        {
            db.StaffMembers.Add(new() { Id = secondStaff, Name = "Sentetik ikinci çalışan", Version = Guid.NewGuid() });
            db.StaffServiceAssignments.Add(new() { StaffMemberId = secondStaff, ServiceDefinitionId = f.Base.ServiceId });
            for (var day = 0; day < 7; day++) db.StaffWorkingDays.Add(new() { StaffMemberId = secondStaff, Day = day, OpensAtMinute = 540, ClosesAtMinute = 1200 });
            await db.SaveChangesAsync(token);
        }
        using var created = await f.Post(owner, "/api/appointments/", new AppointmentEndpoints.CreateRequest(Guid.NewGuid(), f.Base.ServiceId, f.Base.ServiceVersion,
            secondStaff, "2026-10-19T12:00:00+03:00", "Sentetik ikinci müşteri", "05000000002"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var second = (await created.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(token))!;
        await using (var db = f.Base.Db())
        {
            var settings = await db.WhatsAppSettings.SingleAsync(token);
            db.WhatsAppConsents.Add(new()
            {
                AppointmentId = second.Id,
                PhoneHash = WhatsAppReminders.Hash(Assert.IsType<string>(second.CustomerPhone)),
                AcceptedAt = f.Base.Clock.Now,
                VerifiedAt = f.Base.Clock.Now,
                Source = "WhatsAppWebhook",
                TextVersion = WhatsAppConsentEndpoints.TextVersion,
                ProviderMessageHash = WhatsAppReminders.Hash("synthetic-second-proof"),
                Generation = settings.Generation
            });
            settings.DailyLimit = ceiling == "daily" ? 1 : 100;
            settings.MonthlyLimit = ceiling == "monthly" ? 1 : 2000;
            settings.MonthlyCostLimit = ceiling == "cost" ? 0.05m : 10m;
            await db.SaveChangesAsync(token);
        }
        await f.Work(); await f.Work(); await f.Due();
        f.Meta.SendResult = _ => throw new HttpRequestException("synthetic reply lost");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => f.Work())); await f.Work();
        Assert.Single(f.Meta.Sent);
        await using var final = f.Base.Db(); var attempt = await final.WhatsAppAttempts.SingleAsync(token);
        Assert.Equal(0.05m, attempt.ReservedCost); Assert.Equal("Unknown", attempt.Outcome);
        var due = await final.WhatsAppJobs.Where(x => x.DueAt <= f.Base.Clock.Now).ToArrayAsync(token);
        Assert.Equal(2, due.Length); Assert.Contains(due, x => x.Status == "Unknown"); Assert.Contains(due, x => x.Status == "Budget");
        await f.Work(); Assert.Single(f.Meta.Sent); Assert.Single(await final.WhatsAppAttempts.ToArrayAsync(token));
    }
}
