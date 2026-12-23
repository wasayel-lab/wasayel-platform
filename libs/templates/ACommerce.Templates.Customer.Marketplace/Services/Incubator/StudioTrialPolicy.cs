using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public static class StudioTrialPolicy
{
    public const int TrialDays = 3;
    public const int MaxApps = 2;
    public const int MaxRoles = 5;
    public const string TrialSetBy = "studio-trial";
    public const string TrialPlanId = "manual";

    public static bool HasTrial(StudioUser? user)
        => user?.TrialEndsAtUtc is not null;

    public static void StartTrial(StudioUser user, DateTime nowUtc)
    {
        user.TrialStartedAtUtc = nowUtc;
        user.TrialEndsAtUtc = nowUtc.AddDays(TrialDays);
    }

    public static bool InTrial(StudioUser? user, DateTime nowUtc)
        => user?.TrialEndsAtUtc is DateTime end && nowUtc <= end;

    public static bool PlanReplacesTrial(StudioUser user, TenantPlan? plan)
    {
        if (plan is null) return false;
        if (!string.Equals(plan.SetBy, TrialSetBy, StringComparison.Ordinal)) return true;
        return user.TrialEndsAtUtc is DateTime trialEnd
            && plan.ExpiresAt > trialEnd.AddSeconds(1);
    }

    public static TenantPlan TrialPlanFor(string slug, StudioUser user, DateTime nowUtc)
    {
        var start = user.TrialStartedAtUtc ?? nowUtc;
        var end = user.TrialEndsAtUtc ?? start.AddDays(TrialDays);
        if (end <= start) end = start.AddDays(TrialDays);
        return new TenantPlan
        {
            Id = slug,
            PlanId = TrialPlanId,
            Status = PlatformPlanStatuses.Active,
            StartsAt = start,
            ExpiresAt = end,
            GraceDays = PlatformPlanCatalog.DefaultGraceDays,
            Price = 0m,
            SetBy = TrialSetBy,
            SetAt = nowUtc,
        };
    }

    public static int EffectiveStoreLimit(StudioUser user, TenantPlan? plan, int tierLimit, DateTime nowUtc)
    {
        if (!HasTrial(user)) return tierLimit;
        if (plan is not null && plan.Status == PlatformPlanStatuses.Stopped) return 0;
        if (PlanReplacesTrial(user, plan)) return tierLimit;
        return InTrial(user, nowUtc) ? MaxApps : 0;
    }

    public static async Task<int> EffectiveStoreLimitAsync(
        IQuerySession session, StudioUser user, int tierLimit, DateTime nowUtc, CancellationToken ct = default)
    {
        if (!HasTrial(user)) return tierLimit;
        TenantPlan? plan = null;
        if (!string.IsNullOrWhiteSpace(user.TrialTenantSlug))
            plan = await session.LoadAsync<TenantPlan>(user.TrialTenantSlug, ct);
        return EffectiveStoreLimit(user, plan, tierLimit, nowUtc);
    }

    public static async Task<int?> RoleLimitForTenantAsync(
        IDocumentStore store, string slug, CancellationToken ct = default)
    {
        await using var qs = store.QuerySession();
        var tenant = await qs.LoadAsync<Tenant>(slug, ct);
        if (tenant is null || tenant.OwnerUserId == Guid.Empty) return null;

        await using var ss = store.QuerySession(StudioAuth.Tenant);
        var user = await ss.LoadAsync<StudioUser>(tenant.OwnerUserId, ct);
        if (!HasTrial(user)) return null;

        if (!string.IsNullOrWhiteSpace(user!.TrialTenantSlug))
        {
            var plan = await qs.LoadAsync<TenantPlan>(user.TrialTenantSlug, ct);
            if (PlanReplacesTrial(user, plan)) return null;
        }
        return MaxRoles;
    }
}
