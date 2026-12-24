using ACommerce.Kit.Theme;
using ACommerce.Platform.Manifests;
using ACommerce.Templates.Customer.Marketplace.Services.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

namespace ACommerce.Templates.Customer.Marketplace.Services.Manifests;

public static class StoreManifestCatalogFactory
{
    private static readonly Lazy<StoreManifestCatalog> Cached =
        new(Build, LazyThreadSafetyMode.ExecutionAndPublication);

    public static StoreManifestCatalog Current => Cached.Value;

    private static StoreManifestCatalog Build()
    {
        var capabilities = CapabilityCatalog.All.ToDictionary(
            c => c.Key,
            c => new StoreManifestCapabilityRule(
                c.Key,
                c.Cardinality switch
                {
                    CapabilityCardinality.Single => StoreManifestCatalog.CardinalitySingle,
                    CapabilityCardinality.PerOperation => StoreManifestCatalog.CardinalityPerOperation,
                    _ => StoreManifestCatalog.CardinalityFanout
                },
                c.ManagedCanonically,
                c.Providers.Select(p => new StoreManifestProviderRule(
                    p.Slug,
                    p.SourceCapability,
                    p.Surface == CapabilityBindingSurface.Feature
                        ? "feature" : "tenant_provider",
                    p.IsTenantBindable,
                    p.Fields.Select(f => new StoreManifestFieldRule(f.Code, f.IsRequired)).ToList())).ToList()),
            StringComparer.Ordinal);

        var patterns = DealPatternCatalog.Patterns.ToDictionary(
            pair => pair.Key,
            pair => new StoreManifestPatternRule(
                pair.Key,
                pair.Value.StageOrder.Select(s => s.ToString()).ToList(),
                DealPatternCatalog.DefaultActors.ToDictionary(
                    d => d.Key.ToString(), d => d.Value, StringComparer.Ordinal)),
            StringComparer.Ordinal);

        var contentSlots = CompositionContentCatalog.All
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        var tokenKeys = ThemeTokenCatalog.All.Select(t => t.Key).ToList();

        var variantSlots = ThemeVariantCatalog.All.ToDictionary(
            slot => slot.Key,
            slot => new StoreManifestVariantSlotRule(
                slot.Key, slot.Values.Select(v => v.Value).ToList()),
            StringComparer.Ordinal);

        return new StoreManifestCatalog(
            capabilities,
            patterns,
            DealPatternCatalog.Actors,
            contentSlots,
            tokenKeys,
            variantSlots);
    }
}
