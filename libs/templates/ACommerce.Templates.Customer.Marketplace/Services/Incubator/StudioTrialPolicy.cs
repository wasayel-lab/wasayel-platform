using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public static class StudioTrialPolicy
{
    public const int TrialDays = 3;
    public const int MaxApps = 2;
    public const int MaxRoles = 2;
    public const string TrialSetBy = "studio-trial";
    public const string TrialPlanId = "manual";
    private static readonly DateTime TrialEpochUtc = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static bool HasTrial(StudioUser? user) => TrialWindow(user) is not null;

    public static (DateTime Start, DateTime End)? TrialWindow(StudioUser? user)
    {
        if (user is null) return null;

        DateTime? start = user.TrialStartedAtUtc;
        DateTime? end = user.TrialEndsAtUtc;

        if (start is null && end is null)
        {
            start = user.CreatedAt == default ? TrialEpochUtc : user.CreatedAt;
            end = start.Value.AddDays(TrialDays);
        }
        else
        {
            start ??= end!.Value.AddDays(-TrialDays);
            end ??= start.Value.AddDays(TrialDays);
        }

        if (end <= start) end = start.Value.AddDays(TrialDays);
        return (start.Value, end.Value);
    }

    public static DateTime? TrialEndsAt(StudioUser? user) => TrialWindow(user)?.End;

    public static async Task<int> PersistLegacyWindowsAsync(IDocumentStore store, CancellationToken ct = default)
    {
        await using var qs = store.QuerySession(StudioAuth.Tenant);
        var users = (await qs.Query<StudioUser>().ToListAsync(ct)).ToList();
        var legacyIds = users
            .Where(u => u.TrialEndsAtUtc is null && u.TrialStartedAtUtc is null)
            .Select(u => u.Id)
            .ToList();
        if (legacyIds.Count == 0) return 0;

        var updated = 0;
        foreach (var id in legacyIds)
        {
            var saved = await ACommerce.Kit.Auth.Server.AccountWrites.UpdateAsync<StudioUser>(
                store, StudioAuth.Tenant, id, u =>
                {
                    if (u.TrialEndsAtUtc is not null || u.TrialStartedAtUtc is not null) return false;
                    var window = TrialWindow(u);
                    if (window is null) return false;
                    u.TrialStartedAtUtc = window.Value.Start;
                    u.TrialEndsAtUtc = window.Value.End;
                    return true;
                }, ct);
            if (saved is not null) updated++;
        }
        return updated;
    }

    public static void StartTrial(StudioUser user, DateTime nowUtc)
    {
        user.TrialStartedAtUtc = nowUtc;
        user.TrialEndsAtUtc = nowUtc.AddDays(TrialDays);
    }

    public static bool InTrial(StudioUser? user, DateTime nowUtc)
        => TrialWindow(user) is { } w && nowUtc >= w.Start && nowUtc <= w.End;

    public static bool TrialExpired(StudioUser? user, DateTime nowUtc)
        => TrialWindow(user) is { } w && nowUtc > w.End;

    public static bool PlanReplacesTrial(StudioUser user, TenantPlan? plan, DateTime? nowUtc = null)
    {
        if (plan is null || plan.Status == PlatformPlanStatuses.Stopped) return false;
        var now = nowUtc ?? DateTime.UtcNow;
        if (plan.StartsAt > now || plan.ExpiresAt < now) return false;
        if (!string.Equals(plan.SetBy, TrialSetBy, StringComparison.Ordinal)) return true;

        var trialEnd = TrialWindow(user)?.End;
        return trialEnd is DateTime end && plan.ExpiresAt > end.AddSeconds(1);
    }

    public static TenantPlan TrialPlanFor(string slug, StudioUser user, DateTime nowUtc)
    {
        var window = TrialWindow(user);
        var start = window?.Start ?? nowUtc;
        var end = window?.End ?? start.AddDays(TrialDays);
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
        if (plan is not null && plan.Status == PlatformPlanStatuses.Stopped) return 0;
        if (PlanReplacesTrial(user, plan, nowUtc)) return tierLimit;
        return InTrial(user, nowUtc) ? MaxApps : 0;
    }

    public static async Task<int> EffectiveStoreLimitAsync(
        IQuerySession session, StudioUser user, int tierLimit, DateTime nowUtc, CancellationToken ct = default)
    {
        TenantPlan? plan = null;
        if (!string.IsNullOrWhiteSpace(user.TrialTenantSlug))
            plan = await session.LoadAsync<TenantPlan>(user.TrialTenantSlug, ct);
        if (plan is not null && plan.Status == PlatformPlanStatuses.Stopped) return 0;
        if (PlanReplacesTrial(user, plan, nowUtc)) return tierLimit;
        if (InTrial(user, nowUtc)) return MaxApps;
        if (await EffectiveStoreLimit(user, plan, tierLimit, nowUtc, session, ct) is { } paid) return paid;
        return 0;
    }

    private static async Task<int?> EffectiveStoreLimit(
        StudioUser user, TenantPlan? anchor, int tierLimit, DateTime nowUtc,
        IQuerySession session, CancellationToken ct)
    {
        var slugs = await session.Query<Tenant>()
            .Where(t => t.OwnerUserId == user.Id)
            .Select(t => t.Id)
            .ToListAsync(ct);
        foreach (var slug in slugs)
        {
            if (string.Equals(slug, user.TrialTenantSlug, StringComparison.Ordinal)) continue;
            var plan = await session.LoadAsync<TenantPlan>(slug, ct);
            if (PlanReplacesTrial(user, plan, nowUtc)) return tierLimit;
        }
        return null;
    }

    public static async Task<int?> RoleLimitForTenantAsync(
        IDocumentStore store, string slug, CancellationToken ct = default)
    {
        await using var qs = store.QuerySession();
        var tenant = await qs.LoadAsync<Tenant>(slug, ct);
        if (tenant is null || tenant.OwnerUserId == Guid.Empty) return null;

        await using var ss = store.QuerySession(StudioAuth.Tenant);
        var user = await ss.LoadAsync<StudioUser>(tenant.OwnerUserId, ct);
        var now = DateTime.UtcNow;
        if (user is null || !InTrial(user, now)) return null;

        TenantPlan? plan = null;
        if (!string.IsNullOrWhiteSpace(user.TrialTenantSlug))
            plan = await qs.LoadAsync<TenantPlan>(user.TrialTenantSlug, ct);
        if (PlanReplacesTrial(user, plan, now)) return null;
        return MaxRoles;
    }
}
