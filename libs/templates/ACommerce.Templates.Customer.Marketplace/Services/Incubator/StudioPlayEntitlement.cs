namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

/// <summary>حُكمٌ نَقِيٌّ عَلى استِحقاقِ Google Play: باقَةُ Play الفَعّالَةُ غَيرُ المُنَتهِيَةِ تَتَقَدَّم عَلى <see cref="StudioUser.Tier"/>
/// ولا تُنقِصُ باقَةً مَخزونَةً أَوسَعَ مِنها، ولا تُغَيِّرُ حُقولَ الباقَةِ الويب. الاستِحقاقُ لا يُمنَح إلّا بَعد تَحَقُّقِ الخادِمِ مِن Google.</summary>
public static class StudioPlayEntitlement
{
    public static bool IsActive(string? tier, DateTime? expiresAtUtc, DateTime nowUtc)
        => !string.IsNullOrWhiteSpace(tier)
           && TierCatalog.All.ContainsKey(tier.Trim().ToLowerInvariant())
           && expiresAtUtc is DateTime exp
           && exp > nowUtc;

    public static bool IsReview(StudioUser? user) => user?.IsReviewAccount == true;

    public static bool HasActivePlay(StudioUser? user, DateTime nowUtc)
        => IsReview(user) || (user is not null && IsActive(user.PlayTier, user.PlayTierExpiresAtUtc, nowUtc));

    public static string EffectiveTier(StudioUser? user, DateTime nowUtc)
    {
        if (user is null) return "spark";
        if (IsReview(user)) return "scale";
        var baseTier = string.IsNullOrWhiteSpace(user.Tier)
            ? "spark"
            : user.Tier.Trim().ToLowerInvariant();
        if (!HasActivePlay(user, nowUtc)) return baseTier;
        var playTier = user.PlayTier.Trim().ToLowerInvariant();
        var baseLimits = TierCatalog.For(baseTier);
        var playLimits = TierCatalog.For(playTier);
        return TierCatalog.Exceeds(baseLimits, playLimits) ? baseLimits.Tier : playLimits.Tier;
    }

    public static string EffectiveTierOrSpark(StudioUser? user, DateTime nowUtc)
        => EffectiveTier(user, nowUtc);
}
