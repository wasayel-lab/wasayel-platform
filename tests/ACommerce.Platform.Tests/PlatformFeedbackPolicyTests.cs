using ACommerce.Templates.Customer.Marketplace.Services.Feedback;
using Xunit;

namespace ACommerce.Platform.Tests;

public class PlatformFeedbackPolicyTests
{
    [Fact]
    public void Kinds_and_statuses_are_closed_sets_after_normalisation()
    {
        Assert.True(PlatformFeedbackPolicy.IsSupportKind(PlatformFeedbackPolicy.NormalizeToken(" Support ")));
        Assert.True(PlatformFeedbackPolicy.IsSupportKind("complaint"));
        Assert.False(PlatformFeedbackPolicy.IsSupportKind("other"));
        Assert.False(PlatformFeedbackPolicy.IsSupportKind(null));

        Assert.True(PlatformFeedbackPolicy.IsSupportStatus("open"));
        Assert.True(PlatformFeedbackPolicy.IsSupportStatus("answered"));
        Assert.True(PlatformFeedbackPolicy.IsSupportStatus("closed"));
        Assert.False(PlatformFeedbackPolicy.IsSupportStatus("new"));

        foreach (var s in new[] { "new", "planned", "in_progress", "shipped", "declined" })
            Assert.True(PlatformFeedbackPolicy.IsFeatureStatus(s));
        Assert.False(PlatformFeedbackPolicy.IsFeatureStatus("open"));
    }

    [Theory]
    [InlineData("new", true)]
    [InlineData("planned", true)]
    [InlineData("in_progress", true)]
    [InlineData("shipped", false)]
    [InlineData("declined", false)]
    [InlineData(null, false)]
    public void Voting_stays_open_until_a_request_is_shipped_or_declined(string? status, bool open)
        => Assert.Equal(open, PlatformFeedbackPolicy.CanVote(status));

    [Fact]
    public void Subject_is_trimmed_with_collapsed_spaces_and_bounded()
    {
        var ok = PlatformFeedbackPolicy.Subject("  Export   orders \n to Excel  ");
        Assert.True(ok.Ok);
        Assert.Equal("Export orders to Excel", ok.Value);

        Assert.Equal("subject_required", PlatformFeedbackPolicy.Subject("   ").Error);
        Assert.Equal("subject_too_long", PlatformFeedbackPolicy.Subject(new string('x', 121)).Error);
        Assert.True(PlatformFeedbackPolicy.Subject(new string('x', 120)).Ok);
    }

    [Fact]
    public void Body_normalises_line_endings_and_bounds_length()
    {
        var ok = PlatformFeedbackPolicy.Body("  a\r\nb\rc  ");
        Assert.True(ok.Ok);
        Assert.Equal("a\nb\nc", ok.Value);

        Assert.Equal("body_required", PlatformFeedbackPolicy.Body("").Error);
        Assert.Equal("body_too_long", PlatformFeedbackPolicy.Body(new string('x', 4001)).Error);
    }

    [Fact]
    public void Admin_note_is_optional_but_bounded()
    {
        Assert.True(PlatformFeedbackPolicy.OptionalNote(null).Ok);
        Assert.Equal("", PlatformFeedbackPolicy.OptionalNote("  ").Value);
        Assert.Equal("note_too_long", PlatformFeedbackPolicy.OptionalNote(new string('x', 1001)).Error);
    }

    [Theory]
    [InlineData("0", true, 0)]
    [InlineData("3", true, 3)]
    [InlineData(" 2 ", true, 2)]
    [InlineData("-1", false, 0)]
    [InlineData("4", false, 0)]
    [InlineData("", false, 0)]
    [InlineData("high", false, 0)]
    public void Priority_accepts_only_the_four_levels(string raw, bool ok, int expected)
    {
        Assert.Equal(ok, PlatformFeedbackPolicy.TryPriority(raw, out var value));
        if (ok) Assert.Equal(expected, value);
    }

    [Fact]
    public void Clamp_priority_keeps_values_in_range()
    {
        Assert.Equal(0, PlatformFeedbackPolicy.ClampPriority(-5));
        Assert.Equal(3, PlatformFeedbackPolicy.ClampPriority(9));
        Assert.Equal(2, PlatformFeedbackPolicy.ClampPriority(2));
    }

    [Fact]
    public void Features_rank_by_priority_then_votes_then_age_then_id()
    {
        var older = DateTime.UtcNow.AddDays(-2);
        var newer = DateTime.UtcNow.AddDays(-1);
        var a = new PlatformFeatureRequest { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), Priority = 1, VoterIds = [Guid.NewGuid()], CreatedAt = newer };
        var b = new PlatformFeatureRequest { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), Priority = 1, VoterIds = [Guid.NewGuid(), Guid.NewGuid()], CreatedAt = older };
        var c = new PlatformFeatureRequest { Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), Priority = 3, VoterIds = [], CreatedAt = newer };
        var d = new PlatformFeatureRequest { Id = Guid.Parse("00000000-0000-0000-0000-000000000004"), Priority = 1, VoterIds = [Guid.NewGuid()], CreatedAt = older };
        var e = new PlatformFeatureRequest { Id = Guid.Parse("00000000-0000-0000-0000-000000000005"), Priority = 1, VoterIds = null!, CreatedAt = older };

        var ranked = PlatformFeedbackPolicy.OrderFeatures([a, b, c, d, e]).Select(x => x.Id).ToArray();

        Assert.Equal([c.Id, b.Id, d.Id, a.Id, e.Id], ranked);
    }
}
