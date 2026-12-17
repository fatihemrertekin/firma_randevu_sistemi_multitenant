using Microsoft.AspNetCore.Antiforgery;
using Server.Features.Audit;
using Server.Features.Business;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Features.Services;
using Server.Features.Staff;
using Server.Features.Subscriptions;
using Server.Features.WhatsApp;

namespace Server.Infrastructure;

internal sealed class TenantManagementEndpoints
{
    internal static readonly TenantManagementEndpoints Common = new();
    internal static readonly TenantManagementEndpoints Document = new();
    internal static readonly TenantManagementEndpoints Probe = new();
    internal static readonly TenantManagementEndpoints Product = new();
    internal static readonly TenantManagementEndpoints BookingDocument = new();
    internal static readonly TenantManagementEndpoints BookingApi = new();
    internal static readonly TenantManagementEndpoints OwnerAccess = new();

    internal static async Task RequireClassifiedEndpoint(HttpContext context, RequestDelegate next)
    {
        var endpoint = context.GetEndpoint();
        var surface = endpoint?.Metadata.GetMetadata<TenantSurfaceMetadata>()?.Surface;
        var kind = endpoint?.Metadata.GetMetadata<TenantManagementEndpoints>();
        var classified = surface switch
        {
            null => kind == Common,
            TenantSurface.Panel => kind == Document || kind == Probe || kind == Product || kind == OwnerAccess,
            TenantSurface.Booking => (kind == BookingDocument || kind == BookingApi) &&
                context.Request.Path.Value?.Any(char.IsAsciiLetterUpper) != true,
            _ => false
        };
        if (!classified)
        {
            context.Response.StatusCode = 404;
            return;
        }
        await next(context);
    }

    internal static void Map(RouteGroupBuilder product, bool publicBooking, bool workers = false)
    {
        product.MapBusinessProfileEndpoints();
        product.MapBusinessHoursEndpoints();
        product.MapAuditLogEndpoints();
        product.MapStaffMemberEndpoints();
        product.MapServiceDefinitionEndpoints();
        product.MapAppointmentEndpoints(includeReminders: workers);
        if (workers) product.MapWhatsAppManagementEndpoints(synthetic: true);
        product.MapBookingPolicyEndpoints();
        if (publicBooking)
        {
            product.MapSubscriptionEndpoints();
            product.MapPublicBookingBlockEndpoints();
        }
        else product.MapSubscriptionAccessEndpoint();
    }

    internal static bool RequiresVerification(HttpContext context)
    {
        var kind = context.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>();
        return kind == Product || kind == BookingApi || kind == BookingDocument;
    }

    internal static async Task RequireMutationProof(HttpContext context, RequestDelegate next)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>() == Product && !HttpMethods.IsGet(context.Request.Method) &&
            !HttpMethods.IsHead(context.Request.Method) &&
            !await AuthEndpoints.HasValidCsrfAsync(context.RequestServices.GetRequiredService<IAntiforgery>(), context))
        {
            await AuthEndpoints.InvalidCsrf().ExecuteAsync(context);
            return;
        }
        await next(context);
    }

    internal static string Location(HttpContext context, string path) =>
        context.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>() == Product
            ? $"/isletme/{context.RequestServices.GetRequiredService<TenantRequest>().Route.Slug}{path}"
            : path;
}
