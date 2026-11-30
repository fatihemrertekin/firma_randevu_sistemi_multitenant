using System.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Infrastructure;

namespace Server.Features.Staff;

public static class StaffMemberEndpoints
{
    public sealed record MemberResponse(Guid Id, string Name, bool IsActive, Guid Version);
    public sealed record MemberPage(MemberResponse[] Items, int Page, bool HasMore, int PageSize, int TotalCount);
    public sealed record CreateRequest(Guid Id, string Name);
    public sealed record RenameRequest(string Name, Guid Version);
    public sealed record StatusRequest(bool? IsActive, Guid Version);
    public sealed record DeleteRequest(Guid Version);

    public static void MapStaffMemberEndpoints(this IEndpointRouteBuilder app)
    {
        var root = app.MapGroup("/api/staff-members").RequireRateLimiting("staff-management");
        var read = root.MapGroup("").RequireAuthorization(StaffReadAuthorization.Personnel);
        read.MapGet("/", ListAsync);
        read.MapGet("/{id:guid}", ReadAsync);
        read.MapGet("/{id:guid}/hours", StaffHoursEndpoints.ReadAsync);
        read.MapGet("/{id:guid}/assigned-services", StaffServiceEndpoints.ReadAssignedAsync);
        var members = root.MapGroup("").RequireAuthorization("Owner");
        members.MapPost("/", CreateAsync);
        members.MapPost("/{id:guid}", RenameAsync);
        members.MapPost("/{id:guid}/status", StatusAsync);
        members.MapPost("/{id:guid}/delete", DeleteAsync);
        members.MapStaffServiceEndpoints();
        members.MapStaffHoursEndpoints();
    }

    private static MemberResponse Response(StaffMember member) => new(member.Id, member.Name, member.IsActive, member.Version);
    private static IResult Conflict() => Results.Problem(statusCode: 409, title: "Personel kaydı değişti. Güncel kaydı yükleyin.");
    private static bool ValidName(string? name) => name is { Length: >= 1 and <= 100 } && !name.Any(char.IsControl);
    private static CancellationTokenSource Timeout(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        return timeout;
    }

    internal static Task<IResult> ListFilterAsync(HttpContext context, AppDbContext db, int page = 1, int pageSize = 20) =>
        ListPageAsync(context, db, page, pageSize, filter: true);

    private static Task<IResult> ListAsync(HttpContext context, AppDbContext db, int page = 1, int pageSize = 20) =>
        ListPageAsync(context, db, page, pageSize, filter: false);

    internal static Task<IResult> ListForAppointmentAsync(HttpContext context, AppDbContext db, Guid serviceId, int page = 1, int pageSize = 20) =>
        ListPageAsync(context, db, page, pageSize, filter: true, serviceId);

    private static async Task<IResult> ListPageAsync(HttpContext context, AppDbContext db, int page, int pageSize, bool filter, Guid? serviceId = null)
    {
        using var timeout = Timeout(context);
        if (serviceId == Guid.Empty || page is < 1 or > 10000 || pageSize is < 1 or > 50)
            return Results.Problem(statusCode: 400, title: "Geçerli sayfa ve 1–50 arası sayfa boyutu gerekli.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, timeout.Token);
        var query = db.StaffMembers.AsNoTracking().Where(member => !member.IsDeleted);
        if (serviceId is { } selected)
            query = query.Where(member => member.IsActive && db.StaffServiceAssignments.Any(assignment =>
                assignment.StaffMemberId == member.Id && assignment.ServiceDefinitionId == selected && db.ServiceDefinitions.Any(service =>
                    service.Id == selected && service.IsActive && !service.IsDeleted)));
        var totalCount = await query.CountAsync(timeout.Token);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling((double)totalCount / pageSize)));
        var rows = await query.OrderBy(member => member.Name).ThenBy(member => member.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1)
            .Select(member => new MemberResponse(member.Id, member.Name, member.IsActive, member.Version)).ToArrayAsync(timeout.Token);
        await transaction.CommitAsync(timeout.Token);
        return filter
            ? Results.Ok(new
            {
                Items = rows.Take(pageSize).Select(row => new { row.Id, row.Name, row.IsActive }),
                Page = page,
                HasMore = rows.Length > pageSize,
                PageSize = pageSize,
                TotalCount = totalCount
            })
            : Results.Ok(new MemberPage(rows.Take(pageSize).ToArray(), page, rows.Length > pageSize, pageSize, totalCount));
    }

    private static async Task<IResult> ReadAsync(Guid id, HttpContext context, AppDbContext db)
    {
        using var timeout = Timeout(context);
        var member = await db.StaffMembers.AsNoTracking().SingleOrDefaultAsync(member => member.Id == id && !member.IsDeleted, timeout.Token);
        return member is null ? Results.NotFound() : Results.Ok(Response(member));
    }

    private static void Audit(AppDbContext db, StaffMember member, Guid actorId, string kind, TimeProvider clock) =>
        db.StaffMemberAudits.Add(new StaffMemberAudit
        {
            Id = Guid.NewGuid(),
            StaffMemberId = member.Id,
            ActorId = actorId,
            Kind = kind,
            MemberVersion = member.Version,
            OccurredAt = clock.GetUtcNow()
        });

    private static async Task<IResult> CreateAsync(CreateRequest request, HttpContext context, IAntiforgery antiforgery,
        AppDbContext db, UserManager<AppUser> users, TimeProvider clock)
    {
        using var timeout = Timeout(context);
        if (!await AuthEndpoints.HasValidCsrfAsync(antiforgery, context))
            return AuthEndpoints.InvalidCsrf();
        var name = request.Name?.Trim();
        if (!ValidName(name)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Ad soyad 1–100 karakter olmalı ve kontrol karakteri içermemeli."] });
        if (request.Id == Guid.Empty) return Results.Problem(statusCode: 400, title: "Kayıt istek kimliği gerekli.");
        await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
        var owner = await OwnerMutationAuthorization.LockAsync(context, db, users, timeout.Token);
        if (owner is null) return Results.Unauthorized();
        var version = Guid.NewGuid();
        // İki Owner aynı isteği gönderse de DB tek kayıt oluşturur; isim tekil değildir.
        var added = await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"StaffMembers\" (\"Id\", \"Name\", \"IsActive\", \"Version\") VALUES ({request.Id}, {name!}, TRUE, {version}) ON CONFLICT (\"Id\") DO NOTHING", timeout.Token);
        var member = await db.StaffMembers.SingleAsync(member => member.Id == request.Id, timeout.Token);
        if (added == 0) return !member.IsDeleted && member.Name == name ? Results.Ok(Response(member)) : Conflict();
        Audit(db, member, owner.Id, "Created", clock);
        await db.SaveChangesAsync(timeout.Token);
        await transaction.CommitAsync(timeout.Token);
        return Results.Created(TenantManagementEndpoints.Location(context, $"/api/staff-members/{member.Id}"), Response(member));
    }

    private static Task<IResult> RenameAsync(Guid id, RenameRequest request, HttpContext context, IAntiforgery antiforgery,
        AppDbContext db, UserManager<AppUser> users, TimeProvider clock) =>
        ChangeAsync(id, request.Name, null, request.Version, context, antiforgery, db, users, clock);

    private static Task<IResult> StatusAsync(Guid id, StatusRequest request, HttpContext context, IAntiforgery antiforgery,
        AppDbContext db, UserManager<AppUser> users, TimeProvider clock) =>
        ChangeAsync(id, null, request.IsActive, request.Version, context, antiforgery, db, users, clock);

    private static Task<IResult> DeleteAsync(Guid id, DeleteRequest request, HttpContext context, IAntiforgery antiforgery,
        AppDbContext db, UserManager<AppUser> users, TimeProvider clock) =>
        ChangeAsync(id, null, null, request.Version, context, antiforgery, db, users, clock, deleting: true);

    private static async Task<IResult> ChangeAsync(Guid id, string? name, bool? active, Guid version, HttpContext context,
        IAntiforgery antiforgery, AppDbContext db, UserManager<AppUser> users, TimeProvider clock, bool deleting = false)
    {
        using var timeout = Timeout(context);
        if (!await AuthEndpoints.HasValidCsrfAsync(antiforgery, context))
            return AuthEndpoints.InvalidCsrf();
        name = name?.Trim();
        if (!deleting && active is null && !ValidName(name)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Ad soyad 1–100 karakter olmalı ve kontrol karakteri içermemeli."] });
        if (version == Guid.Empty) return Results.Problem(statusCode: 400, title: "Personel sürümü gerekli.");
        await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
        var owner = await OwnerMutationAuthorization.LockAsync(context, db, users, timeout.Token);
        if (owner is null) return Results.Unauthorized();
        var member = await db.StaffMembers.FromSqlInterpolated($"SELECT * FROM \"StaffMembers\" WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(timeout.Token);
        if (member is null) return Results.NotFound();
        if (member.IsDeleted) return deleting ? Results.NoContent() : Results.NotFound();
        if (member.Version != version) return Conflict();
        if (!deleting && (active is null ? member.Name == name : member.IsActive == active)) return Results.Ok(Response(member));
        var kind = deleting ? "Deleted" : active is null ? "Renamed" : active.Value ? "Activated" : "Deactivated";
        if (deleting) { member.IsDeleted = true; member.IsActive = false; }
        else if (active.HasValue) member.IsActive = active.Value;
        else member.Name = name!;
        member.Version = Guid.NewGuid();
        Audit(db, member, owner.Id, kind, clock);
        await db.SaveChangesAsync(timeout.Token);
        await transaction.CommitAsync(timeout.Token);
        return deleting ? Results.NoContent() : Results.Ok(Response(member));
    }
}
