using Xunit;
using ACommerce.Kit.Auth;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.PlanNotices;

namespace ACommerce.Platform.Tests;

public sealed class PlanExpiryReminderTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    private static TenantPlan Plan(DateTime expiresAt, string status = PlatformPlanStatuses.Active) => new()
    {
        Id = "my-store",
        PlanId = "manual",
        Status = status,
        StartsAt = expiresAt.AddDays(-30),
        ExpiresAt = expiresAt,
        GraceDays = 14,
        SetBy = "studio · admin",
        SetAt = expiresAt.AddDays(-30),
    };

    [Fact]
    public void Reminder_is_due_only_after_expiry_within_grace_and_once_per_expiry()
    {
        var plan = Plan(Now.AddHours(-1));

        Assert.False(PlanReminderPolicy.IsDue(plan, Now.AddHours(-2)));
        Assert.True(PlanReminderPolicy.IsDue(plan, Now));
        Assert.True(PlanReminderPolicy.IsDue(plan, plan.ExpiresAt.AddDays(14)));
        Assert.False(PlanReminderPolicy.IsDue(plan, plan.ExpiresAt.AddDays(14).AddSeconds(1)));

        PlanReminderPolicy.MarkSent(plan);
        Assert.False(PlanReminderPolicy.IsDue(plan, Now));
        Assert.Single(plan.ReminderKeys);

        plan.ExpiresAt = plan.ExpiresAt.AddDays(30);
        Assert.True(PlanReminderPolicy.IsDue(plan, plan.ExpiresAt.AddMinutes(1)));
    }

    [Fact]
    public void Stopped_or_invalid_plans_never_remind()
    {
        Assert.False(PlanReminderPolicy.IsDue(Plan(Now.AddHours(-1), PlatformPlanStatuses.Stopped), Now));
        Assert.False(PlanReminderPolicy.IsDue(Plan(Now.AddHours(1)), Now));
        Assert.False(PlanReminderPolicy.IsDue(null, Now));
        var invalid = Plan(Now.AddHours(-1));
        invalid.StartsAt = invalid.ExpiresAt;
        Assert.False(PlanReminderPolicy.IsDue(invalid, Now));
    }

    [Fact]
    public async Task Service_sends_once_marks_plan_and_uses_love_copy_with_dates_and_url()
    {
        var owner = new StudioUser { Id = Guid.NewGuid(), Email = "owner@example.test" };
        var plan = Plan(Now.AddHours(-1));
        var world = new DocWorld();
        world.Put(new Tenant { Id = plan.Id, Name = "متجر الاختبار", OwnerUserId = owner.Id });
        world.Put(owner);
        world.Put(plan);
        var email = new FakeEmail();

        var svc = new PlanReminderService(world.Store, email);
        Assert.Equal(1, await svc.RunAsync(new[] { plan }, Now));

        var sent = Assert.Single(email.Sent);
        Assert.Equal("owner@example.test", sent.To);
        Assert.Contains("لا يَستَحِقُّ الهَجر", sent.Text);
        Assert.Contains("متجر الاختبار", sent.Text);
        Assert.Contains("2026-12-22", sent.Text);
        Assert.Contains("2027-01-05", sent.Text);
        Assert.Contains(PlanReminderService.StudioUrl, sent.Text);
        Assert.Equal(OutboundUnits.NoticeEmailSend, sent.Call.Unit);
        Assert.Equal(plan.Id, sent.Call.App);
        Assert.Contains(PlanReminderPolicy.KeyFor(plan), plan.ReminderKeys);

        Assert.Equal(0, await svc.RunAsync(new[] { plan }, Now));
        Assert.Single(email.Sent);
    }

    [Fact]
    public async Task Missing_channel_or_owner_email_does_not_mark_or_store()
    {
        var owner = new StudioUser { Id = Guid.NewGuid(), Email = null };
        var plan = Plan(Now.AddHours(-1));
        var world = new DocWorld();
        world.Put(new Tenant { Id = plan.Id, Name = "متجر", OwnerUserId = owner.Id });
        world.Put(owner);
        world.Put(plan);

        Assert.Equal(0, await new PlanReminderService(world.Store, new FakeEmail()).RunAsync(new[] { plan }, Now));
        Assert.Empty(plan.ReminderKeys);
        Assert.Equal(0, world.Wrote<TenantPlan>());

        var withEmail = new FakeEmail();
        Assert.Equal(0, await new PlanReminderService(world.Store, null).RunAsync(new[] { plan }, Now));
        Assert.Empty(plan.ReminderKeys);
        Assert.Empty(withEmail.Sent);
    }

    [Fact]
    public async Task Failed_email_is_not_marked_and_can_retry_later()
    {
        var owner = new StudioUser { Id = Guid.NewGuid(), Email = "owner@example.test" };
        var plan = Plan(Now.AddHours(-1));
        var world = new DocWorld();
        world.Put(new Tenant { Id = plan.Id, Name = "متجر", OwnerUserId = owner.Id });
        world.Put(owner);
        world.Put(plan);
        var email = new FakeEmail { Fail = true };

        var svc = new PlanReminderService(world.Store, email);
        Assert.Equal(0, await svc.RunAsync(new[] { plan }, Now));
        Assert.Empty(plan.ReminderKeys);
        Assert.Equal(0, world.Wrote<TenantPlan>());

        email.Fail = false;
        Assert.Equal(1, await svc.RunAsync(new[] { plan }, Now));
        Assert.Single(email.Sent);
    }

    private sealed class FakeEmail : IEmailOtpChannel
    {
        public string ChannelName => "fake";
        public string? DevHintCode => null;
        public bool Fail { get; set; }
        public List<(ProviderCall Call, string To, string Subject, string Text)> Sent { get; } = new();

        public Task SendOtpAsync(ProviderCall call, string email, string code, CancellationToken ct)
            => Task.CompletedTask;

        public Task SendNoticeAsync(ProviderCall call, string email, string subject, string text, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("boom");
            Sent.Add((call, email, subject, text));
            return Task.CompletedTask;
        }
    }
}
