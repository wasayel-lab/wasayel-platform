using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services;

public sealed class CapabilityBindingService
{
    private readonly IDocumentStore _store;

    public CapabilityBindingService(IDocumentStore store) => _store = store;

    public async Task<ACommerce.Modules.Capabilities.CapabilityBindingDocument> ReadAsync(
        string tenantSlug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug))
            return new ACommerce.Modules.Capabilities.CapabilityBindingDocument();

        await using var s = _store.QuerySession(tenantSlug);
        return await s.LoadAsync<ACommerce.Modules.Capabilities.CapabilityBindingDocument>(
            ACommerce.Modules.Capabilities.CapabilityBindingDocument.DocumentId, ct)
            ?? new ACommerce.Modules.Capabilities.CapabilityBindingDocument { TenantSlug = tenantSlug };
    }

    public async Task<ACommerce.Modules.Capabilities.CapabilityBindingBackfill> BackfillAsync(
        string tenantSlug, CancellationToken ct = default)
    {
        await using var s = _store.LightweightSession(tenantSlug);
        var doc = await s.LoadAsync<ACommerce.Modules.Capabilities.CapabilityBindingDocument>(
            ACommerce.Modules.Capabilities.CapabilityBindingDocument.DocumentId, ct)
            ?? new ACommerce.Modules.Capabilities.CapabilityBindingDocument { TenantSlug = tenantSlug };
        var providers = await s.Query<TenantProviderBinding>().ToListAsync(ct);
        var features = await s.LoadAsync<FeatureConfigDocument>(
            FeatureConfigDocument.DocumentId, ct);

        var result = ACommerce.Modules.Capabilities.CapabilityBindingDocument.Backfill(
            doc, tenantSlug, providers, features);

        if (result.Changed)
        {
            s.Store(result.Document);
            await s.SaveChangesAsync(ct);
        }

        return result;
    }
}
