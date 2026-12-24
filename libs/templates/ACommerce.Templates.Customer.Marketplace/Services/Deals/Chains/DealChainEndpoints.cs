using ACommerce.Kit.Auth.Server;
using ACommerce.Templates.Customer.Marketplace.Gates;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Audit;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public static class DealChainEndpoints
{
    public static IEndpointRouteBuilder MapDealChainEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/studio/apps/{slug}/deals/chain/save", async (
            string slug, HttpRequest req, StudioAuth auth, TenantAdminGuard guard,
            DealChainConfigService chains, AuditWriter audit) =>
        {
            if (!await TenantAdminGuard.CanAdministerAsync(guard, slug))
                return Results.Redirect("/studio");

            var stages = Enum.GetNames<DealStage>()
                .Where(name => req.Form.ContainsKey("stage_" + name)).ToList();
            var actors = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in stages)
            {
                var actor = req.Form["actor_" + name].ToString().Trim();
                if (actor.Length > 0) actors[name] = actor;
            }

            var extras = new List<DealChainExtraParty>();
            for (var i = 1; i <= 3; i++)
            {
                var key = req.Form[$"party_key_{i}"].ToString().Trim();
                if (key.Length == 0) continue;
                extras.Add(new(key,
                    req.Form[$"party_label_ar_{i}"].ToString().Trim(),
                    req.Form[$"party_label_en_{i}"].ToString().Trim()));
            }

            var shipping = req.Form["shipping_provider"].ToString().Trim();
            var request = new DealChainSaveRequest(
                req.Form["pattern"].ToString().Trim(),
                req.Form["preview_label_ar"].ToString().Trim(),
                req.Form["preview_label_en"].ToString().Trim(),
                stages, actors, extras, shipping.Length > 0 ? shipping : null);

            var before = DealChainConfigService.AuditLine(
                await chains.ReadDocumentAsync(slug, req.HttpContext.RequestAborted));
            var result = await chains.SaveAsync(
                slug, request, auth.UserId?.ToString() ?? "",
                req.HttpContext.RequestAborted);
            if (!result.Ok)
                return Results.Redirect(
                    $"/studio/apps/{slug}/deals/chain?err={result.RefusalCode}");

            await audit.WriteAsync(slug, auth.UserId, "مالِك التَّطبيق",
                "deal_chain.save", "deal_chain", request.Pattern,
                ip: req.HttpContext.Connection.RemoteIpAddress?.ToString(),
                before: before,
                after: DealChainConfigService.AuditLine(
                    await chains.ReadDocumentAsync(slug, req.HttpContext.RequestAborted)));

            return Results.Redirect($"/studio/apps/{slug}/deals/chain?saved=1");
        }).RequireFormBody().DisableAntiforgery();

        app.MapPost("/{slug}/preview/{id:guid}/start", async (
            string slug, Guid id, HttpRequest req, AccountQueries actorNames,
            DealChainStartService starter) =>
        {
            var parsed = AuthHandlers.ParseToken(AuthSession.ResolveToken(req, slug));
            if (parsed is null || parsed.Value.TenantSlug != slug)
                return Results.Redirect(MarketplaceTemplateExtensions.Link(
                    req, slug, $"login?returnUrl=/{slug}/preview/{id}"));

            var userId = parsed.Value.UserId;
            var userName = await actorNames.ActorNameAsync(slug, userId) ?? "عَميل";
            var deal = await starter.StartFromPreviewAsync(
                slug, id, userId, userName, req.HttpContext.RequestAborted);
            if (deal is null)
                return Results.Redirect(MarketplaceTemplateExtensions.Link(
                    req, slug, $"preview/{id}?err=start_refused"));

            return Results.Redirect(MarketplaceTemplateExtensions.Link(
                req, slug, $"deals/{deal.Id}"));
        }).RequireFormBody().DisableAntiforgery().RequireStoreWritable();

        return app;
    }
}
