using ACommerce.Templates.App.Hybrid.Core;
using ACommerce.Templates.Customer.Marketplace.Api;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ACommerce.Templates.Customer.Marketplace.Api;

public static class MobileStudioEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/mobile/app/config", (HttpRequest req, MobileStudioQueries queries) =>
            Results.Json(queries.PlatformAppConfig(StoreUrl.PlatformOrigin(req)), HybridAppConfigJson.Options));

        app.MapGet("/api/{slug}/app/config", async (
            string slug, HttpRequest req, MobileStudioQueries queries, CancellationToken ct) =>
        {
            var cfg = await queries.StoreAppConfigAsync(
                slug, StoreUrl.ViewOf(req.HttpContext), StoreUrl.PlatformOrigin(req), ct);
            return cfg is null
                ? Results.NotFound()
                : Results.Json(cfg, HybridAppConfigJson.Options);
        });

        app.MapPost("/api/mobile/auth/send", async (HttpContext http, MobileStudioService service, CancellationToken ct) =>
        {
            var body = await ApiBody.ReadAsync<MobileSendCodeRequest>(http);
            return (await service.SendCodeAsync(body, ct)).ToResult();
        });

        app.MapPost("/api/mobile/auth/verify", async (HttpContext http, MobileStudioService service, CancellationToken ct) =>
        {
            var body = await ApiBody.ReadAsync<MobileVerifyCodeRequest>(http);
            return (await service.VerifyCodeAsync(body, ct)).ToResult();
        });

        app.MapPost("/api/mobile/auth/password", async (HttpContext http, MobileStudioService service, CancellationToken ct) =>
        {
            var body = await ApiBody.ReadAsync<MobilePasswordLoginRequest>(http);
            return (await service.PasswordLoginAsync(body, Ip(http), ct)).ToResult();
        });

        app.MapGet("/api/mobile/auth/google/config", (StudioGoogleAuth google, PlayReviewOptions review) =>
            ApiOutcome.Ok(new
            {
                enabled = google.IsMobileConfigured,
                client_id = google.IsMobileConfigured ? google.ClientId : "",
                password_login = review.Enabled,
            }).ToResult());

        app.MapPost("/api/mobile/auth/google", async (HttpContext http, MobileStudioService service, CancellationToken ct) =>
        {
            var body = await ApiBody.ReadAsync<MobileGoogleRequest>(http);
            return (await service.GoogleAsync(body, ct)).ToResult();
        });

        app.MapPost("/api/mobile/consent/accept", async (HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var body = await ApiBody.ReadAsync<MobileConsentRequest>(http);
            if (body?.Accepted != true)
                return ApiOutcome.Error(ApiErrorCatalog.ValidationFailed, new { reason = "consent_required" }).ToResult();
            return (await service.AcceptConsentAsync(s, Ip(http), Ua(http), ct)).ToResult();
        });

        app.MapGet("/api/mobile/me", async (HttpContext http, MobileStudioAccess access, MobileStudioQueries queries, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var me = await queries.MeAsync(s.UserId, StoreUrl.ViewOf(http.Request.HttpContext), StoreUrl.PlatformOrigin(http.Request), ct);
            return (me is null ? ApiOutcome.Error(ApiErrorCatalog.AuthInvalid) : ApiOutcome.Ok(me)).ToResult();
        });

        app.MapGet("/api/mobile/plans", async (HttpContext http, MobileStudioAccess access, MobileStudioQueries queries) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, http.RequestAborted);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            return ApiOutcome.Ok(await queries.PlansAsync(http.RequestAborted)).ToResult();
        });

        app.MapGet("/api/mobile/stores", async (HttpContext http, MobileStudioAccess access, MobileStudioQueries queries, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var stores = await queries.StoresAsync(s.UserId, StoreUrl.ViewOf(http.Request.HttpContext), StoreUrl.PlatformOrigin(http.Request), ct);
            return ApiOutcome.Ok(new { stores }).ToResult();
        });

        app.MapGet("/api/mobile/stores/{slug}", async (string slug, HttpContext http, MobileStudioAccess access, MobileStudioQueries queries, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var store = await queries.StoreAsync(s.UserId, slug, StoreUrl.ViewOf(http.Request.HttpContext), StoreUrl.PlatformOrigin(http.Request), ct);
            return (store is null ? ApiOutcome.Error(ApiErrorCatalog.NotFound) : ApiOutcome.Ok(new { store })).ToResult();
        });

        app.MapPost("/api/mobile/stores/{slug}/settings", async (string slug, HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var body = await ApiBody.ReadAsync<MobileSettingsRequest>(http);
            return (await service.SaveSettingsAsync(s, slug, body, Ip(http), Ua(http), ct)).ToResult();
        });

        app.MapGet("/api/mobile/agent/session", async (HttpContext http, MobileStudioAccess access, MobileStudioQueries queries, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            return ApiOutcome.Ok(await queries.AgentSessionAsync(s.UserId, ct)).ToResult();
        });

        app.MapPost("/api/mobile/agent/send", async (HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var body = await ApiBody.ReadAsync<MobileAgentSendRequest>(http);
            return (await service.AgentAskAsync(s, body?.Message, ct)).ToResult();
        });

        app.MapPost("/api/mobile/agent/apply", async (HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var body = await ApiBody.ReadAsync<MobileAgentToolRequest>(http);
            return (await service.AgentApplyAsync(s, body?.ToolId, ct)).ToResult();
        });

        app.MapPost("/api/mobile/agent/reject", async (HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var body = await ApiBody.ReadAsync<MobileAgentToolRequest>(http);
            return (await service.AgentRejectAsync(s, body?.ToolId, ct)).ToResult();
        });

        app.MapPost("/api/mobile/agent/reset", async (HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            return (await service.AgentResetAsync(s, ct)).ToResult();
        });

        app.MapPost("/api/mobile/billing/play/verify", async (HttpContext http, MobileStudioAccess access, MobileStudioService service, CancellationToken ct) =>
        {
            var s = await MobileStudioAuth.RequireAsync(http, access, ct);
            if (s is null) return ApiOutcome.Error(ApiErrorCatalog.AuthMissing).ToResult();
            var body = await ApiBody.ReadAsync<MobilePlayVerifyRequest>(http);
            return (await service.VerifyPlayAsync(s, body, Ip(http), Ua(http), ct)).ToResult();
        });
    }

    private static string Ip(HttpContext http)
        => http.Connection.RemoteIpAddress?.ToString() ?? "";

    private static string Ua(HttpContext http)
        => http.Request.Headers.UserAgent.ToString();
}
