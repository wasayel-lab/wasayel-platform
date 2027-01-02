using ACommerce.Kit.Tenants;
using ACommerce.Templates.App.Hybrid.Core;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed class MobileStudioQueries
{
    private readonly TenantDirectory _tenants;
    private readonly StudioQueries _studio;
    private readonly StudioTierService _tiers;
    private readonly AgentService Agent;
    private readonly StudioAgentSwitch _switch;
    private readonly GooglePlayBillingOptions _play;

    public MobileStudioQueries(
        TenantDirectory tenants,
        StudioQueries studio,
        StudioTierService tiers,
        AgentService agent,
        StudioAgentSwitch agentSwitch,
        GooglePlayBillingOptions play)
    {
        _tenants = tenants;
        _studio = studio;
        _tiers = tiers;
        Agent = agent;
        _switch = agentSwitch;
        _play = play;
    }

    public async Task<object?> MeAsync(
        Guid userId, HostView view, string origin, CancellationToken ct = default)
    {
        var user = await _studio.LoadUserAsync(userId, ct);
        if (user is null) return null;
        var (loaded, limits) = await _tiers.ReadWithLimitsAsync(userId, ct);
        user = loaded;
        var stores = await _tenants.ListOwnedByAsync(userId, ct);
        var now = DateTime.UtcNow;
        var effective = TierCatalog.For(StudioPlayEntitlement.EffectiveTier(user, now));
        var onTrial = StudioTrialPolicy.InTrial(user, now)
            && !StudioPlayEntitlement.HasActivePlay(user, now);
        var trialEndsAt = StudioTrialPolicy.TrialEndsAt(user);
        var trialDaysLeft = onTrial && trialEndsAt is DateTime trialEnd
            ? Math.Max(0, (int)Math.Ceiling((trialEnd - now).TotalDays))
            : 0;
        var consented = await _studio.HasConsentedAsync(userId, ConsentPolicy.CurrentVersion, ct);
        var agentReason = AgentReason();
        return new
        {
            user_id = user.Id,
            play_account_id = user.Id.ToString("N"),
            full_name = user.FullName,
            picture_url = user.PictureUrl,
            email = user.Email,
            phone = user.Phone,
            tier = effective.Tier,
            tier_base = user.Tier,
            plan_label = onTrial ? "الباقة التجريبية المجانية" : effective.LabelAr,
            price_sar = onTrial ? 0m : effective.MonthlyPriceSar,
            in_trial = onTrial,
            trial_ends_at = trialEndsAt,
            trial_days_left = trialDaysLeft,
            period_start = user.PeriodStart,
            analyses_used = user.AnalysesUsed,
            refines_used = user.RefinesUsed,
            stores_used = stores.Count,
            stores_limit = limits.StoresMax,
            limits = new
            {
                analyses_per_month = effective.AnalysesPerMonth,
                refines_per_month = effective.RefinesPerMonth,
                stores_max = limits.StoresMax,
                allow_export = effective.AllowExport,
            },
            consented,
            agent_available = agentReason is null,
            agent_reason = agentReason,
            play = new
            {
                active = StudioPlayEntitlement.HasActivePlay(user, now),
                tier = user.PlayTier,
                expires_at = user.PlayTierExpiresAtUtc,
                product_id = user.PlayProductId,
                ready = _play.IsConfigured,
            },
            stores = stores.Select(s => MapStore(s, view, origin)).ToArray(),
        };
    }

    public HybridAppConfig PlatformAppConfig(string origin)
        => HybridAppConfigBuilder.ForPlatform(origin);

    public async Task<HybridAppConfig?> StoreAppConfigAsync(
        string slug, HostView view, string origin, CancellationToken ct = default)
    {
        var tenant = await _tenants.FindAsync(slug, ct);
        if (tenant is null || tenant.IsSuspended) return null;
        return HybridAppConfigBuilder.ForStore(tenant, view, origin);
    }

    public Task<object> PlansAsync(CancellationToken ct = default)
    {
        var plans = TierCatalog.All.Values
            .OrderBy(p => p.MonthlyPriceSar)
            .Select(p =>
            {
                var product = _play.ProductForTier(p.Tier);
                return new
                {
                    tier = p.Tier,
                    label_ar = p.LabelAr,
                    price_sar = p.MonthlyPriceSar,
                    analyses_per_month = p.AnalysesPerMonth,
                    refines_per_month = p.RefinesPerMonth,
                    stores_max = p.StoresMax,
                    allow_export = p.AllowExport,
                    product_id = product,
                    purchase_channel = product is null ? "free" : "google_play",
                    ready = product is null || _play.IsConfigured,
                };
            })
            .ToArray();
        return Task.FromResult<object>(new
        {
            package_name = _play.PackageName,
            billing_ready = _play.IsConfigured,
            plans,
        });
    }

    public async Task<object> StoresAsync(
        Guid userId, HostView view, string origin, CancellationToken ct = default)
    {
        var stores = await _tenants.ListOwnedByAsync(userId, ct);
        return stores.Select(s => MapStore(s, view, origin)).ToArray();
    }

    public async Task<object?> StoreAsync(
        Guid userId, string slug, HostView view, string origin, CancellationToken ct = default)
    {
        var tenant = await _tenants.FindAsync(slug, ct);
        if (tenant is null || tenant.OwnerUserId != userId) return null;
        return MapStore(tenant, view, origin);
    }

    public async Task<object> AgentSessionAsync(Guid userId, CancellationToken ct = default)
    {
        var scope = "studio-" + userId.ToString("N");
        var session = AgentService.ForMobileClient(await Agent.LoadSessionAsync(scope, ct));
        var reason = AgentReason();
        return new
        {
            available = reason is null,
            reason,
            session,
        };
    }

    public string? AgentReason()
    {
        if (!_switch.Enabled) return "agent_disabled";
        var studioSignedIn = true;
        if (!StudioAgentDoor.Opens(Agent.IsConfigured, studioSignedIn))
            return "agent_not_configured";
        return null;
    }

    public static string PreviewUrl(Tenant tenant, HostView view, string origin)
    {
        var url = StoreUrl.Open(view, tenant.Id);
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return url;
        return origin.TrimEnd('/') + "/" + url.TrimStart('/');
    }

    private static object MapStore(Tenant t, HostView view, string origin) => new
    {
        slug = t.Id,
        name = t.Name,
        tag_line = t.TagLine,
        city = t.City,
        brand_color = t.BrandColor,
        auth_channel = t.AuthChannel,
        cart_mode = t.CartMode,
        custom_domain = t.CustomDomain,
        is_suspended = t.IsSuspended,
        created_at = t.CreatedAt,
        preview_url = PreviewUrl(t, view, origin),
    };
}
