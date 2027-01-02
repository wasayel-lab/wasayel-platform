using ACommerce.Kit.Tenants;
using ACommerce.Templates.App.Hybrid.Core;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

/// <summary>
/// يَبني إعدادَ تَطبيقِ الجَوّالِ المُرَكَّبِ مِن سِجِلِّ المَتجَرِ
/// (‏Tenant + StoreAppSettings) أَو مِن افتِراضيّ المَنَصَّة. القاعِدَةُ
/// نَقيَّةٌ: لا HTTP ولا مَخزَن — فَتُقاسُ بِاختِبارٍ مُباشِر،
/// وتَستَعمِلُها نُقطَةُ الإعدادِ وصَفحَةُ الاستوديو مَعاً.
/// </summary>
public static class HybridAppConfigBuilder
{
    private const string FallbackOrigin = "https://wasayel.com";

    public static HybridAppConfig ForPlatform(string? origin = null)
    {
        var cfg = HybridAppConfigDefaults.Platform();
        var resolved = NormalizeOrigin(origin) ?? FallbackOrigin;
        cfg.BaseUrl = resolved;
        cfg.WebUrl = resolved + "/";
        cfg.SupportUrl = resolved + "/complaints";
        return HybridAppConfigNormalizer.Normalize(cfg);
    }

    public static HybridAppConfig ForStore(Tenant tenant, HostView view, string? origin = null)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var fallback = HybridAppConfigDefaults.StoreMode();
        var app = tenant.App;
        var resolvedOrigin = NormalizeOrigin(origin) ?? fallback.BaseUrl;

        var cfg = new HybridAppConfig
        {
            SchemaVersion = 1,
            Mode = HybridAppModes.Store,
            StoreSlug = tenant.Slug,
            AppName = !string.IsNullOrWhiteSpace(app?.AppName) ? app!.AppName! : tenant.Name,
            Tagline = !string.IsNullOrWhiteSpace(tenant.TagLine) ? tenant.TagLine : fallback.Tagline,
            BrandColor = string.IsNullOrWhiteSpace(tenant.BrandColor) ? fallback.BrandColor : tenant.BrandColor,
            AccentColor = fallback.AccentColor,
            City = tenant.City,
            BaseUrl = resolvedOrigin,
            WebUrl = StoreWebUrl(tenant, view, resolvedOrigin),
            SupportUrl = app?.SupportUrl ?? "",
            Features = new HybridFeatures
            {
                ExploreEnabled = app?.ExploreEnabled ?? fallback.Features.ExploreEnabled,
                AgentEnabled = app?.AgentEnabled ?? fallback.Features.AgentEnabled,
                NotificationsEnabled = app?.NotificationsEnabled ?? fallback.Features.NotificationsEnabled,
                ComplaintsEnabled = app?.ComplaintsEnabled ?? fallback.Features.ComplaintsEnabled,
                SettingsEnabled = app?.SettingsEnabled ?? fallback.Features.SettingsEnabled,
            },
            Home = new HybridHomeConfig
            {
                Layout = app?.HomeLayout ?? fallback.Home.Layout,
                Headline = app?.HeroHeadline ?? "",
                Subheadline = app?.HeroSubheadline ?? "",
                PrimaryCta = app?.PrimaryCta ?? fallback.Home.PrimaryCta,
                SecondaryCta = app?.SecondaryCta ?? fallback.Home.SecondaryCta,
            },
            Agent = new HybridAgentConfig
            {
                Title = app?.AgentTitle ?? fallback.Agent.Title,
                Subtitle = app?.AgentSubtitle ?? fallback.Agent.Subtitle,
                Welcome = app?.AgentWelcome ?? fallback.Agent.Welcome,
                Placeholder = app?.AgentPlaceholder ?? fallback.Agent.Placeholder,
                Endpoint = app?.AgentEndpoint ?? "",
            },
        };

        return HybridAppConfigNormalizer.Normalize(cfg);
    }

    private static string StoreWebUrl(Tenant tenant, HostView view, string origin)
    {
        var domain = tenant.CustomDomain?.Trim().TrimEnd('/');
        if (!string.IsNullOrEmpty(domain)
            && Uri.TryCreate("https://" + domain, UriKind.Absolute, out var custom)
            && custom.Host.Equals(domain, StringComparison.OrdinalIgnoreCase))
            return "https://" + domain + "/";

        var open = StoreUrl.Open(view, tenant.Slug);
        if (open.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || open.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return open;
        return origin.TrimEnd('/') + "/" + open.TrimStart('/');
    }

    private static string? NormalizeOrigin(string? origin)
        => HybridAppConfigNormalizer.TrimUrl(origin, "");
}
