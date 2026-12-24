using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services;

public sealed class CapabilityBindingService
{
    private readonly IDocumentStore _store;

    public CapabilityBindingService(IDocumentStore store) => _store = store;

    public async Task<Capabilities.CapabilityBindingDocument> ReadAsync(
        string tenantSlug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug))
            return new Capabilities.CapabilityBindingDocument();

        await using var s = _store.QuerySession(tenantSlug);
        return await s.LoadAsync<Capabilities.CapabilityBindingDocument>(
            Capabilities.CapabilityBindingDocument.DocumentId, ct)
            ?? new Capabilities.CapabilityBindingDocument { TenantSlug = tenantSlug };
    }

    public async Task<Capabilities.CapabilityBindingBackfill> BackfillAsync(
        string tenantSlug, CancellationToken ct = default)
    {
        await using var s = _store.LightweightSession(tenantSlug);
        var doc = await s.LoadAsync<Capabilities.CapabilityBindingDocument>(
            Capabilities.CapabilityBindingDocument.DocumentId, ct)
            ?? new Capabilities.CapabilityBindingDocument { TenantSlug = tenantSlug };
        var providers = await s.Query<TenantProviderBinding>().ToListAsync(ct);
        var features = await s.LoadAsync<FeatureConfigDocument>(
            FeatureConfigDocument.DocumentId, ct);

        var result = Capabilities.CapabilityBindingDocument.Backfill(
            doc, tenantSlug, providers, features);

        if (result.Changed)
        {
            s.Store(result.Document);
            await s.SaveChangesAsync(ct);
        }

        return result;
    }
}
