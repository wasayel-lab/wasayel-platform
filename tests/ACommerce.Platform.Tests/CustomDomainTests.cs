using System.Net;
using System.Text;
using ACommerce.Kit.Domains.Cloudflare;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.MultiTenancy;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;
using Marten;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ACommerce.Platform.Tests;

public class CustomDomainTests
{
    [Fact]
    public void Policy_normalises_and_refuses_hosts_outside_a_registrable_domain()
    {
        Assert.True(CustomDomainPolicy.TryNormalize("  Shop.Example.COM. ", out var normalized));
        Assert.Equal("shop.example.com", normalized);

        Assert.False(CustomDomainPolicy.TryNormalize("", out _));
        Assert.False(CustomDomainPolicy.TryNormalize("http://shop.example.com", out _));
        Assert.False(CustomDomainPolicy.TryNormalize("shop.example.com/path", out _));
        Assert.False(CustomDomainPolicy.TryNormalize("bad_label.example.com", out _));
        Assert.False(CustomDomainPolicy.TryNormalize("localhost", out _));

        Assert.Equal(CustomDomainCheck.Empty, CustomDomainPolicy.Check("  ", "wasayel.com", out _));
        Assert.Equal(CustomDomainCheck.Invalid, CustomDomainPolicy.Check("not a domain", "wasayel.com", out _));
        Assert.Equal(CustomDomainCheck.Managed, CustomDomainPolicy.Check("shop.wasayel.com", "wasayel.com", out _));
        Assert.Equal(CustomDomainCheck.Managed, CustomDomainPolicy.Check("sub.ashare.fly.dev", "wasayel.com", out _));
        Assert.Equal(CustomDomainCheck.Ok, CustomDomainPolicy.Check("Shop.Example.com", "wasayel.com", out var ok));
        Assert.Equal("shop.example.com", ok);
    }

    [Fact]
    public void Active_custom_domain_answer_rewrites_store_paths_and_sends_platform_areas_to_the_apex()
    {
        var root = TenantResolverMiddleware.AnswerCustomDomainHost(
            "ashare", "shop.example.com", "wasayel.com", "GET", "/", "", "https");
        Assert.Equal(StoreHostVerdict.Rewrite, root.Verdict);
        Assert.Equal("ashare", root.Slug);
        Assert.Equal("/ashare", root.Path);

        var storePage = TenantResolverMiddleware.AnswerCustomDomainHost(
            "ashare", "shop.example.com", "wasayel.com", "GET", "/me/listings", "?page=2", "https");
        Assert.Equal(StoreHostVerdict.Rewrite, storePage.Verdict);
        Assert.Equal("/ashare/me/listings", storePage.Path);

        var platform = TenantResolverMiddleware.AnswerCustomDomainHost(
            "ashare", "shop.example.com", "wasayel.com", "GET", "/studio/apps", "?x=1", "https");
        Assert.Equal(StoreHostVerdict.Redirect, platform.Verdict);
        Assert.Equal("https://wasayel.com/studio/apps?x=1", platform.Location);

        var noApex = TenantResolverMiddleware.AnswerCustomDomainHost(
            "ashare", "shop.example.com", null, "GET", "/studio/apps", "", "https");
        Assert.Equal(StoreHostVerdict.NotFound, noApex.Verdict);

        var noSlug = TenantResolverMiddleware.AnswerCustomDomainHost(
            "", "shop.example.com", "wasayel.com", "GET", "/", "", "https");
        Assert.Equal(StoreHostVerdict.NotFound, noSlug.Verdict);
    }

    [Fact]
    public async Task Middleware_serves_only_active_custom_domain_bindings()
    {
        var active = new DocWorld().Put(new CustomDomainBinding
        {
            Id = "shop.example.com",
            TenantSlug = "ashare",
            Status = CustomDomainStatuses.Active,
        });

        var activeNext = "";
        var activeCtx = new DefaultHttpContext();
        activeCtx.Request.Scheme = "https";
        activeCtx.Request.Host = new HostString("shop.example.com");
        activeCtx.Request.Path = "/me/listings";
        var activeMiddleware = Middleware(active, async ctx => activeNext = ctx.Request.Path.Value ?? "");
        await activeMiddleware.InvokeAsync(activeCtx);
        Assert.Equal("/ashare/me/listings", activeNext);
        Assert.Equal("ashare", activeCtx.Items[SubdomainTenantPathMiddleware.HostSlugItem]);
        Assert.Equal("/me/listings", activeCtx.Items[SubdomainTenantPathMiddleware.OriginalPathItem]);
        Assert.Equal(StatusCodes.Status200OK, activeCtx.Response.StatusCode);

        foreach (var status in new[] { CustomDomainStatuses.Pending, CustomDomainStatuses.Deactivated })
        {
            var world = new DocWorld().Put(new CustomDomainBinding
            {
                Id = "shop.example.com",
                TenantSlug = "ashare",
                Status = status,
            });
            var called = false;
            var ctx = new DefaultHttpContext();
            ctx.Request.Scheme = "https";
            ctx.Request.Host = new HostString("shop.example.com");
            ctx.Request.Path = "/";
            var middleware = Middleware(world, _ => { called = true; return Task.CompletedTask; });
            await middleware.InvokeAsync(ctx);
            Assert.False(called);
            Assert.Equal(StatusCodes.Status404NotFound, ctx.Response.StatusCode);
        }
    }

    [Fact]
    public async Task Save_refresh_and_remove_drive_cloudflare_and_persist_the_binding()
    {
        var world = new DocWorld().Put(new Tenant { Id = "ashare", Name = "متجر" });
        var handler = new FakeCloudflare((request, _) => request.Method switch
        {
            var m when m == HttpMethod.Post => Json(HttpStatusCode.OK, """
                {"success":true,"result":{"id":"cf-1","hostname":"shop.example.com","status":"pending",
                "ssl":{"status":"pending_validation","validation_records":[
                  {"txt_name":"_cf-validation.shop.example.com","txt_value":"token-123"}]},
                "ownership_verification":{"type":"txt","name":"_cf-ownership.shop.example.com","value":"own-456"}}}
                """),
            var m when m == HttpMethod.Get => Json(HttpStatusCode.OK, """
                {"success":true,"result":{"id":"cf-1","hostname":"shop.example.com","status":"active",
                "ssl":{"status":"active"}}}
                """),
            var m when m == HttpMethod.Delete => Json(HttpStatusCode.OK, """{"success":true,"result":{"id":"cf-1"}}"""),
            _ => Json(HttpStatusCode.BadRequest, """{"success":false,"errors":[{"code":9999,"message":"unexpected"}]}"""),
        });
        var gateway = Gateway(handler);

        var saved = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", "Shop.Example.com"), gateway, "wasayel.com");
        Assert.True(saved.Ok);
        Assert.Single(handler.Calls);
        Assert.Equal("POST", handler.Calls[0].Method);
        Assert.StartsWith("https://api.cloudflare.com/client/v4/zones/zone-1/custom_hostnames", handler.Calls[0].Url);
        Assert.Equal("Bearer test-token", handler.Calls[0].Auth);
        Assert.Contains("\"hostname\":\"shop.example.com\"", handler.Calls[0].Body);
        Assert.Contains("\"method\":\"http\"", handler.Calls[0].Body);
        Assert.Contains("\"type\":\"dv\"", handler.Calls[0].Body);
        Assert.Contains("\"min_tls_version\":\"1.2\"", handler.Calls[0].Body);

        var tenant = world.Read<Tenant>("ashare")!;
        Assert.Equal("shop.example.com", tenant.CustomDomain);
        var binding = world.Read<CustomDomainBinding>("shop.example.com")!;
        Assert.Equal("ashare", binding.TenantSlug);
        Assert.Equal(CustomDomainStatuses.Pending, binding.Status);
        Assert.Equal("cf-1", binding.ProviderHostnameId);
        Assert.Equal("pending_validation", binding.SslStatus);
        var record = Assert.Single(binding.DnsRecords);
        Assert.Equal("_cf-validation.shop.example.com", record.Name);
        Assert.Equal("token-123", record.Value);
        Assert.Equal("_cf-ownership.shop.example.com", binding.OwnershipName);
        Assert.Equal("own-456", binding.OwnershipValue);

        var refreshed = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("refresh", ""), gateway, "wasayel.com");
        Assert.True(refreshed.Ok);
        Assert.Equal(2, handler.Calls.Count);
        Assert.Equal("GET", handler.Calls[1].Method);
        Assert.EndsWith("?hostname=shop.example.com", handler.Calls[1].Url);
        Assert.Equal(CustomDomainStatuses.Active, binding.Status);
        Assert.Equal("active", binding.SslStatus);

        var removed = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("remove", ""), gateway, "wasayel.com");
        Assert.True(removed.Ok);
        Assert.Equal(3, handler.Calls.Count);
        Assert.Equal("DELETE", handler.Calls[2].Method);
        Assert.EndsWith("/custom_hostnames/cf-1", handler.Calls[2].Url);
        Assert.Equal(CustomDomainStatuses.Deactivated, binding.Status);
        Assert.Null(tenant.CustomDomain);
    }

    [Fact]
    public async Task Save_existing_owned_binding_refreshes_instead_of_creating_a_duplicate()
    {
        var binding = new CustomDomainBinding
        {
            Id = "shop.example.com",
            TenantSlug = "ashare",
            Status = CustomDomainStatuses.Pending,
            ProviderHostnameId = "cf-1",
        };
        var world = new DocWorld()
            .Put(new Tenant { Id = "ashare", Name = "متجر", CustomDomain = "shop.example.com" })
            .Put(binding);
        var handler = new FakeCloudflare((request, _) => request.Method == HttpMethod.Get
            ? Json(HttpStatusCode.OK, """
                {"success":true,"result":{"id":"cf-1","hostname":"shop.example.com","status":"active",
                "ssl":{"status":"active"}}}
                """)
            : Json(HttpStatusCode.OK, """{"success":true,"result":{}}"""));
        var gateway = Gateway(handler);

        var result = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", "shop.example.com"), gateway, "wasayel.com");

        Assert.True(result.Ok);
        Assert.Single(handler.Calls);
        Assert.Equal("GET", handler.Calls[0].Method);
        Assert.EndsWith("?hostname=shop.example.com", handler.Calls[0].Url);
        Assert.Equal(CustomDomainStatuses.Active, binding.Status);
    }

    [Fact]
    public async Task Gateway_surfaces_unreadable_cloudflare_responses_without_throwing()
    {
        var handler = new FakeCloudflare((_, _) => new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent("<html>bad gateway</html>", Encoding.UTF8, "text/html"),
        });
        var gateway = Gateway(handler);

        var result = await gateway.CreateAsync("ashare", "shop.example.com");

        Assert.False(result.Ok);
        Assert.Equal(502, result.StatusCode);
        Assert.Contains("unreadable", result.Error);
    }

    [Fact]
    public async Task Save_refuses_invalid_managed_taken_and_unconfigured_domains_without_calling_cloudflare()
    {
        var world = new DocWorld()
            .Put(new Tenant { Id = "ashare", Name = "متجر" })
            .Put(new CustomDomainBinding
            {
                Id = "taken.example.com",
                TenantSlug = "other",
                Status = CustomDomainStatuses.Active,
            });
        var handler = new FakeCloudflare((_, _) => Json(HttpStatusCode.OK, """{"success":true,"result":{}}"""));
        var gateway = Gateway(handler);

        var empty = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", " "), gateway, "wasayel.com");
        Assert.Equal(TenantConfigCodes.Empty, empty.Code);

        var invalid = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", "not a domain"), gateway, "wasayel.com");
        Assert.Equal(TenantConfigCodes.DomainInvalid, invalid.Code);

        var managed = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", "shop.wasayel.com"), gateway, "wasayel.com");
        Assert.Equal(TenantConfigCodes.DomainManaged, managed.Code);

        var taken = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", "taken.example.com"), gateway, "wasayel.com");
        Assert.Equal(TenantConfigCodes.DomainTaken, taken.Code);

        var unconfigured = new CloudflareDomainsGateway(new CloudflareOptions(), null);
        var unavailable = await CustomDomainSaveService.SaveAsync(
            world.Session, "ashare", new CustomDomainSaveRequest("save", "shop.example.com"), unconfigured, "wasayel.com");
        Assert.Equal(TenantConfigCodes.DomainUnavailable, unavailable.Code);

        Assert.Empty(handler.Calls);
        Assert.Null(world.Read<Tenant>("ashare")!.CustomDomain);
        Assert.Null(world.Read<CustomDomainBinding>("shop.example.com"));
    }

    [Fact]
    public async Task Gateway_sets_fallback_origin_before_creating_a_custom_hostname()
    {
        var handler = new FakeCloudflare((request, _) => request.Method == HttpMethod.Put
            ? Json(HttpStatusCode.OK, """{"success":true,"result":{}}""")
            : Json(HttpStatusCode.OK, """
                {"success":true,"result":{"id":"cf-2","hostname":"shop.example.com","status":"pending",
                "ssl":{"status":"pending_validation","validation_records":[]}}}
                """));
        var gateway = Gateway(handler, "fallback.wasayel.com");

        var result = await gateway.CreateAsync("ashare", "shop.example.com");

        Assert.True(result.Ok);
        Assert.Equal(2, handler.Calls.Count);
        Assert.Equal("PUT", handler.Calls[0].Method);
        Assert.EndsWith("/zones/zone-1/custom_hostnames/fallback_origin", handler.Calls[0].Url);
        Assert.Contains("\"origin\":\"fallback.wasayel.com\"", handler.Calls[0].Body);
        Assert.Equal("POST", handler.Calls[1].Method);
        Assert.EndsWith("/zones/zone-1/custom_hostnames", handler.Calls[1].Url);
        Assert.Contains("\"custom_origin_server\":\"fallback.wasayel.com\"", handler.Calls[1].Body);
    }

    [Fact]
    public void Role_host_url_builds_first_level_role_hosts_and_refuses_bad_input()
    {
        var view = new HostView("wasayel.com", null, "https", "");
        Assert.Equal("https://ashare-vendor.wasayel.com/",
            StoreUrl.RoleHostUrl(view, "ashare", "vendor"));
        Assert.Equal("https://ashare-vendor.wasayel.com/me/listings",
            StoreUrl.RoleHostUrl(view, "ashare", "vendor", "me/listings"));
        Assert.Equal("http://ashare-rider.wasayel.com/",
            StoreUrl.RoleHostUrl(new HostView("wasayel.com", null, "http", ""), "ashare", "rider"));

        Assert.Equal("", StoreUrl.RoleHostUrl(view, "ashare", "unknown"));
        Assert.Equal("", StoreUrl.RoleHostUrl(view, "ashare", null));
        Assert.Equal("", StoreUrl.RoleHostUrl(view, "bad_host", "vendor"));
        Assert.Equal("", StoreUrl.RoleHostUrl(new HostView(null, null, "https", ""), "ashare", "vendor"));
    }

    private static SubdomainTenantPathMiddleware Middleware(DocWorld world, RequestDelegate next)
    {
        var services = new ServiceCollection()
            .AddSingleton<IDocumentStore>(world.Store)
            .BuildServiceProvider();
        return new SubdomainTenantPathMiddleware(
            next, new SubdomainTenancyOptions { BaseDomain = "wasayel.com" }, services);
    }

    private static CloudflareDomainsGateway Gateway(FakeCloudflare handler, string fallbackOrigin = "")
    {
        var options = new CloudflareOptions
        {
            ApiToken = "test-token",
            ZoneId = "zone-1",
            FallbackOrigin = fallbackOrigin,
        };
        var provider = new CloudflareDomainsProvider(
            Microsoft.Extensions.Options.Options.Create(options),
            new ProviderHttp<CloudflareDomainsProvider>(new HttpClient(handler), ProviderCalls.Unrecorded));
        return new CloudflareDomainsGateway(options, provider);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeCloudflare(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Method, string Url, string Auth, string Body)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method.Method, request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString() ?? "", body));
            return answer(request, body);
        }
    }
}
