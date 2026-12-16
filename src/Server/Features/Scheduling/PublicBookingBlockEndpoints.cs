using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal static class PublicBookingBlockEndpoints
{
    internal sealed record Request(string? Phone, bool? Blocked);

    internal static void MapPublicBookingBlockEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/booking-policy/customer-block", WriteOrReadAsync)
            .RequireAuthorization("Owner").RequireRateLimiting("booking-policy");

    private static async Task<IResult> WriteOrReadAsync(Request request, HttpContext context,
        AppDbContext db, UserManager<AppUser> users, TimeProvider clock)
    {
        if (!PublicAppointmentEndpoints.TryNormalizePhone(request.Phone, out var phone))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["phone"] = ["Geçerli bir Türkiye cep telefonu numarası girin."] });

        using var timeout = AppointmentEndpoints.Timeout(context);
        var token = timeout.Token;
        if (request.Blocked is not { } blocked)
            return Results.Ok(new { blocked = await db.PublicBookingBlocks.AnyAsync(x => x.Phone == phone, token) });

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // A block and a booking for the same tenant have an unambiguous order. Existing appointments stay intact.
        await PublicBookingQuota.LockAsync(db, token);
        if (await OwnerMutationAuthorization.LockAsync(context, db, users, token) is null)
            return Results.Unauthorized();
        var current = await db.PublicBookingBlocks.FindAsync([phone], token);
        if (blocked && current is null) db.PublicBookingBlocks.Add(new() { Phone = phone, CreatedAt = clock.GetUtcNow() });
        if (!blocked && current is not null) db.PublicBookingBlocks.Remove(current);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new { blocked });
    }
}
