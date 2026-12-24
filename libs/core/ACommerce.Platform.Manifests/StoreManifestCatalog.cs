namespace ACommerce.Platform.Manifests;

public sealed record StoreManifestFieldRule(
    string Code,
    bool IsRequired);

public sealed record StoreManifestProviderRule(
    string Slug,
    string SourceCapability,
    string Surface,
    bool IsTenantBindable,
    IReadOnlyList<StoreManifestFieldRule> Fields);

public sealed record StoreManifestCapabilityRule(
    string Key,
    string Cardinality,
    bool ManagedCanonically,
    IReadOnlyList<StoreManifestProviderRule> Providers);

public sealed record StoreManifestPatternRule(
    string Key,
    IReadOnlyList<string> Stages,
    IReadOnlyDictionary<string, string> DefaultActors);

public sealed record StoreManifestVariantSlotRule(
    string Key,
    IReadOnlyList<string> Values);

public sealed class StoreManifestCatalog
{
    public const string CardinalitySingle = "single";
    public const string CardinalityPerOperation = "per_operation";
    public const string CardinalityFanout = "fanout";

    public StoreManifestCatalog(
        IReadOnlyDictionary<string, StoreManifestCapabilityRule> capabilities,
        IReadOnlyDictionary<string, StoreManifestPatternRule> patterns,
        IReadOnlyList<string> actors,
        IReadOnlyDictionary<string, int> contentSlots,
        IReadOnlyList<string> tokenKeys,
        IReadOnlyDictionary<string, StoreManifestVariantSlotRule> variantSlots)
    {
        Capabilities = capabilities;
        Patterns = patterns;
        Actors = actors;
        ContentSlots = contentSlots;
        TokenKeys = tokenKeys;
        VariantSlots = variantSlots;
    }

    public IReadOnlyDictionary<string, StoreManifestCapabilityRule> Capabilities { get; }
    public IReadOnlyDictionary<string, StoreManifestPatternRule> Patterns { get; }
    public IReadOnlyList<string> Actors { get; }
    public IReadOnlyDictionary<string, int> ContentSlots { get; }
    public IReadOnlyList<string> TokenKeys { get; }
    public IReadOnlyDictionary<string, StoreManifestVariantSlotRule> VariantSlots { get; }
}
