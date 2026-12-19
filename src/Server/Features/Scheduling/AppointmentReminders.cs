using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

public static class AppointmentReminders
{
    internal static Task SyncAsync(HttpContext context, AppDbContext db, Appointment appointment, AppointmentTimeBlock block, DateTimeOffset now,
        CancellationToken token, bool statusEvent = false, bool timeChanged = false) =>
        context.RequestServices.GetService<Server.Features.WhatsApp.WhatsAppReminders>() is { } reminders
            ? reminders.SyncAsync(db, appointment, block, now, token, statusEvent, timeChanged)
            : Task.CompletedTask;

    public sealed record DisableRequest(Guid Version);
    public sealed record ReminderResponse(Guid AppointmentVersion, bool Suppressed, bool HasStarted,
        DateTimeOffset? ScheduledFor, bool DispatchEnabled);

    internal static void MapAppointmentReminderEndpoints(RouteGroupBuilder appointments)
    {
        appointments.MapGet("/{id:guid}/reminder", ReadAsync);
        appointments.MapPost("/{id:guid}/reminder/disable", DisableAsync);
    }

    private static async Task<IResult> ReadAsync(Guid id, HttpContext context, AppDbContext db)
    {
        using var timeout = AppointmentEndpoints.Timeout(context);
        {
            var appointment = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, timeout.Token);
            if (appointment is null) return Results.NotFound();
            var settings = await db.WhatsAppSettings.AsNoTracking().SingleAsync(timeout.Token);
            var consent = await db.WhatsAppConsents.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == id, timeout.Token);
            var jobs = await db.WhatsAppJobs.AsNoTracking().Where(x => x.AppointmentId == id && x.Kind == "Reminder").ToArrayAsync(timeout.Token);
            return Results.Ok(new
            {
                appointmentVersion = appointment.Version,
                suppressed = consent?.RevokedAt is not null,
                hasStarted = jobs.Any(x => x.StartedAt is not null),
                scheduledFor = jobs.Where(x => x.Status is "Pending" or "Processing").Min(x => (DateTimeOffset?)x.DueAt),
                dispatchEnabled = settings.Enabled && context.RequestServices.GetRequiredService<Server.Features.WhatsApp.WhatsAppOptions>().DispatchEnabled,
                channel = "WhatsApp",
                consentAccepted = consent is { RevokedAt: null, VerifiedAt: not null } && consent.Generation == settings.Generation
            });
        }
    }

    private static async Task<IResult> DisableAsync(Guid id, DisableRequest request, HttpContext context,
        IAntiforgery csrf, AppDbContext db, UserManager<AppUser> users, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(context); var token = timeout.Token;
        if (!await AuthEndpoints.HasValidCsrfAsync(csrf, context)) return AuthEndpoints.InvalidCsrf();
        if (id == Guid.Empty || request.Version == Guid.Empty) return Results.Problem(statusCode: 400, title: "Randevu ve güncel sürüm gerekli.");
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var owner = await OwnerMutationAuthorization.LockAsync(context, db, users, token, checkSubscription: false);
        if (owner is null) return Results.Unauthorized();
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        if (appointment is null) return Results.NotFound();
        if (appointment.Version != request.Version) return Results.Problem(statusCode: 409, title: "Randevu değişti. Güncel kaydı yükleyin.");
        {
            await Server.Features.WhatsApp.WhatsAppReminders.LockAsync(db, token);
            await Server.Features.WhatsApp.WhatsAppReminders.RevokeConsentAsync(db, appointment, clock.GetUtcNow(), token);
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
            return Results.NoContent();
        }
    }
}
