using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Xunit;

namespace ACommerce.Platform.Tests;

public class StudioPlayEntitlementTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Active_play_tier_wins_when_it_is_wider_than_the_stored_tier()
    {
        var user = new StudioUser { Tier = "lite", PlayTier = "growth", PlayTierExpiresAtUtc = Now.AddDays(10) };
        Assert.Equal("growth", StudioPlayEntitlement.EffectiveTier(user, Now));
        Assert.True(StudioPlayEntitlement.HasActivePlay(user, Now));
    }

    [Fact]
    public void Active_play_tier_never_downgrades_a_wider_stored_tier()
    {
        var user = new StudioUser { Tier = "scale", PlayTier = "lite", PlayTierExpiresAtUtc = Now.AddDays(10) };
        Assert.Equal("scale", StudioPlayEntitlement.EffectiveTier(user, Now));
    }

    [Fact]
    public void Expired_or_unknown_play_grant_falls_back_to_the_stored_tier()
    {
        var expired = new StudioUser { Tier = "growth", PlayTier = "scale", PlayTierExpiresAtUtc = Now.AddMinutes(-1) };
        Assert.Equal("growth", StudioPlayEntitlement.EffectiveTier(expired, Now));
        Assert.False(StudioPlayEntitlement.HasActivePlay(expired, Now));
        var unknown = new StudioUser { Tier = "lite", PlayTier = "unlimited", PlayTierExpiresAtUtc = Now.AddDays(5) };
        Assert.Equal("lite", StudioPlayEntitlement.EffectiveTier(unknown, Now));
        Assert.False(StudioPlayEntitlement.HasActivePlay(unknown, Now));
    }
}
