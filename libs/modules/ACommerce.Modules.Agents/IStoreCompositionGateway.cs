using ACommerce.Modules.Composition;

namespace ACommerce.Modules.Agents;

public interface IStoreCompositionGateway
{
    Task<CompositionLedger> GetLedgerAsync(
        string storeSlug, CancellationToken ct = default);

    Task<CompositionPreviewResult> PreviewAsync(
        string storeSlug,
        string? revisionId,
        Guid? sellerId = null,
        string? productId = null,
        CancellationToken ct = default);

    Task<CompositionRevisionResult> PublishAsync(
        string storeSlug,
        string? revisionId,
        string? by,
        DateTime at,
        CancellationToken ct = default);

    Task<CompositionRevisionResult> RollbackAsync(
        string storeSlug,
        string? targetRevisionId,
        string? by,
        DateTime at,
        string? note = null,
        CancellationToken ct = default);

    Task<CompositionResult> CurrentAsync(
        string storeSlug,
        Guid? sellerId = null,
        string? productId = null,
        CancellationToken ct = default);
}
