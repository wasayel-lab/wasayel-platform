using ACommerce.Kit.Listings;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public sealed class DealChainStartService
{
    readonly IDocumentStore _store;
    readonly DealsService _deals;
    readonly TenantDirectory _tenants;
    readonly DealChainConfigService _chains;
    readonly DealChainProcessService? _process;

    public DealChainStartService(
        IDocumentStore store, DealsService deals, TenantDirectory tenants,
        DealChainConfigService chains, DealChainProcessService? process = null)
    {
        _store = store;
        _deals = deals;
        _tenants = tenants;
        _chains = chains;
        _process = process;
    }

    public async Task<Deal?> StartFromPreviewAsync(
        string tenantSlug, Guid listingId, Guid userId, string userName,
        CancellationToken ct = default)
    {
        var tenant = await _tenants.FindAsync(tenantSlug, ct);
        if (tenant is null || tenant.IsSuspended) return null;

        await using var qs = _store.QuerySession(tenantSlug);
        var listing = await qs.LoadAsync<Listing>(listingId, ct);
        if (listing is null || listing.IsDeleted) return null;
        if (await CheckoutCart.OwnerGoneAsync(qs, listing)) return null;
        var ownerGuid = Guid.Empty;
        if (listing.Attributes.TryGetValue("owner_id", out var oid)
            && Guid.TryParse(oid, out var parsedOwner))
        {
            ownerGuid = parsedOwner;
            if (ownerGuid == userId) return null;
        }

        var pattern = MarketplaceTemplateExtensions.PatternFromTenant(tenant);
        var chain = await _chains.ResolveAsync(tenantSlug, pattern, ct);

        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"] = "preview"
        };
        if (chain.OperationShippingProvider is not null)
            attributes["shipping_provider"] = chain.OperationShippingProvider;

        var amount = listing.Price > 0 ? listing.Price : 0m;
        var deal = await _deals.StartAsync(
            tenantSlug, chain.Pattern, userId, userName, listingId,
            listing.Title, amount, attributes, ct);

        var stages = chain.EngineStages.ToList();
        var actors = chain.Steps
            .Where(s => s.Stage is not null && s.Actor is not null)
            .ToDictionary(s => s.Stage!.Value.ToString(), s => s.Actor!, StringComparer.Ordinal);
        var parties = chain.Parties.Select(p => p.Key).ToList();

        await using (var s = _store.LightweightSession(tenantSlug))
        {
            var stored = await s.LoadAsync<Deal>(deal.Id, ct);
            if (stored is not null)
            {
                stored.ChainKey = chain.Pattern;
                stored.ChainStages = stages;
                stored.ChainStageActors = actors;
                stored.ChainParties = parties;
                stored.ChainShippingProvider = chain.OperationShippingProvider;
                stored.UpdatedAt = DateTime.UtcNow;
                s.Store(stored);
                await s.SaveChangesAsync(ct);
                deal = stored;
            }
        }

        if (ownerGuid != Guid.Empty)
            await _deals.AttachRefAsync(
                tenantSlug, deal.Id, DealsService.ListingOwnerRef, ownerGuid.ToString(), ct);

        if (_process is not null)
        {
            try
            {
                await _process.StartForDealAsync(tenantSlug, deal, chain, ct);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"[deal-chain-process] start failed for {deal.Id}: {ex.Message}");
            }
        }

        return deal;
    }
}
