using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;

public static class RuntimeBillingLedger
{
    public static async Task<bool> ApplyOrderSettlementAsync(
        IDocumentSession session, PayPalOrderRecord? order,
        PayPalOrderDecision decision, DateTime at, CancellationToken ct = default)
    {
        if (order is null || !decision.Writes || string.IsNullOrWhiteSpace(order.TenantSlug)) return false;

        if (RuntimeBillingPolicy.IsTopUpKind(order.Kind))
        {
            if (decision.Action == PayPalOrderAction.Extend && order.Status == PayPalOrderStatuses.Captured)
                return await CreditTopUpAsync(session, order, at, ct);
            if (decision.Action == PayPalOrderAction.Withdraw && order.Status == PayPalOrderStatuses.Reversed)
                return await ReverseTopUpAsync(session, order, at, ct);
            return false;
        }

        if (decision.Action == PayPalOrderAction.Extend && order.Status == PayPalOrderStatuses.Captured)
            return await GrantOpeningCreditAsync(session, order.TenantSlug, order.Id, at, ct);

        return false;
    }

    public static async Task<bool> GrantOpeningCreditAsync(
        IDocumentSession session, string slug, string sourceOrderId, DateTime at, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug)) return false;
        slug = slug.Trim().ToLowerInvariant();
        var wallet = await session.LoadAsync<RuntimeWallet>(slug, ct);
        if (wallet is { OpeningCreditApplied: true }) return false;

        wallet ??= NewWallet(slug, at);
        if (wallet.OpeningCreditApplied) return false;

        wallet.OpeningCreditApplied = true;
        wallet.OpeningCreditAt = at;
        Post(session, wallet, RuntimeBillingPolicy.OpeningEntryId(slug),
            RuntimeLedgerKinds.OpeningCredit, wallet.StartingCreditCents,
            RuntimeBillingPolicy.PeriodKey(at), sourceOrderId, "paypal", at);
        ApplyPeriodCharge(session, wallet, at, meteredCents: 0, actor: "paypal");
        session.Store(wallet);
        return true;
    }

    public static async Task<bool> CreditTopUpAsync(
        IDocumentSession session, PayPalOrderRecord order, DateTime at, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(order.TenantSlug) || string.IsNullOrWhiteSpace(order.Id)) return false;
        if (!string.Equals(order.Currency, RuntimeBillingPolicy.Currency, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!RuntimeBillingPolicy.TryUsdToCents(order.Amount, out var cents)) return false;

        var slug = order.TenantSlug.Trim().ToLowerInvariant();
        var wallet = await session.LoadAsync<RuntimeWallet>(slug, ct);
        wallet ??= NewWallet(slug, at);
        if (wallet.AppliedTopUpOrderIds.Contains(order.Id, StringComparer.Ordinal)) return false;

        Post(session, wallet, RuntimeBillingPolicy.TopUpEntryId(slug, order.Id),
            RuntimeLedgerKinds.TopUp, cents,
            RuntimeBillingPolicy.PeriodKey(at), order.Id, "paypal", at);
        wallet.AppliedTopUpOrderIds.Add(order.Id);
        session.Store(wallet);
        return true;
    }

    public static async Task<bool> ReverseTopUpAsync(
        IDocumentSession session, PayPalOrderRecord order, DateTime at, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(order.TenantSlug) || string.IsNullOrWhiteSpace(order.Id)) return false;
        var slug = order.TenantSlug.Trim().ToLowerInvariant();
        var wallet = await session.LoadAsync<RuntimeWallet>(slug, ct);
        if (wallet is null) return false;
        if (!wallet.AppliedTopUpOrderIds.Contains(order.Id, StringComparer.Ordinal)) return false;
        if (wallet.ReversedTopUpOrderIds.Contains(order.Id, StringComparer.Ordinal)) return false;
        if (!RuntimeBillingPolicy.TryUsdToCents(order.Amount, out var cents)) return false;

        Post(session, wallet, RuntimeBillingPolicy.ReversalEntryId(slug, order.Id),
            RuntimeLedgerKinds.Reversal, -cents,
            RuntimeBillingPolicy.PeriodKey(at), order.Id, "paypal", at);
        wallet.ReversedTopUpOrderIds.Add(order.Id);
        session.Store(wallet);
        return true;
    }

    public static async Task<bool> ChargeUsageAsync(
        IDocumentSession session, string slug, long meteredCents, DateTime at,
        string actor = "meter", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug) || meteredCents < 0) return false;
        slug = slug.Trim().ToLowerInvariant();
        var wallet = await session.LoadAsync<RuntimeWallet>(slug, ct);
        if (wallet is null || wallet.BalanceCents <= 0) return false;

        var wrote = ApplyPeriodCharge(session, wallet, at, meteredCents, actor);
        if (!wrote) return false;
        session.Store(wallet);
        return true;
    }

    private static bool ApplyPeriodCharge(
        IDocumentSession session, RuntimeWallet wallet, DateTime at, long meteredCents, string actor)
    {
        var period = RuntimeBillingPolicy.PeriodKey(at);
        var already = wallet.PeriodChargedCents.GetValueOrDefault(period);
        var delta = RuntimeBillingPolicy.IncrementalChargeCents(meteredCents, already);
        if (delta <= 0) return false;

        var charge = Math.Min(delta, RuntimeBillingPolicy.AvailableChargeCents(wallet));
        if (charge <= 0) return false;

        Post(session, wallet, RuntimeBillingPolicy.ChargeEntryId(wallet.Id, period, already),
            RuntimeLedgerKinds.Usage, -charge, period, at.ToString("O"), actor, at);
        wallet.PeriodChargedCents[period] = already + charge;
        return true;
    }

    private static RuntimeWallet NewWallet(string slug, DateTime at)
        => new()
        {
            Id = slug,
            TenantSlug = slug,
            Currency = RuntimeBillingPolicy.Currency,
            BalanceCents = 0,
            LowBalanceThresholdCents = RuntimeBillingPolicy.LowBalanceThresholdCents,
            MinimumMonthlyCents = RuntimeBillingPolicy.MinimumMonthlyCents,
            StartingCreditCents = RuntimeBillingPolicy.StartingCreditCents,
            CreatedAt = at,
            UpdatedAt = at,
        };

    private static void Post(
        IDocumentSession session, RuntimeWallet wallet, string id, string kind, long deltaCents,
        string periodKey, string reference, string actor, DateTime at)
    {
        var balanceAfter = checked(wallet.BalanceCents + deltaCents);
        var previousHash = wallet.LastHash ?? "";
        var hash = RuntimeBillingPolicy.EntryHash(
            previousHash, id, wallet.Id, kind, deltaCents, balanceAfter,
            wallet.Currency, periodKey, reference, at);

        session.Insert(new RuntimeLedgerEntry
        {
            Id = id,
            TenantSlug = wallet.Id,
            Kind = kind,
            DeltaCents = deltaCents,
            BalanceAfterCents = balanceAfter,
            Currency = wallet.Currency,
            PeriodKey = periodKey,
            Reference = reference,
            IdempotencyKey = id,
            Actor = actor,
            At = at,
            PreviousHash = previousHash,
            Hash = hash,
        });

        wallet.BalanceCents = balanceAfter;
        if (deltaCents > 0) wallet.TotalCreditedCents += deltaCents;
        else if (deltaCents < 0) wallet.TotalDebitedCents += -deltaCents;
        wallet.LastEntryId = id;
        wallet.LastHash = hash;
        wallet.UpdatedAt = at;
    }
}
