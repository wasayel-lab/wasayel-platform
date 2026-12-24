using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Gates;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Audit;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features;

public static class FeatureEndpoints
{
    public static IEndpointRouteBuilder MapFeatureEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/studio/apps/{slug}/features/bind", async (
            string slug, HttpRequest req, StudioAuth auth,
            TenantAdminGuard guard, TenantFeatureService features,
            ProviderVault vault, AuditWriter audit) =>
        {
            if (!await TenantAdminGuard.CanAdministerAsync(guard, slug))
                return Results.Redirect("/studio");

            var read = FeatureBindSurface.FromForm(req, slug, vault);
            if (read.RefusalCode is not null)
                return Results.Redirect($"/studio/apps/{slug}/providers?ferr={read.RefusalCode}");

            var before = FeatureBindSurface.AuditLine(
                TenantFeatureService.FindEntry(await features.ReadAsync(slug), read.FeatureKey, read.ProviderSlug));
            var result = await features.BindProviderAsync(slug, read, auth.UserId?.ToString() ?? "",
                ct: req.HttpContext.RequestAborted);
            if (!result.Ok)
                return Results.Redirect($"/studio/apps/{slug}/providers?ferr={result.RefusalCode}");

            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "feature.bind", "feature_provider", read.FeatureKey, note: read.ProviderSlug,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before,
                after: FeatureBindSurface.AuditLine(result.Entry));

            return Results.Redirect($"/studio/apps/{slug}/providers?fbound={read.FeatureKey}");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/studio/apps/{slug}/features/revoke", async (
            string slug, HttpRequest req, StudioAuth auth,
            TenantAdminGuard guard, TenantFeatureService features,
            ProviderVault vault, AuditWriter audit) =>
        {
            if (!await TenantAdminGuard.CanAdministerAsync(guard, slug))
                return Results.Redirect("/studio");

            var featureKey = req.Form["feature"].ToString().Trim();
            var providerSlug = req.Form["provider"].ToString().Trim();
            var beforeEntry = TenantFeatureService.FindEntry(
                await features.ReadAsync(slug), featureKey, providerSlug);
            var before = FeatureBindSurface.AuditLine(beforeEntry);
            var revoked = await features.RevokeAsync(slug, featureKey, providerSlug,
                req.HttpContext.RequestAborted);
            if (revoked is null)
                return Results.Redirect($"/studio/apps/{slug}/providers?ferr=binding_not_found");

            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "feature.revoke", "feature_provider", featureKey, note: providerSlug,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before,
                after: FeatureBindSurface.AuditLine(revoked));

            return Results.Redirect($"/studio/apps/{slug}/providers?frevoked={featureKey}");
        }).RequireFormBody().DisableAntiforgery();

        return app;
    }
}
