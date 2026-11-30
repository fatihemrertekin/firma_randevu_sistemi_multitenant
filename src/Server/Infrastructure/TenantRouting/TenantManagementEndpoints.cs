using Microsoft.AspNetCore.Antiforgery;
using Server.Features.Audit;
using Server.Features.Business;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Features.Services;
using Server.Features.Staff;
using Server.Features.Subscriptions;

namespace Server.Infrastructure;

internal sealed class TenantManagementEndpoints
{
    internal static readonly TenantManagementEndpoints Common = new();
    internal static readonly TenantManagementEndpoints Document = new();
    internal static readonly TenantManagementEndpoints Probe = new();
    internal static readonly TenantManagementEndpoints Product = new();

    internal static async Task RequireClassifiedEndpoint(HttpContext context, RequestDelegate next)
    {
        var endpoint = context.GetEndpoint();
        var surface = endpoint?.Metadata.GetMetadata<TenantSurfaceMetadata>()?.Surface;
        var kind = endpoint?.Metadata.GetMetadata<TenantManagementEndpoints>();
        if (kind is null || (kind == Common ? surface is not null : surface != TenantSurface.Panel))
        {
            context.Response.StatusCode = 404;
            return;
        }
        await next(context);
    }

    internal static void Map(RouteGroupBuilder product)
    {
        product.MapBusinessProfileEndpoints();
        product.MapBusinessHoursEndpoints();
        product.MapAuditLogEndpoints();
        product.MapStaffMemberEndpoints();
        product.MapServiceDefinitionEndpoints();
        product.MapAppointmentEndpoints(includeReminders: false);
        product.MapBookingPolicyEndpoints();
        product.MapSubscriptionAccessEndpoint();
    }

    internal static bool RequiresVerification(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>() == Product;

    internal static async Task RequireMutationProof(HttpContext context, RequestDelegate next)
    {
        if (RequiresVerification(context) && !HttpMethods.IsGet(context.Request.Method) &&
            !HttpMethods.IsHead(context.Request.Method) &&
            !await AuthEndpoints.HasValidCsrfAsync(context.RequestServices.GetRequiredService<IAntiforgery>(), context))
        {
            await AuthEndpoints.InvalidCsrf().ExecuteAsync(context);
            return;
        }
        await next(context);
    }

    internal static string Location(HttpContext context, string path) =>
        RequiresVerification(context)
            ? $"/isletme/{context.RequestServices.GetRequiredService<TenantRequest>().Route.Slug}{path}"
            : path;
}
