using ACommerce.Platform.Providers;
using ACommerce.Modules.Capabilities;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features;

public sealed record FeatureBindResult(
    bool Ok, string? RefusalCode, string Message, FeatureBindingEntry? Entry);

public enum ShippingResolutionStatus
{
    Ok,
    None,
    Ambiguous,
    NotActive
}

public sealed record ShippingResolution(
    ShippingResolutionStatus Status,
    FeatureBindingEntry? Entry,
    IReadOnlyList<FeatureBindingEntry> Active);

public sealed class TenantFeatureService
{
    private readonly IDocumentStore _store;

    public TenantFeatureService(IDocumentStore store) => _store = store;

    public async Task<FeatureConfigDocument> ReadAsync(
        string tenantSlug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug))
            return new FeatureConfigDocument();

        try
        {
            await using var s = _store.QuerySession(tenantSlug);
            var unified = await s.LoadAsync<CapabilityBindingDocument>(
                CapabilityBindingDocument.DocumentId, ct);
            var doc = new FeatureConfigDocument
            {
                Id = FeatureConfigDocument.DocumentId,
                TenantSlug = tenantSlug,
            };
            if (unified is null) return doc;

            foreach (var entry in unified.ForSurface(CapabilityBindingSurface.Feature))
            {
                var featureEntry = entry.ToFeature();
                doc.Entries[FeatureConfigDocument.EntryKey(
                    featureEntry.FeatureKey, featureEntry.ProviderSlug)] = featureEntry;
            }
            return doc;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[features] تَعَذَّرَت قِراءَة مَيزات «{tenantSlug}»: {ex.Message}");
            return new FeatureConfigDocument { TenantSlug = tenantSlug };
        }
    }

    public async Task<IReadOnlyList<FeatureBindingEntry>> EntriesAsync(
        string tenantSlug, string? featureKey = null, CancellationToken ct = default)
    {
        var doc = await ReadAsync(tenantSlug, ct);
        return doc.Entries.Values
            .Where(e => featureKey is null || e.FeatureKey == featureKey)
            .OrderBy(e => e.FeatureKey, StringComparer.Ordinal)
            .ThenBy(e => e.ProviderSlug, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<FeatureBindingEntry>> ActiveAsync(
        string tenantSlug, string featureKey, CancellationToken ct = default)
    {
        var rows = await EntriesAsync(tenantSlug, featureKey, ct);
        return rows.Where(e => e.IsActive).ToList();
    }

    public static FeatureBindingEntry? FindEntry(
        FeatureConfigDocument doc, string featureKey, string providerSlug)
        => doc.Entries.TryGetValue(FeatureConfigDocument.EntryKey(featureKey, providerSlug), out var e)
            ? e
            : null;

    public async Task<FeatureBindResult> BindProviderAsync(
        string tenantSlug,
        FeatureBindSurface.Read read,
        string by,
        IReadOnlyList<ProviderFieldDefinition>? declaredFields = null,
        CancellationToken ct = default)
    {
        if (read.RefusalCode is not null)
            return new(false, read.RefusalCode, "رَبطٌ مَرفوض.", null);
        if (read.Feature is null || read.Provider is null)
            return new(false, FeatureBindSurface.ProviderUnknown, "مَيزَةٌ أَو مُزَوِّدٌ غَيرُ مَعروف.", null);

        var feature = read.Feature;
        var provider = read.Provider;
        var now = DateTime.UtcNow;

        await using var s = _store.LightweightSession(tenantSlug);
        var unified = await s.LoadAsync<CapabilityBindingDocument>(
            CapabilityBindingDocument.DocumentId, ct)
            ?? new CapabilityBindingDocument { TenantSlug = tenantSlug };
        unified.TenantSlug = tenantSlug;

        if (feature.Cardinality == FeatureCardinality.Single)
        {
            foreach (var other in unified.FeaturesFor(feature.Key)
                         .Where(e => e.ProviderSlug != provider.Slug && e.IsActive)
                         .ToList())
            {
                other.Status = CapabilityBindingStatuses.Revoked;
                other.RevokedAt = now;
            }
        }

        var entry = unified.FindFeature(feature.Key, provider.Slug);
        if (entry is null)
        {
            entry = new CapabilityBindingEntry
            {
                CapabilityKey = CapabilityCatalog.CanonicalKey(feature.Key),
                SourceCapability = feature.Key,
                ProviderSlug = provider.Slug,
                Surface = CapabilityBindingSurface.Feature,
            };
        }

        entry.Status = CapabilityBindingStatuses.Active;
        entry.BoundAt = now;
        entry.BoundBy = by;
        entry.RevokedAt = null;
        entry.Values = CapabilityBindingEntry.CloneValues(
            read.Values.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
        unified.Upsert(entry);

        s.Store(unified);
        await s.SaveChangesAsync(ct);
        return new(true, null, "تَمَّ الرَبط.", entry.ToFeature());
    }

    public async Task<FeatureBindingEntry?> RevokeAsync(
        string tenantSlug, string featureKey, string providerSlug, CancellationToken ct = default)
    {
        if (FeatureCatalog.Find(featureKey) is null || string.IsNullOrWhiteSpace(providerSlug))
            return null;

        await using var s = _store.LightweightSession(tenantSlug);
        var unified = await s.LoadAsync<CapabilityBindingDocument>(
            CapabilityBindingDocument.DocumentId, ct);
        var entry = unified?.FindFeature(featureKey, providerSlug);
        if (unified is null || entry is null || !(entry.IsActive || entry.IsPending))
            return null;

        entry.Status = CapabilityBindingStatuses.Revoked;
        entry.RevokedAt = DateTime.UtcNow;
        unified.TenantSlug = tenantSlug;
        s.Store(unified);
        await s.SaveChangesAsync(ct);
        return entry.ToFeature();
    }

    public async Task<FeatureBindResult> ApplySelectionsAsync(
        string tenantSlug,
        IReadOnlyList<(string FeatureKey, IReadOnlyList<string> ProviderSlugs)> selections,
        string by,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await using var s = _store.LightweightSession(tenantSlug);
        var unified = await s.LoadAsync<CapabilityBindingDocument>(
            CapabilityBindingDocument.DocumentId, ct)
            ?? new CapabilityBindingDocument { TenantSlug = tenantSlug };
        unified.TenantSlug = tenantSlug;

        foreach (var (featureKey, providerSlugs) in selections)
        {
            var feature = FeatureCatalog.Find(featureKey);
            if (feature is null || feature.ManagedCanonically)
                return new(false, FeatureBindSurface.FeatureUnknown,
                    "المَيزَةُ غَيرُ قابِلَةٍ لِلضَبطِ مِنَ الوَكيل.", null);

            var wanted = providerSlugs.Distinct(StringComparer.Ordinal).ToList();
            foreach (var slug in wanted)
            {
                if (FeatureCatalog.FindProvider(featureKey, slug) is not { } provider)
                    return new(false, FeatureBindSurface.ProviderUnknown,
                        $"المُزَوِّدُ «{slug}» لا يَتبَعُ المَيزَةَ «{featureKey}».", null);

                if (feature.Cardinality == FeatureCardinality.Single && wanted.Count > 1)
                    return new(false, FeatureBindSurface.PaymentManagedCanonically,
                        "هذِه المَيزَةُ تَقبَلُ مُزَوِّداً واحِداً فَقَط.", null);

                var entry = unified.FindFeature(featureKey, slug);
                var isNew = entry is null;
                if (entry is null)
                {
                    entry = new CapabilityBindingEntry
                    {
                        CapabilityKey = CapabilityCatalog.CanonicalKey(featureKey),
                        SourceCapability = featureKey,
                        ProviderSlug = slug,
                        Surface = CapabilityBindingSurface.Feature,
                    };
                    unified.Upsert(entry);
                }

                if (!isNew && entry.IsActive) continue;

                entry.Status = provider.Fields.Any(f => f.IsRequired)
                    ? CapabilityBindingStatuses.Pending
                    : CapabilityBindingStatuses.Active;
                entry.BoundAt = now;
                entry.BoundBy = by;
                entry.RevokedAt = null;
            }

            foreach (var other in unified.FeaturesFor(featureKey)
                         .Where(e => !wanted.Contains(e.ProviderSlug, StringComparer.Ordinal) &&
                                     (e.IsActive || e.IsPending))
                         .ToList())
            {
                other.Status = CapabilityBindingStatuses.Revoked;
                other.RevokedAt = now;
            }
        }

        s.Store(unified);
        await s.SaveChangesAsync(ct);
        return new(true, null, "تَمَّ حِفظُ اختِيارِ المَيَزاتِ.", null);
    }

    public static ShippingResolution ResolveShipping(
        IEnumerable<FeatureBindingEntry> entries, string? selectedProviderSlug)
    {
        var active = entries
            .Where(e => e.FeatureKey == FeatureKeys.Shipping && e.IsActive)
            .OrderBy(e => e.ProviderSlug, StringComparer.Ordinal)
            .ToList();

        if (string.IsNullOrWhiteSpace(selectedProviderSlug))
        {
            if (active.Count == 0) return new(ShippingResolutionStatus.None, null, active);
            if (active.Count > 1) return new(ShippingResolutionStatus.Ambiguous, null, active);
            return new(ShippingResolutionStatus.Ok, active[0], active);
        }

        var chosen = active.FirstOrDefault(e =>
            string.Equals(e.ProviderSlug, selectedProviderSlug, StringComparison.Ordinal));
        return chosen is null
            ? new(ShippingResolutionStatus.NotActive, null, active)
            : new(ShippingResolutionStatus.Ok, chosen, active);
    }

    public async Task<ShippingResolution> ResolveShippingAsync(
        string tenantSlug, string? selectedProviderSlug, CancellationToken ct = default)
    {
        var rows = await EntriesAsync(tenantSlug, FeatureKeys.Shipping, ct);
        return ResolveShipping(rows, selectedProviderSlug);
    }

    public static string? Unseal(
        FeatureBindingEntry entry, string fieldCode, ProviderVault vault, string tenantSlug)
    {
        if (!entry.Values.TryGetValue(fieldCode, out var value)) return null;
        return value.IsSealed
            ? value.Unseal(vault, FeatureBindSurface.AadFor(
                tenantSlug, entry.FeatureKey, entry.ProviderSlug, fieldCode))
            : value.Plain;
    }
}
