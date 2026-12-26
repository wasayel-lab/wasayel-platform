using ACommerce.Kit.Auth;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.RuntimeBilling;
using Xunit;

namespace ACommerce.Platform.Tests;

public sealed class RuntimeAlertTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Owner = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");

    private sealed class Capture : IEmailOtpChannel
    {
        public string ChannelName => "capture";
        public string? DevHintCode => null;
        public readonly List<(string To, string Subject, string Text)> Notices = new();
        public Task SendOtpAsync(ProviderCall call, string email, string code, CancellationToken ct) => Task.CompletedTask;
        public Task SendNoticeAsync(ProviderCall call, string email, string subject, string text, CancellationToken ct)
        {
            Notices.Add((email, subject, text));
            return Task.CompletedTask;
        }
    }

    private static RuntimeWallet Wallet(long balance, string? lastAlertState = null) => new()
    {
        Id = "ejar",
        TenantSlug = "ejar",
        BalanceCents = balance,
        LastAlertState = lastAlertState,
        CreatedAt = Now,
        UpdatedAt = Now,
    };

    private static (DocWorld Docs, RuntimeAlertService Service, Capture Mail) World(RuntimeWallet wallet)
    {
        var docs = new DocWorld();
        docs.Put(new Tenant { Id = "ejar", Name = "مَتجَرُ النَّخلَة", OwnerUserId = Owner });
        docs.Put(new StudioUser { Id = Owner, Email = "owner@wasayel.test", FullName = "صاحِبُ المَتجَر" });
        docs.Put(wallet);
        var mail = new Capture();
        return (docs, new RuntimeAlertService(docs.Store, mail), mail);
    }

    [Fact]
    public void Alert_transitions_emit_once_and_never_duplicate_topped_up()
    {
        Assert.Null(RuntimeAlertService.AlertFor(null, RuntimeBillingStates.Active));
        Assert.Equal(RuntimeAlertService.AlertLow, RuntimeAlertService.AlertFor(null, RuntimeBillingStates.Low));
        Assert.Null(RuntimeAlertService.AlertFor(RuntimeAlertService.AlertLow, RuntimeBillingStates.Low));
        Assert.Equal(RuntimeAlertService.AlertStopped, RuntimeAlertService.AlertFor(RuntimeAlertService.AlertLow, RuntimeBillingStates.Stopped));
        Assert.Null(RuntimeAlertService.AlertFor(RuntimeAlertService.AlertStopped, RuntimeBillingStates.Stopped));
        Assert.Equal(RuntimeAlertService.AlertToppedUp, RuntimeAlertService.AlertFor(RuntimeAlertService.AlertStopped, RuntimeBillingStates.Active));
        Assert.Equal(RuntimeAlertService.AlertToppedUp, RuntimeAlertService.AlertFor(RuntimeAlertService.AlertStopped, RuntimeBillingStates.Low));
        Assert.Null(RuntimeAlertService.AlertFor(RuntimeAlertService.AlertToppedUp, RuntimeBillingStates.Low));
        Assert.Null(RuntimeAlertService.AlertFor(RuntimeAlertService.AlertToppedUp, RuntimeBillingStates.Active));
        Assert.Equal(RuntimeAlertService.AlertToppedUp, RuntimeAlertService.AlertFor(RuntimeAlertService.AlertLow, RuntimeBillingStates.Active));
        Assert.Equal(RuntimeAlertService.AlertStopped, RuntimeAlertService.AlertFor(RuntimeAlertService.AlertToppedUp, RuntimeBillingStates.Stopped));
        Assert.Equal(RuntimeAlertService.AlertLow, RuntimeAlertService.AlertFor("active", RuntimeBillingStates.Low));
    }

    [Fact]
    public async Task Stopped_then_low_then_active_sends_stopped_and_topped_up_once_without_a_duplicate()
    {
        var docs = new DocWorld();
        var wallet = Wallet(0);
        docs.Put(new Tenant { Id = "ejar", Name = "مَتجَرُ النَّخلَة", OwnerUserId = Owner });
        docs.Put(new StudioUser { Id = Owner, Email = "owner@wasayel.test", FullName = "صاحِبُ المَتجَر" });
        docs.Put(wallet);
        var mail = new Capture();
        var service = new RuntimeAlertService(docs.Store, mail);

        Assert.Equal(1, await service.RunAsync(new[] { wallet }, Now));
        Assert.Single(mail.Notices);
        Assert.Equal("owner@wasayel.test", mail.Notices[0].To);
        Assert.Equal(LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.runtime.email_stopped_subject"), mail.Notices[0].Subject);
        Assert.Contains(RuntimeAlertService.TopUpUrl, mail.Notices[0].Text);
        Assert.Equal(RuntimeAlertService.AlertStopped, docs.Read<RuntimeWallet>("ejar")!.LastAlertState);

        Assert.Equal(0, await service.RunAsync(new[] { docs.Read<RuntimeWallet>("ejar")! }, Now.AddMinutes(1)));

        var low = docs.Read<RuntimeWallet>("ejar")!;
        low.BalanceCents = 100;
        low.UpdatedAt = Now.AddMinutes(2);
        docs.Put(low);
        Assert.Equal(1, await service.RunAsync(new[] { low }, Now.AddMinutes(2)));
        Assert.Equal(2, mail.Notices.Count);
        Assert.Equal(LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.runtime.email_topped_up_subject"), mail.Notices[1].Subject);
        Assert.Equal(RuntimeAlertService.AlertToppedUp, docs.Read<RuntimeWallet>("ejar")!.LastAlertState);

        Assert.Equal(0, await service.RunAsync(new[] { docs.Read<RuntimeWallet>("ejar")! }, Now.AddMinutes(3)));

        var active = docs.Read<RuntimeWallet>("ejar")!;
        active.BalanceCents = 1500;
        active.UpdatedAt = Now.AddMinutes(4);
        docs.Put(active);
        Assert.Equal(0, await service.RunAsync(new[] { active }, Now.AddMinutes(4)));
        Assert.Equal(2, mail.Notices.Count);
    }

    [Fact]
    public async Task No_email_channel_means_no_store_write_and_no_alert()
    {
        var docs = new DocWorld();
        var wallet = Wallet(0);
        docs.Put(wallet);
        var service = new RuntimeAlertService(docs.Store);

        Assert.Equal(0, await service.RunAsync(new[] { wallet }, Now));
        Assert.Equal(0, docs.SaveCalls);
        Assert.Equal(0, docs.Wrote<RuntimeWallet>());
    }
}
