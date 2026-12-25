using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using ACommerce.Templates.Customer.Marketplace.Billing;
using ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;
using Xunit;

namespace ACommerce.Platform.Tests;

public sealed class RuntimeBillingTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    private static PayPalOrderRecord Order(
        string kind = RuntimeBillingPolicy.SubscriptionOrderKind,
        string status = PayPalOrderStatuses.Captured,
        decimal amount = 10m, string currency = "USD", string id = "wsl-ejar-topup")
        => new()
        {
            Id = id,
            Kind = kind,
            TenantSlug = "ejar",
            PlanId = "manual",
            Amount = amount,
            Currency = currency,
            Days = 30,
            OrderId = "O-1",
            ApproveUrl = "https://www.paypal.com/checkoutnow?token=1",
            Status = status,
            CreatedAt = Now,
            At = Now,
        };

    private static PayPalOrderEvent Event()
        => new("WH-1", PayPalOrderEventTypes.CaptureCompleted, "ejar", "O-1", "CAP-1",
               null, "COMPLETED", null, "10.00", "USD", null);

    private static PayPalOrderDecision Extend()
        => new(PayPalOrderAction.Extend, Now.AddDays(30), PayPalOrderStatuses.Captured, "تم");

    private static PayPalOrderDecision Withdraw()
        => new(PayPalOrderAction.Withdraw, Now, PayPalOrderStatuses.Reversed, "استرداد");

    private static RuntimeWallet Wallet(long balance = 0) => new()
    {
        Id = "ejar",
        TenantSlug = "ejar",
        BalanceCents = balance,
    };

    private static TenantPlan Plan() => new()
    {
        Id = "ejar",
        PlanId = "manual",
        Status = PlatformPlanStatuses.Active,
        StartsAt = Now.AddDays(-10),
        ExpiresAt = Now.AddDays(20),
        GraceDays = 14,
        SetBy = "studio · admin",
        SetAt = Now.AddDays(-10),
    };

    [Fact]
    public void Period_key_uses_Riyadh_month_boundary()
    {
        Assert.Equal("2026-02",
            RuntimeBillingPolicy.PeriodKey(new DateTime(2026, 1, 31, 21, 30, 0, DateTimeKind.Utc)));
        Assert.Equal("2026-01",
            RuntimeBillingPolicy.PeriodKey(new DateTime(2026, 1, 31, 20, 59, 59, DateTimeKind.Utc)));
    }

    [Fact]
    public void Cents_helpers_round_up_metered_usage_and_require_exact_payment_cents()
    {
        Assert.Equal(0, RuntimeBillingPolicy.ToCentsCeiling(0m));
        Assert.Equal(1, RuntimeBillingPolicy.ToCentsCeiling(0.001m));
        Assert.Equal(1235, RuntimeBillingPolicy.ToCentsCeiling(12.345m));

        Assert.True(RuntimeBillingPolicy.TryUsdToCents(10.25m, out var exact));
        Assert.Equal(1025, exact);
        Assert.False(RuntimeBillingPolicy.TryUsdToCents(10.255m, out _));
        Assert.False(RuntimeBillingPolicy.TryUsdToCents(0m, out _));
        Assert.Equal("10", RuntimeBillingPolicy.FormatUsd(1000));
    }

    [Theory]
    [InlineData("5", true, 500)]
    [InlineData("10.50", true, 1050)]
    [InlineData("1000", true, 100000)]
    [InlineData("4.99", false, 0)]
    [InlineData("1000.01", false, 0)]
    [InlineData("0", false, 0)]
    [InlineData("-5", false, 0)]
    [InlineData("abc", false, 0)]
    [InlineData("", false, 0)]
    public void Top_up_amount_is_bounded_and_exact(string raw, bool ok, long cents)
    {
        Assert.Equal(ok, RuntimeBillingPolicy.TryTopUpCents(raw, out var actual));
        if (ok) Assert.Equal(cents, actual);
    }

    [Fact]
    public void Minimum_monthly_is_a_floor_not_an_add_on()
    {
        Assert.Equal(900, RuntimeBillingPolicy.TargetChargeCents(0));
        Assert.Equal(900, RuntimeBillingPolicy.TargetChargeCents(250));
        Assert.Equal(1500, RuntimeBillingPolicy.TargetChargeCents(1500));

        Assert.Equal(900, RuntimeBillingPolicy.IncrementalChargeCents(0, 0));
        Assert.Equal(0, RuntimeBillingPolicy.IncrementalChargeCents(0, 900));
        Assert.Equal(600, RuntimeBillingPolicy.IncrementalChargeCents(1500, 900));
        Assert.Equal(0, RuntimeBillingPolicy.IncrementalChargeCents(1500, 1500));
    }

    [Fact]
    public void Wallet_states_distinguish_active_low_stopped_and_absent()
    {
        Assert.Equal(RuntimeBillingStates.None, RuntimeBillingPolicy.StateOf(null));
        Assert.Equal(RuntimeBillingStates.Stopped, RuntimeBillingPolicy.StateOf(Wallet(0)));
        Assert.Equal(RuntimeBillingStates.Low, RuntimeBillingPolicy.StateOf(Wallet(300)));
        Assert.Equal(RuntimeBillingStates.Active, RuntimeBillingPolicy.StateOf(Wallet(301)));

        Assert.True(RuntimeBillingPolicy.IsStopped(Wallet(0)));
        Assert.True(RuntimeBillingPolicy.IsStopped(Wallet(-50)));
        Assert.False(RuntimeBillingPolicy.IsStopped(Wallet(1)));
        Assert.False(RuntimeBillingPolicy.IsStopped(null));
        Assert.True(RuntimeBillingPolicy.IsLow(Wallet(1)));
        Assert.False(RuntimeBillingPolicy.IsLow(Wallet(0)));
        Assert.False(RuntimeBillingPolicy.IsLow(null));
    }

    [Fact]
    public async Task First_paid_subscription_grants_opening_credit_then_charges_the_monthly_floor_once()
    {
        var world = new DocWorld();
        var session = world.Session;

        var settled = await RuntimeBillingLedger.ApplyOrderSettlementAsync(
            session, Order(), Extend(), Now);
        Assert.True(settled);

        var wallet = world.Read<RuntimeWallet>("ejar");
        Assert.NotNull(wallet);
        Assert.True(wallet!.OpeningCreditApplied);
        Assert.Equal(600, wallet.BalanceCents);
        Assert.Equal(1500, wallet.TotalCreditedCents);
        Assert.Equal(900, wallet.TotalDebitedCents);
        Assert.Equal(900, wallet.PeriodChargedCents[RuntimeBillingPolicy.PeriodKey(Now)]);

        var entries = world.Stored.OfType<RuntimeLedgerEntry>().ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal(RuntimeLedgerKinds.OpeningCredit, entries[0].Kind);
        Assert.Equal(1500, entries[0].DeltaCents);
        Assert.Equal(1500, entries[0].BalanceAfterCents);
        Assert.Equal(RuntimeLedgerKinds.Usage, entries[1].Kind);
        Assert.Equal(-900, entries[1].DeltaCents);
        Assert.Equal(600, entries[1].BalanceAfterCents);
        Assert.Equal(entries[0].Hash, entries[1].PreviousHash);
        Assert.Equal(entries[1].Hash, wallet.LastHash);

        Assert.False(await RuntimeBillingLedger.GrantOpeningCreditAsync(
            session, "ejar", "another-order", Now.AddMinutes(1)));
        Assert.Equal(600, world.Read<RuntimeWallet>("ejar")!.BalanceCents);
    }

    [Fact]
    public async Task Metered_usage_trues_up_the_floor_incrementally_and_stops_at_zero()
    {
        var world = new DocWorld();
        var session = world.Session;

        await RuntimeBillingLedger.GrantOpeningCreditAsync(session, "ejar", "sub-order", Now);
        Assert.Equal(600, world.Read<RuntimeWallet>("ejar")!.BalanceCents);

        Assert.False(await RuntimeBillingLedger.ChargeUsageAsync(session, "ejar", 300, Now));
        Assert.Equal(600, world.Read<RuntimeWallet>("ejar")!.BalanceCents);

        Assert.True(await RuntimeBillingLedger.ChargeUsageAsync(session, "ejar", 2000, Now));
        var depleted = world.Read<RuntimeWallet>("ejar")!;
        Assert.Equal(0, depleted.BalanceCents);
        Assert.Equal(1500, depleted.PeriodChargedCents[RuntimeBillingPolicy.PeriodKey(Now)]);
        Assert.True(RuntimeBillingPolicy.IsStopped(depleted));

        Assert.False(await RuntimeBillingLedger.ChargeUsageAsync(session, "ejar", 5000, Now));
        Assert.Equal(0, depleted.BalanceCents);
    }

    [Fact]
    public async Task Top_up_is_idempotent_per_order_and_reversal_debits_once()
    {
        var world = new DocWorld();
        var session = world.Session;
        var order = Order(RuntimeBillingPolicy.TopUpOrderKind, PayPalOrderStatuses.Captured, 25m);

        Assert.True(await RuntimeBillingLedger.ApplyOrderSettlementAsync(session, order, Extend(), Now));
        var wallet = world.Read<RuntimeWallet>("ejar")!;
        Assert.Equal(2500, wallet.BalanceCents);
        Assert.Contains(order.Id, wallet.AppliedTopUpOrderIds);

        Assert.False(await RuntimeBillingLedger.ApplyOrderSettlementAsync(session, order, Extend(), Now.AddSeconds(1)));
        Assert.Equal(2500, wallet.BalanceCents);

        order.Status = PayPalOrderStatuses.Reversed;
        Assert.True(await RuntimeBillingLedger.ApplyOrderSettlementAsync(session, order, Withdraw(), Now.AddMinutes(2)));
        Assert.Equal(0, world.Read<RuntimeWallet>("ejar")!.BalanceCents);
        Assert.Contains(order.Id, world.Read<RuntimeWallet>("ejar")!.ReversedTopUpOrderIds);

        Assert.False(await RuntimeBillingLedger.ApplyOrderSettlementAsync(session, order, Withdraw(), Now.AddMinutes(3)));
        Assert.Equal(0, world.Read<RuntimeWallet>("ejar")!.BalanceCents);
    }

    [Fact]
    public async Task Top_up_rejects_wrong_currency_or_fractional_cents()
    {
        var world = new DocWorld();
        var session = world.Session;

        Assert.False(await RuntimeBillingLedger.CreditTopUpAsync(
            session, Order(RuntimeBillingPolicy.TopUpOrderKind, currency: "SAR"), Now));
        Assert.False(await RuntimeBillingLedger.CreditTopUpAsync(
            session, Order(RuntimeBillingPolicy.TopUpOrderKind, amount: 10.255m, id: "wsl-2"), Now));
        Assert.Null(world.Read<RuntimeWallet>("ejar"));
    }

    [Fact]
    public async Task Top_up_can_revive_a_stopped_wallet()
    {
        var world = new DocWorld();
        var session = world.Session;
        world.Put(Wallet(0));

        Assert.True(await RuntimeBillingLedger.CreditTopUpAsync(
            session, Order(RuntimeBillingPolicy.TopUpOrderKind, amount: 10m), Now));
        var wallet = world.Read<RuntimeWallet>("ejar")!;
        Assert.Equal(1000, wallet.BalanceCents);
        Assert.Equal(RuntimeBillingStates.Active, RuntimeBillingPolicy.StateOf(wallet));
    }

    [Fact]
    public async Task Ledger_entries_form_a_verifiable_hash_chain()
    {
        var world = new DocWorld();
        var session = world.Session;
        await RuntimeBillingLedger.GrantOpeningCreditAsync(session, "ejar", "sub-order", Now);
        await RuntimeBillingLedger.CreditTopUpAsync(
            session, Order(RuntimeBillingPolicy.TopUpOrderKind, amount: 5m), Now.AddMinutes(1));
        await RuntimeBillingLedger.ChargeUsageAsync(session, "ejar", 1500, Now.AddMinutes(2));

        var entries = world.Stored.OfType<RuntimeLedgerEntry>().ToList();
        var previous = "";
        foreach (var entry in entries)
        {
            Assert.Equal(previous, entry.PreviousHash);
            var expected = RuntimeBillingPolicy.EntryHash(
                previous, entry.Id, entry.TenantSlug, entry.Kind, entry.DeltaCents,
                entry.BalanceAfterCents, entry.Currency, entry.PeriodKey, entry.Reference, entry.At);
            Assert.Equal(expected, entry.Hash);
            previous = entry.Hash;
        }
        Assert.Equal(previous, world.Read<RuntimeWallet>("ejar")!.LastHash);
    }

    [Fact]
    public void Stopped_wallet_blocks_tenant_writes_while_absent_wallet_keeps_zero_equivalence()
    {
        var active = TenantPlanEntitlements.Decide(
            Plan(), Wallet(600), CapabilityCatalog.TenantWrite, Now);
        Assert.True(active.Allowed);

        var stopped = TenantPlanEntitlements.Decide(
            Plan(), Wallet(0), CapabilityCatalog.TenantWrite, Now);
        Assert.False(stopped.Allowed);
        Assert.Equal(TenantPlanEntitlements.ReasonRuntimeStoppedAr, stopped.ReasonAr);

        var none = TenantPlanEntitlements.Decide(
            Plan(), null, CapabilityCatalog.TenantWrite, Now);
        Assert.True(none.Allowed);
        Assert.Null(none.ReasonAr);
    }

    [Fact]
    public void Record_for_defaults_to_subscription_and_preserves_top_up_kind()
    {
        var draft = new PayPalOrderDraft("ejar", "manual", 10m, "USD", 30, "Runtime credit", "runtime-1");
        var result = new PayPalOrderResult("O-1", "CREATED", "https://paypal.test/approve", null);

        var regular = PayPalOrderSurface.RecordFor(draft, "ref-1", result, "owner", Now);
        Assert.Equal(RuntimeBillingPolicy.SubscriptionOrderKind, regular.Kind);

        var topUp = PayPalOrderSurface.RecordFor(
            draft, "ref-2", result, "owner", Now, RuntimeBillingPolicy.TopUpOrderKind);
        Assert.Equal(RuntimeBillingPolicy.TopUpOrderKind, topUp.Kind);
    }

    [Fact]
    public void Top_up_order_settlement_never_extends_the_design_subscription()
    {
        var world = new DocWorld();
        var plan = Plan();
        var before = plan.ExpiresAt;
        var order = Order(RuntimeBillingPolicy.TopUpOrderKind, PayPalOrderStatuses.Created);

        Assert.True(PayPalBillingService.ApplyOrder(
            world.Session, plan, order, Event(), Extend(), Now));

        Assert.Equal(before, plan.ExpiresAt);
        Assert.Equal(PayPalOrderStatuses.Captured, order.Status);
        Assert.Equal(0, world.Wrote<PayPalWebhookRecord>());
        Assert.Equal(0, world.Wrote<TenantPlan>());
    }

    [Fact]
    public void Ordinary_subscription_order_settlement_still_extends_the_plan_and_records_webhook()
    {
        var world = new DocWorld();
        var plan = Plan();
        var before = plan.ExpiresAt;
        var order = Order(RuntimeBillingPolicy.SubscriptionOrderKind, PayPalOrderStatuses.Created);
        var decision = new PayPalOrderDecision(
            PayPalOrderAction.Extend, before.AddDays(30), PayPalOrderStatuses.Captured, "تم");

        Assert.True(PayPalBillingService.ApplyOrder(
            world.Session, plan, order, Event(), decision, Now));

        Assert.Equal(before.AddDays(30), plan.ExpiresAt);
        Assert.Equal(1, world.Wrote<TenantPlan>());
        Assert.Equal(1, world.Wrote<PayPalWebhookRecord>());
    }
}
