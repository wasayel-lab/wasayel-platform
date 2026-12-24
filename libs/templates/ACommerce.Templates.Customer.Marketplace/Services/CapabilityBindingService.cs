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
}
