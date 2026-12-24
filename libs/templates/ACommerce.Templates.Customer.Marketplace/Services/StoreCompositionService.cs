using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services;

public sealed class StoreCompositionService
{
    private readonly IDocumentStore _store;

    public StoreCompositionService(IDocumentStore store) => _store = store;

    public async Task<CompositionLedger> GetLedgerAsync(
        string storeSlug, CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionRevisions.NewLedger(slug);

        await using var q = _store.QuerySession(slug);
        var ledger = await q.LoadAsync<CompositionLedger>(
            CompositionLedger.DocumentId, ct);
        return ledger ?? CompositionRevisions.NewLedger(slug);
    }

    public async Task<IReadOnlyList<CompositionRevision>> ListRevisionsAsync(
        string storeSlug, CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return Array.Empty<CompositionRevision>();

        await using var q = _store.QuerySession(slug);
        var ledger = await q.LoadAsync<CompositionLedger>(
            CompositionLedger.DocumentId, ct);
        return ledger is null
            ? Array.Empty<CompositionRevision>()
            : ledger.OrderedRevisions();
    }

    public async Task<CompositionRevisionResult> CreateDraftAsync(
        string storeSlug,
        IEnumerable<CompositionLayer>? layers,
        string? by,
        DateTime at,
        string? note = null,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionRevisionResult.Fail(CompositionCodes.StoreInvalid);

        await using var s = _store.LightweightSession(slug);
        var ledger = await s.LoadAsync<CompositionLedger>(
                         CompositionLedger.DocumentId, ct)
                     ?? CompositionRevisions.NewLedger(slug);
        var result = CompositionRevisions.CreateDraft(ledger, layers, by, at, note);
        if (!result.Ok) return result;

        s.Store(ledger);
        await s.SaveChangesAsync(ct);
        return result;
    }

    public async Task<CompositionRevisionResult> UpdateDraftAsync(
        string storeSlug,
        string? revisionId,
        IEnumerable<CompositionLayer>? layers,
        string? note = null,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionRevisionResult.Fail(CompositionCodes.StoreInvalid);

        await using var s = _store.LightweightSession(slug);
        var ledger = await s.LoadAsync<CompositionLedger>(
            CompositionLedger.DocumentId, ct);
        if (ledger is null)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotFound);

        var result = CompositionRevisions.UpdateDraft(ledger, revisionId, layers, note);
        if (!result.Ok) return result;

        s.Store(ledger);
        await s.SaveChangesAsync(ct);
        return result;
    }

    public async Task<CompositionPreviewResult> PreviewAsync(
        string storeSlug,
        string? revisionId,
        Guid? sellerId = null,
        string? productId = null,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionPreviewResult.Fail(CompositionCodes.StoreInvalid);

        await using var q = _store.QuerySession(slug);
        var ledger = await q.LoadAsync<CompositionLedger>(
            CompositionLedger.DocumentId, ct);
        if (ledger is null)
            return CompositionPreviewResult.Fail(CompositionCodes.RevisionNotFound);

        return CompositionRevisions.Preview(ledger, revisionId, sellerId, productId);
    }

    public async Task<CompositionRevisionResult> PublishAsync(
        string storeSlug,
        string? revisionId,
        string? by,
        DateTime at,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionRevisionResult.Fail(CompositionCodes.StoreInvalid);

        await using var s = _store.LightweightSession(slug);
        var ledger = await s.LoadAsync<CompositionLedger>(
            CompositionLedger.DocumentId, ct);
        if (ledger is null)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotFound);

        var result = CompositionRevisions.Publish(ledger, revisionId, by, at);
        if (!result.Ok) return result;

        s.Store(ledger);
        await s.SaveChangesAsync(ct);
        return result;
    }

    public async Task<CompositionRevisionResult> RollbackAsync(
        string storeSlug,
        string? targetRevisionId,
        string? by,
        DateTime at,
        string? note = null,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionRevisionResult.Fail(CompositionCodes.StoreInvalid);

        await using var s = _store.LightweightSession(slug);
        var ledger = await s.LoadAsync<CompositionLedger>(
            CompositionLedger.DocumentId, ct);
        if (ledger is null)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotFound);

        var result = CompositionRevisions.Rollback(
            ledger, targetRevisionId, by, at, note);
        if (!result.Ok) return result;

        s.Store(ledger);
        await s.SaveChangesAsync(ct);
        return result;
    }

    public async Task<CompositionResult> CurrentAsync(
        string storeSlug,
        Guid? sellerId = null,
        string? productId = null,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionResult.Fail(
                CompositionCodes.StoreInvalid,
                $"متجر التركيب «{storeSlug}» خارج النمط المغلق.");

        await using var q = _store.QuerySession(slug);
        var ledger = await q.LoadAsync<CompositionLedger>(
                         CompositionLedger.DocumentId, ct)
                     ?? CompositionRevisions.NewLedger(slug);
        return CompositionRevisions.ResolvePublished(ledger, sellerId, productId);
    }
}
