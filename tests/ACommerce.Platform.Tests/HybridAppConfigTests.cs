using ACommerce.Kit.Tenants;
using ACommerce.Templates.App.Hybrid.Core;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace ACommerce.Platform.Tests;

public sealed class HybridAppConfigTests
{
    [Fact]
    public void Platform_defaults_are_agent_first_and_hide_explore()
    {
        var cfg = HybridAppConfigNormalizer.Normalize(HybridAppConfigDefaults.Platform());

        Assert.Equal(HybridAppModes.Platform, cfg.Mode);
        Assert.Equal("وسايل", cfg.AppName);
        Assert.Equal("و", cfg.LogoText);
        Assert.Equal("#198754", cfg.BrandColor);
        Assert.False(cfg.Features.ExploreEnabled);
        Assert.True(cfg.Features.AgentEnabled);
        Assert.Equal(HybridHomeLayouts.Agent, cfg.Home.Layout);
        Assert.Equal("https://wasayel.com/complaints", cfg.SupportUrl);
    }

    [Fact]
    public void Store_defaults_are_showcase_with_explore_enabled_and_agent_off()
    {
        var cfg = HybridAppConfigNormalizer.Normalize(HybridAppConfigDefaults.StoreMode());

        Assert.Equal(HybridAppModes.Store, cfg.Mode);
        Assert.True(cfg.Features.ExploreEnabled);
        Assert.False(cfg.Features.AgentEnabled);
        Assert.Equal(HybridHomeLayouts.Showcase, cfg.Home.Layout);
        Assert.Equal("https://wasayel.com/", cfg.WebUrl);
        Assert.Equal("https://wasayel.com/support", cfg.SupportUrl);
    }

    [Fact]
    public void Config_url_resolves_for_platform_store_and_relative_override()
    {
        var platform = new HybridBuildOptions { Mode = HybridAppModes.Platform, ApiBaseUrl = "https://wasayel.com/" };
        Assert.Equal("https://wasayel.com/api/mobile/app/config", platform.ResolveConfigUrl());

        var store = new HybridBuildOptions { Mode = HybridAppModes.Store, StoreSlug = "Ashare", ApiBaseUrl = "https://wasayel.com" };
        Assert.Equal("https://wasayel.com/api/ashare/app/config", store.ResolveConfigUrl());

        var missing = new HybridBuildOptions { Mode = HybridAppModes.Store, ApiBaseUrl = "https://wasayel.com" };
        Assert.Null(missing.ResolveConfigUrl());

        var relative = new HybridBuildOptions { Mode = HybridAppModes.Store, ConfigUrl = "/custom/config", ApiBaseUrl = "https://wasayel.com" };
        Assert.Equal("https://wasayel.com/custom/config", relative.ResolveConfigUrl());

        var absolute = new HybridBuildOptions { Mode = HybridAppModes.Store, ConfigUrl = "https://cdn.example.com/app.json", ApiBaseUrl = "https://wasayel.com" };
        Assert.Equal("https://cdn.example.com/app.json", absolute.ResolveConfigUrl());
    }

    [Fact]
    public void Normalizer_repairs_invalid_values_and_never_keeps_bad_layouts_or_colors()
    {
        var cfg = HybridAppConfigNormalizer.Normalize(new HybridAppConfig
        {
            Mode = "STORE",
            StoreSlug = " Demo ",
            AppName = "  متجر التجربة  ",
            BrandColor = "#abc",
            AccentColor = "red",
            BaseUrl = "javascript:alert(1)",
            WebUrl = "ftp://bad.example",
            Home = new HybridHomeConfig { Layout = "unknown-layout" },
            Agent = new HybridAgentConfig(),
        });

        Assert.Equal("store", cfg.Mode);
        Assert.Equal("demo", cfg.StoreSlug);
        Assert.Equal("متجر التجربة", cfg.AppName);
        Assert.Equal("#aabbcc", cfg.BrandColor);
        Assert.Equal("#E8833A", cfg.AccentColor);
        Assert.Equal("https://wasayel.com", cfg.BaseUrl);
        Assert.Equal("https://wasayel.com/demo/", cfg.WebUrl);
        Assert.Equal(HybridHomeLayouts.Showcase, cfg.Home.Layout);
        Assert.Equal("متجر التجربة", cfg.Home.Headline);
        Assert.Equal("اكتب رسالتك…", cfg.Agent.Placeholder);
        Assert.False(string.IsNullOrWhiteSpace(cfg.Agent.Welcome));
    }

    [Fact]
    public void Json_roundtrip_preserves_customization_and_invalid_json_falls_back()
    {
        var original = HybridAppConfigDefaults.StoreMode();
        original.StoreSlug = "demo";
        original.AppName = "متجر ديمو";
        original.Features.ExploreEnabled = false;
        original.Features.AgentEnabled = true;
        original.Home.Layout = HybridHomeLayouts.Agent;
        original.Home.Headline = "عنوان مخصص";
        original.Home.Subheadline = "وصف مخصص";
        original.Agent.Title = "وكيل ديمو";
        original.Agent.Endpoint = "https://wasayel.com/api/demo/agent";
        original.SupportUrl = "https://demo.wasayel.com/support";

        var json = HybridAppConfigJson.Serialize(original);
        var parsed = HybridAppConfigJson.Deserialize(json);

        Assert.Equal("demo", parsed.StoreSlug);
        Assert.Equal("متجر ديمو", parsed.AppName);
        Assert.False(parsed.Features.ExploreEnabled);
        Assert.True(parsed.Features.AgentEnabled);
        Assert.Equal(HybridHomeLayouts.Agent, parsed.Home.Layout);
        Assert.Equal("عنوان مخصص", parsed.Home.Headline);
        Assert.Equal("وكيل ديمو", parsed.Agent.Title);
        Assert.Equal(original.Agent.Endpoint, parsed.Agent.Endpoint);
        Assert.Equal(original.SupportUrl, parsed.SupportUrl);

        var fallback = HybridAppConfigJson.Deserialize("{not-json", original);
        Assert.Equal("متجر ديمو", fallback.AppName);
    }

    [Fact]
    public void Store_builder_maps_tenant_and_customization_into_a_hybrid_config()
    {
        var tenant = new Tenant
        {
            Id = "demo",
            Name = "متجر ديمو",
            TagLine = "كل ما تحتاجه في مكان واحد",
            BrandColor = "#7C3AED",
            City = "الرياض",
            App = new StoreAppSettings
            {
                AppName = "ديمو موبايل",
                ExploreEnabled = false,
                AgentEnabled = true,
                HomeLayout = HybridHomeLayouts.Catalog,
                HeroHeadline = "تسوّق الآن",
                HeroSubheadline = "أفضل العروض",
                PrimaryCta = "ابدأ التسوق",
                AgentTitle = "مساعد ديمو",
                AgentWelcome = "أهلاً بك في ديمو",
                AgentEndpoint = "/api/demo/agent/send",
                SupportUrl = "https://wasayel.com/support",
            },
        };
        var view = new HostView("wasayel.com", null, "https", null);

        var cfg = HybridAppConfigBuilder.ForStore(tenant, view, "https://wasayel.com");

        Assert.Equal(HybridAppModes.Store, cfg.Mode);
        Assert.Equal("demo", cfg.StoreSlug);
        Assert.Equal("ديمو موبايل", cfg.AppName);
        Assert.Equal("د", cfg.LogoText);
        Assert.Equal("#7c3aed", cfg.BrandColor);
        Assert.Equal("الرياض", cfg.City);
        Assert.Equal("https://demo.wasayel.com", cfg.WebUrl);
        Assert.Equal("https://wasayel.com/support", cfg.SupportUrl);
        Assert.False(cfg.Features.ExploreEnabled);
        Assert.True(cfg.Features.AgentEnabled);
        Assert.True(cfg.Features.NotificationsEnabled);
        Assert.Equal(HybridHomeLayouts.Catalog, cfg.Home.Layout);
        Assert.Equal("تسوّق الآن", cfg.Home.Headline);
        Assert.Equal("أفضل العروض", cfg.Home.Subheadline);
        Assert.Equal("ابدأ التسوق", cfg.Home.PrimaryCta);
        Assert.Equal("مساعد ديمو", cfg.Agent.Title);
        Assert.Equal("أهلاً بك في ديمو", cfg.Agent.Welcome);
        Assert.Equal("/api/demo/agent/send", cfg.Agent.Endpoint);
    }

    [Fact]
    public void Store_builder_defaults_use_tenant_identity_and_standard_support_link()
    {
        var tenant = new Tenant
        {
            Id = "demo",
            Name = "متجر ديمو",
            TagLine = "وصف المتجر",
            BrandColor = "#123456",
        };
        var view = new HostView("wasayel.com", null, "https", null);

        var cfg = HybridAppConfigBuilder.ForStore(tenant, view, "https://wasayel.com");

        Assert.Equal("متجر ديمو", cfg.AppName);
        Assert.Equal("م", cfg.LogoText);
        Assert.Equal("وصف المتجر", cfg.Tagline);
        Assert.Equal("https://demo.wasayel.com", cfg.WebUrl);
        Assert.Equal("https://demo.wasayel.com/support", cfg.SupportUrl);
        Assert.True(cfg.Features.ExploreEnabled);
        Assert.False(cfg.Features.AgentEnabled);
        Assert.Equal(HybridHomeLayouts.Showcase, cfg.Home.Layout);
        Assert.Equal("متجر ديمو", cfg.Home.Headline);
    }

    [Fact]
    public void Platform_builder_uses_requested_origin_for_links()
    {
        var cfg = HybridAppConfigBuilder.ForPlatform("https://staging.wasayel.com/");

        Assert.Equal("https://staging.wasayel.com", cfg.BaseUrl);
        Assert.Equal("https://staging.wasayel.com", cfg.WebUrl);
        Assert.Equal("https://staging.wasayel.com/complaints", cfg.SupportUrl);
        Assert.True(cfg.Features.AgentEnabled);
        Assert.False(cfg.Features.ExploreEnabled);
    }

    [Fact]
    public void Studio_form_reader_parses_checkboxes_and_validates_links()
    {
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["app_name"] = " تطبيق ديمو ",
            ["agent_enabled"] = "1",
            ["home_layout"] = "CATALOG",
            ["hero_headline"] = "عنوان",
            ["support_url"] = "https://wasayel.com/support",
        });

        var input = StoreAppConfigWriter.ReadForm(form);

        Assert.Equal("تطبيق ديمو", input.AppName);
        Assert.True(input.AgentEnabled);
        Assert.False(input.ExploreEnabled);
        Assert.False(input.NotificationsEnabled);
        Assert.Equal("catalog", input.HomeLayout);
        Assert.Equal("عنوان", input.HeroHeadline);
        Assert.True(StoreAppConfigWriter.IsAllowedEndpoint("/api/demo/agent/send"));
        Assert.False(StoreAppConfigWriter.IsAllowedEndpoint("//evil.example/x"));
        Assert.False(StoreAppConfigWriter.IsAllowedEndpoint("javascript:alert(1)"));
        Assert.True(StoreAppConfigWriter.IsHttpUrl("https://wasayel.com/support"));
        Assert.False(StoreAppConfigWriter.IsHttpUrl("ftp://wasayel.com/support"));
    }
}
