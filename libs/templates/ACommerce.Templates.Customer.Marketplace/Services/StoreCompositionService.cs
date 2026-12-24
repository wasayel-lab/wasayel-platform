using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Events;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services;

public sealed class StoreCompositionService
{
    private readonly IDocumentStore _store;
    private readonly IDomainEventOutboxFactory? _outboxes;

    public StoreCompositionService(IDocumentStore store) : this(store, null) { }

    public StoreCompositionService(IDocumentStore store, IDomainEventOutboxFactory? outboxes)
    {
        _store = store;
        _outboxes = outboxes;
    }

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
        CancellationToken ct = default,
        string? manifestHash = null,
        string? manifestJson = null)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return CompositionRevisionResult.Fail(CompositionCodes.StoreInvalid);

        await using var s = _store.LightweightSession(slug);
        var ledger = await s.LoadAsync<CompositionLedger>(
                         CompositionLedger.DocumentId, ct)
                     ?? CompositionRevisions.NewLedger(slug);
        var result = CompositionRevisions.CreateDraft(
            ledger, layers, by, at, note, manifestHash, manifestJson);
        if (!result.Ok) return result;

        s.Store(ledger);
        await StageAsync(
            s,
            StoreCompositionEventFactory.DraftCreated(slug, result.Revision!, by, UtcStamp(at)),
            ct);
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
        await StageAsync(
            s,
            StoreCompositionEventFactory.DraftUpdated(
                slug,
                result.Revision!,
                result.Revision!.CreatedBy,
                DateTimeOffset.UtcNow),
            ct);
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

        var previousHead = ledger.HeadRevisionId;
        var result = CompositionRevisions.Publish(ledger, revisionId, by, at);
        if (!result.Ok) return result;

        s.Store(ledger);
        await StageAsync(
            s,
            StoreCompositionEventFactory.Published(
                slug,
                result.Revision!,
                previousHead,
                by,
                UtcStamp(at)),
            ct);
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
        await StageAsync(
            s,
            StoreCompositionEventFactory.RolledBack(
                slug,
                result.Revision!,
                by,
                UtcStamp(at)),
            ct);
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

    private async Task StageAsync<T>(
        IDocumentSession session,
        T domainEvent,
        CancellationToken ct) where T : class, IDomainEvent
    {
        if (_outboxes is null) return;
        await _outboxes.ForSession(session).PublishAsync(domainEvent, ct);
    }

    private static DateTimeOffset UtcStamp(DateTime at) => at.Kind switch
    {
        DateTimeKind.Utc => new DateTimeOffset(at, TimeSpan.Zero),
        DateTimeKind.Local => new DateTimeOffset(at.ToUniversalTime(), TimeSpan.Zero),
        _ => new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc), TimeSpan.Zero)
    };
}
