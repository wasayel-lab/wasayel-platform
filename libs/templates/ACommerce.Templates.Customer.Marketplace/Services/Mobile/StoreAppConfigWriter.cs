using Microsoft.AspNetCore.Http;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.App.Hybrid.Core;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

/// <summary>مُدخَلُ نَموذَجِ تَخصيصِ تَطبيقِ المَتجَر (تُقرَؤُه الصَفحَةُ
/// وتُحَوِّلُه إلى <see cref="StoreAppSettingsInput"/>).</summary>
public sealed record StoreAppSettingsInput(
    string? AppName,
    bool ExploreEnabled,
    bool AgentEnabled,
    bool NotificationsEnabled,
    bool ComplaintsEnabled,
    bool SettingsEnabled,
    string? HomeLayout,
    string? HeroHeadline,
    string? HeroSubheadline,
    string? PrimaryCta,
    string? SecondaryCta,
    string? AgentTitle,
    string? AgentSubtitle,
    string? AgentWelcome,
    string? AgentPlaceholder,
    string? AgentEndpoint,
    string? SupportUrl);

/// <summary>
/// كاتِبُ تَخصيصِ تَطبيقِ المَتجَر — يَأخُذ جَلسَةً ولا يَفتَحُها ولا
/// يُودِع. مُنفَصِلٌ عَن الـHTTP وَعَن التَوصيلِ لِيُقاسَ بِاختِبارٍ
/// مُباشِر ويُستَهلَكَ مِن نُقطَةٍ أُخرى لاحِقاً.
/// </summary>
public static class StoreAppConfigWriter
{
    public const string AuditAction = "tenant.app_config_save";

    public static StoreAppSettingsInput ReadForm(IFormCollection form)
    {
        static string? Text(IFormCollection f, string key, int max)
        {
            var value = HybridAppConfigNormalizer.Clean(f[key].ToString(), max);
            return value.Length == 0 ? null : value;
        }

        static bool Box(IFormCollection f, string key)
            => f[key].Any(v => string.Equals(v?.Trim(), "1", StringComparison.Ordinal));

        return new StoreAppSettingsInput(
            Text(form, "app_name", 80),
            Box(form, "explore_enabled"),
            Box(form, "agent_enabled"),
            Box(form, "notifications_enabled"),
            Box(form, "complaints_enabled"),
            Box(form, "settings_enabled"),
            Text(form, "home_layout", 20)?.ToLowerInvariant(),
            Text(form, "hero_headline", 140),
            Text(form, "hero_subheadline", 300),
            Text(form, "primary_cta", 48),
            Text(form, "secondary_cta", 48),
            Text(form, "agent_title", 80),
            Text(form, "agent_subtitle", 180),
            Text(form, "agent_welcome", 400),
            Text(form, "agent_placeholder", 120),
            Text(form, "agent_endpoint", 300),
            Text(form, "support_url", 300));
    }

    public static async Task<TenantConfigResult> SaveAsync(
        IDocumentSession session, string slug, StoreAppSettingsInput input,
        CancellationToken ct = default)
    {
        var tenant = await session.LoadAsync<Tenant>(slug, ct);
        if (tenant is null) return TenantConfigResult.TenantMissing;

        if (input.HomeLayout is not null && !HybridHomeLayouts.IsValid(input.HomeLayout))
            return TenantConfigResult.Reject(TenantConfigCodes.AppLayoutInvalid);

        if (input.AgentEndpoint is not null && !IsAllowedEndpoint(input.AgentEndpoint))
            return TenantConfigResult.Reject(TenantConfigCodes.AppLinkInvalid);

        if (input.SupportUrl is not null && !IsHttpUrl(input.SupportUrl))
            return TenantConfigResult.Reject(TenantConfigCodes.AppLinkInvalid);

        tenant.App = new StoreAppSettings
        {
            AppName = input.AppName,
            ExploreEnabled = input.ExploreEnabled,
            AgentEnabled = input.AgentEnabled,
            NotificationsEnabled = input.NotificationsEnabled,
            ComplaintsEnabled = input.ComplaintsEnabled,
            SettingsEnabled = input.SettingsEnabled,
            HomeLayout = input.HomeLayout,
            HeroHeadline = input.HeroHeadline,
            HeroSubheadline = input.HeroSubheadline,
            PrimaryCta = input.PrimaryCta,
            SecondaryCta = input.SecondaryCta,
            AgentTitle = input.AgentTitle,
            AgentSubtitle = input.AgentSubtitle,
            AgentWelcome = input.AgentWelcome,
            AgentPlaceholder = input.AgentPlaceholder,
            AgentEndpoint = input.AgentEndpoint,
            SupportUrl = input.SupportUrl,
        };
        session.Store(tenant);
        return TenantConfigResult.Saved;
    }

    public static bool IsAllowedEndpoint(string value)
    {
        var v = value.Trim();
        if (v.StartsWith('/') && !v.StartsWith("//", StringComparison.Ordinal) && !v.Contains('\\'))
            return true;
        return IsHttpUrl(v);
    }

    public static bool IsHttpUrl(string value)
        => Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
