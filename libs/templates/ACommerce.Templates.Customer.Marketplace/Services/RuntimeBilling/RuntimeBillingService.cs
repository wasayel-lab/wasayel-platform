using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.RuntimeBilling;

public sealed class RuntimeBillingService
{
    private readonly IDocumentStore _store;
    private readonly MeterQueries _meters;
    private readonly PlatformBillingQueries _billing;

    public RuntimeBillingService(IDocumentStore store, MeterQueries meters, PlatformBillingQueries billing)
    {
        _store = store;
        _meters = meters;
        _billing = billing;
    }

    public async Task<RuntimeWallet?> WalletAsync(string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        try
        {
            await using var s = _store.QuerySession();
            return await s.LoadAsync<RuntimeWallet>(slug.Trim().ToLowerInvariant(), ct);
        }
        catch { return null; }
    }

    public async Task<int> SweepUsageAsync(
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        await using var q = _store.QuerySession();
        var wallets = await q.Query<RuntimeWallet>().ToListAsync(ct);
        var changed = 0;
        foreach (var wallet in wallets)
        {
            if (string.IsNullOrWhiteSpace(wallet.TenantSlug) || wallet.BalanceCents <= 0) continue;
            var after = await SyncUsageAsync(wallet.TenantSlug, nowUtc, ct);
            if (after is not null && after.BalanceCents != wallet.BalanceCents) changed++;
        }
        return changed;
    }

    public async Task<RuntimeWallet?> SyncUsageAsync(
        string slug, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        slug = slug.Trim().ToLowerInvariant();
        var wallet = await WalletAsync(slug, ct);
        if (wallet is null || wallet.BalanceCents <= 0) return wallet;

        try
        {
            var reading = await _meters.StoreAsync(slug, ct);
            if (reading.State != MeterReadState.Data) return wallet;

            var rates = await _billing.RatesAsync(ct);
            var cost = OperatingPricingService.Calculate(reading, rates);
            var now = nowUtc ?? DateTime.UtcNow;
            var prefix = RuntimeBillingPolicy.PeriodKey(now) + "-";
            var meteredUsd = cost.Lines
                .Where(l => !l.Excluded && l.Side == MeterSides.Operation && l.Amount is > 0
                            && l.Day.StartsWith(prefix, StringComparison.Ordinal))
                .Sum(l => l.Amount ?? 0m);
            var meteredCents = RuntimeBillingPolicy.ToCentsCeiling(meteredUsd);

            await using var ws = _store.LightweightSession();
            if (await RuntimeBillingLedger.ChargeUsageAsync(ws, slug, meteredCents, now, ct: ct))
                await ws.SaveChangesAsync(ct);
            return await WalletAsync(slug, ct);
        }
        catch { return wallet; }
    }
}
