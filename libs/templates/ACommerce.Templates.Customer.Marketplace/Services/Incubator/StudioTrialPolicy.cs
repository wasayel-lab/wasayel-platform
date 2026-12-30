using ACommerce.Kit.Payments.Providers.Paddle;
using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public static class StudioTrialPolicy
{
    public const int TrialDays = 3;
    public const int MaxApps = 1;
    public const int MaxRoles = 2;
    public const string TrialSetBy = "studio-trial";
    public const string TrialPlanId = "manual";
    private static readonly DateTime TrialEpochUtc = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static bool HasTrial(StudioUser? user) => !StudioPlayEntitlement.IsReview(user) && TrialWindow(user) is not null;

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
        => !StudioPlayEntitlement.IsReview(user) && TrialWindow(user) is { } w && nowUtc >= w.Start && nowUtc <= w.End;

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
        if (PlanReplacesTrial(user, plan, nowUtc)) return Math.Min(tierLimit, 2);
        return InTrial(user, nowUtc) ? Math.Min(tierLimit, MaxApps) : 0;
    }

    public static async Task<int> EffectiveStoreLimitAsync(
        IQuerySession session, StudioUser user, int tierLimit, DateTime nowUtc, CancellationToken ct = default)
    {
        var anchorSlug = user.TrialTenantSlug;
        TenantPlan? anchor = null;
        if (!string.IsNullOrWhiteSpace(anchorSlug))
            anchor = await session.LoadAsync<TenantPlan>(anchorSlug, ct);
        if (anchor is not null && anchor.Status == PlatformPlanStatuses.Stopped) return 0;
        if (StudioPlayEntitlement.HasActivePlay(user, nowUtc)) return tierLimit;

        var slugs = await session.Query<Tenant>()
            .Where(t => t.OwnerUserId == user.Id)
            .Select(t => t.Id)
            .ToListAsync(ct);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var paid = 0;
        foreach (var slug in slugs)
        {
            seen.Add(slug);
            var plan = string.Equals(slug, anchorSlug, StringComparison.Ordinal)
                ? anchor
                : await session.LoadAsync<TenantPlan>(slug, ct);
            if (PlanReplacesTrial(user, plan, nowUtc)) paid++;
        }
        if (!string.IsNullOrWhiteSpace(anchorSlug) && !seen.Contains(anchorSlug) && PlanReplacesTrial(user, anchor, nowUtc))
            paid++;

        return StoreLimitForPaidPlans(user, anchor, paid, tierLimit, nowUtc);
    }

    /// <summary>حَدُّ المَتاجِرِ مِن عَدَدِ الاشتِراكَاتِ الفِعّالَة: «سَطرٌ فارِغٌ دائِمٌ» — كُلُّ اشتِراكٍ يَفتَحُ مَساراً إِضافِيّاً واحِداً.</summary>
    public static int StoreLimitForPaidPlans(
        StudioUser user, TenantPlan? anchorPlan, int paidActivePlans, int tierLimit, DateTime nowUtc)
    {
        if (anchorPlan is not null && anchorPlan.Status == PlatformPlanStatuses.Stopped) return 0;
        if (StudioPlayEntitlement.HasActivePlay(user, nowUtc)) return tierLimit;
        if (!InTrial(user, nowUtc) && paidActivePlans <= 0) return 0;
        return Math.Min(tierLimit, Math.Max(0, paidActivePlans) + 1);
    }

    /// <summary>
    /// <para><b>هَل لِصاحِبِ الحِسابِ دَفعٌ مُعَلَّقٌ يَمنَعُ فَتحَ تَطبيقٍ جَديد؟</b> — كُلُّ طَلَبِ PayPal لَم
    /// يُلتَقَط بَعد (‏<c>created</c> أَو <c>approved</c> أَو <c>pending</c>) أَو مُعامَلَةِ Paddle لَم يُدفَع بَعد
    /// (‏<c>created</c>) عَلى أَيِّ مَتجَرٍ يَملِكُه. القاعِدَةُ المالِيَّةُ تَمنَعُ تَطبيقاً جَديداً حَتّى يُغلَقَ
    /// الدَفعُ القائِم — فَلا يُفتَحُ بابٌ ثانٍ بِدَفعٍ لَم يَحسِم أَوَّلَه.</para>
    /// </summary>
    public static async Task<bool> HasPendingPaymentAsync(
        IQuerySession session, StudioUser user, CancellationToken ct = default)
    {
        var slugs = await session.Query<Tenant>()
            .Where(t => t.OwnerUserId == user.Id)
            .Select(t => t.Id)
            .ToListAsync(ct);
        return await HasPendingPaymentAsync(session, slugs, ct);
    }

    public static async Task<bool> HasPendingPaymentAsync(
        IQuerySession session, IReadOnlyCollection<string> slugs, CancellationToken ct = default)
    {
        if (slugs.Count == 0) return false;
        var paypal = await session.Query<PayPalOrderRecord>()
            .Where(o => o.Status == PayPalOrderStatuses.Created
                     || o.Status == PayPalOrderStatuses.Approved
                     || o.Status == PayPalOrderStatuses.Pending)
            .ToListAsync(ct);
        if (AnyPendingPayment(slugs, paypal, Array.Empty<PaddleTransactionRecord>())) return true;

        var paddle = await session.Query<PaddleTransactionRecord>()
            .Where(t => t.Status == PaddleTransactionStatuses.Created)
            .ToListAsync(ct);
        return AnyPendingPayment(slugs, Array.Empty<PayPalOrderRecord>(), paddle);
    }

    public static bool AnyPendingPayment(
        IReadOnlyCollection<string> slugs,
        IEnumerable<PayPalOrderRecord> paypalOrders,
        IEnumerable<PaddleTransactionRecord> paddleTransactions)
    {
        if (slugs.Count == 0) return false;
        var owned = slugs as ISet<string> ?? new HashSet<string>(slugs, StringComparer.Ordinal);
        return paypalOrders.Any(o => owned.Contains(o.TenantSlug) && PayPalOrderStatuses.AwaitsCapture(o.Status))
            || paddleTransactions.Any(t => owned.Contains(t.TenantSlug)
                && string.Equals(t.Status, PaddleTransactionStatuses.Created, StringComparison.Ordinal));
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
