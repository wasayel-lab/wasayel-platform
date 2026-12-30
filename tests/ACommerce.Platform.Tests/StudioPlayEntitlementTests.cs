using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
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

    [Fact]
    public void Review_account_gets_full_play_access_and_scale_without_trial()
    {
        var user = new StudioUser
        {
            Tier = "spark",
            IsReviewAccount = true,
            TrialStartedAtUtc = Now.AddMinutes(-1),
        };
        Assert.True(StudioPlayEntitlement.IsReview(user));
        Assert.True(StudioPlayEntitlement.HasActivePlay(user, Now));
        Assert.Equal("scale", StudioPlayEntitlement.EffectiveTier(user, Now));
        Assert.False(StudioTrialPolicy.HasTrial(user));
        Assert.False(StudioTrialPolicy.InTrial(user, Now));
    }

    [Fact]
    public void Review_credentials_match_only_the_configured_email_and_password()
    {
        var options = new PlayReviewOptions
        {
            Email = "play-reviewer@wasayel.com",
            Password = "test-only-password",
        };
        Assert.True(options.Enabled);
        Assert.True(options.Matches("Play-Reviewer@wasayel.com", "test-only-password"));
        Assert.False(options.Matches("play-reviewer@wasayel.com", "wrong"));
        Assert.False(options.Matches("other@wasayel.com", "test-only-password"));
        Assert.False(new PlayReviewOptions().Enabled);
    }
}
