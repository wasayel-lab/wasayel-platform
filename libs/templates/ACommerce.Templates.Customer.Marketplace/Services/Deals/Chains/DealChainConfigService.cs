using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public sealed class DealChainConfigService
{
    readonly IDocumentStore _store;
    readonly TenantFeatureService _features;
    readonly TenantProviderService _providers;

    public DealChainConfigService(
        IDocumentStore store, TenantFeatureService features, TenantProviderService providers)
    {
        _store = store;
        _features = features;
        _providers = providers;
    }

    public async Task<DealChainConfigDocument?> ReadDocumentAsync(
        string tenantSlug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug)) return null;
        try
        {
            await using var s = _store.QuerySession(tenantSlug);
            return await s.LoadAsync<DealChainConfigDocument>(
                DealChainConfigDocument.DocumentId, ct);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[chain] تَعَذَّرَت قِراءَة سِلسِلَة «{tenantSlug}»: {ex.Message}");
            return null;
        }
    }

    public async Task<DealChainConfigDocument> EffectiveDocumentAsync(
        string tenantSlug, string fallbackPattern, CancellationToken ct = default)
    {
        var doc = await ReadDocumentAsync(tenantSlug, ct);
        if (doc is not null && DealChainCatalog.IsKnownPattern(doc.Pattern))
            return doc;

        var pattern = DealChainCatalog.IsKnownPattern(fallbackPattern)
            ? fallbackPattern : "marketplace";
        return new DealChainConfigDocument
        {
            TenantSlug = tenantSlug,
            Pattern = pattern,
            Stages = DealPatternCatalog.For(pattern).StageOrder
                .Select(s => s.ToString()).ToList(),
        };
    }

    public async Task<IReadOnlyList<string>> ActiveShippingAsync(
        string tenantSlug, CancellationToken ct = default)
        => (await _features.ActiveAsync(tenantSlug, FeatureKeys.Shipping, ct))
            .Select(e => e.ProviderSlug)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

    public async Task<DealChainSaveResult> SaveAsync(
        string tenantSlug, DealChainSaveRequest request, string by, CancellationToken ct = default)
    {
        var activeShipping = await ActiveShippingAsync(tenantSlug, ct);
        if (DealChainValidator.Validate(request, activeShipping) is { } refusal)
            return new(false, refusal, "إعدادُ السِلسِلَةِ مَرفوض.");

        var definition = DealPatternCatalog.For(request.Pattern);
        var selected = new HashSet<string>(
            request.Stages.Where(n => Enum.TryParse<DealStage>(n, false, out _)),
            StringComparer.Ordinal);
        var orderedStages = definition.StageOrder
            .Select(s => s.ToString())
            .Where(selected.Contains)
            .ToList();

        var actors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in orderedStages)
            if (request.StageActors.TryGetValue(name, out var actor)
                && DealPatternCatalog.Actors.Contains(actor, StringComparer.Ordinal))
                actors[name] = actor;

        var extras = request.ExtraParties
            .Select(p => new DealChainExtraParty(
                p.Key.Trim().ToLowerInvariant(),
                string.IsNullOrWhiteSpace(p.LabelAr) ? p.LabelEn.Trim() : p.LabelAr.Trim(),
                string.IsNullOrWhiteSpace(p.LabelEn) ? p.LabelAr.Trim() : p.LabelEn.Trim()))
            .ToList();

        var shipping = (request.OperationShippingProvider ?? "").Trim();
        var previewAr = (request.PreviewLabelAr ?? "").Trim();
        var previewEn = (request.PreviewLabelEn ?? "").Trim();

        await using var s = _store.LightweightSession(tenantSlug);
        var doc = await s.LoadAsync<DealChainConfigDocument>(
            DealChainConfigDocument.DocumentId, ct)
            ?? new DealChainConfigDocument { Id = DealChainConfigDocument.DocumentId };

        doc.TenantSlug = tenantSlug;
        doc.Pattern = request.Pattern;
        doc.PreviewLabelAr = previewAr.Length > 0 ? previewAr : "مَعايَنَة عامَّة";
        doc.PreviewLabelEn = previewEn.Length > 0 ? previewEn : "Public preview";
        doc.Stages = orderedStages;
        doc.StageActors = actors;
        doc.ExtraParties = extras;
        doc.OperationShippingProvider = shipping.Length > 0 ? shipping : null;
        doc.UpdatedAt = DateTime.UtcNow;
        doc.UpdatedBy = by;

        s.Store(doc);
        await s.SaveChangesAsync(ct);
        return new(true, null, "تَمَّ حِفظُ السِلسِلَة.");
    }

    public async Task<ResolvedDealChain> ResolveAsync(
        string tenantSlug, string? fallbackPattern = null, CancellationToken ct = default)
    {
        var doc = await ReadDocumentAsync(tenantSlug, ct);
        var entries = await _features.EntriesAsync(tenantSlug, null, ct);
        var payment = await _providers.CurrentAsync(
            tenantSlug, ProviderCapabilities.Payments, ct);
        return DealChainCatalog.Resolve(
            doc, fallbackPattern ?? "marketplace", entries, payment);
    }

    public static string AuditLine(DealChainConfigDocument? doc)
        => doc is null
            ? "chain:none"
            : $"chain:{doc.Pattern}:{string.Join(",", doc.Stages)}:preview={doc.PreviewLabelAr}:parties={doc.ExtraParties.Count}:shipping={doc.OperationShippingProvider}";
}
