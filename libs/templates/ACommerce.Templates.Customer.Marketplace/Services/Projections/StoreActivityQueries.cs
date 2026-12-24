using ACommerce.Templates.Customer.Marketplace.Services.ReadModels;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Projections;

public sealed class StoreActivityQueries
{
    private readonly IDocumentStore _store;

    public StoreActivityQueries(IDocumentStore store) => _store = store;

    public async Task<StoreActivityReadModel?> GetAsync(
        string storeSlug,
        CancellationToken ct = default)
    {
        var slug = ScopeRef.NormalizeSlug(storeSlug);
        if (!ScopeRef.IsValidSlug(slug))
            return null;

        await using var query = _store.QuerySession(slug);
        return await query.LoadAsync<StoreActivityReadModel>(
            StoreActivityReadModel.DocumentId,
            ct);
    }
}
