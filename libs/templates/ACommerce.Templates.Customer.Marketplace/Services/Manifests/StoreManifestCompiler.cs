using ACommerce.Platform.Manifests;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

namespace ACommerce.Templates.Customer.Marketplace.Services.Manifests;

public sealed record StoreManifestCapabilitySelection(
    string CapabilityKey,
    IReadOnlyList<string> ProviderSlugs);

public sealed record CompiledStoreManifest(
    StoreManifestDocument Manifest,
    string CanonicalJson,
    string Hash,
    IReadOnlyList<CompositionLayer> Layers,
    DealChainSaveRequest Chain,
    IReadOnlyList<StoreManifestCapabilitySelection> Capabilities);

public sealed record StoreManifestCompilationResult(
    bool Ok,
    CompiledStoreManifest? Value,
    IReadOnlyList<StoreManifestViolation> Violations)
{
    public static StoreManifestCompilationResult Success(CompiledStoreManifest value) =>
        new(true, value, Array.Empty<StoreManifestViolation>());

    public static StoreManifestCompilationResult Fail(IReadOnlyList<StoreManifestViolation> violations) =>
        new(false, null, violations);
}

public static class StoreManifestCompiler
{
    public static StoreManifestCompilationResult Compile(StoreManifestValidationResult validation)
    {
        ArgumentNullException.ThrowIfNull(validation);
        if (!validation.Ok || validation.Manifest is null)
            return StoreManifestCompilationResult.Fail(validation.Violations);

        return Compile(validation.Manifest);
    }

    public static StoreManifestCompilationResult Compile(StoreManifestDocument manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var slug = manifest.Store.Slug;
        var layers = new List<CompositionLayer>(manifest.Composition.Layers.Count);
        foreach (var source in manifest.Composition.Layers)
        {
            var layerRef = source.Kind switch
            {
                "store" => CompositionLayerRef.StoreLayer(slug),
                "seller" => CompositionLayerRef.SellerLayer(slug, Guid.Parse(source.SellerId!)),
                "product" => CompositionLayerRef.ProductLayer(
                    slug,
                    source.ProductId!,
                    string.IsNullOrEmpty(source.SellerId) ? null : Guid.Parse(source.SellerId)),
                _ => null
            };
            if (layerRef is null)
                return StoreManifestCompilationResult.Fail(new[]
                {
                    new StoreManifestViolation(
                        ManifestCodes.LayerInvalid, "$.composition.layers",
                        $"Unsupported layer kind «{source.Kind}».")
                });

            var layer = new CompositionLayer
            {
                Ref = layerRef,
                Tokens = new Dictionary<string, string>(
                    source.Tokens ?? [], StringComparer.Ordinal),
                Variants = new Dictionary<string, string>(
                    source.Variants ?? [], StringComparer.Ordinal),
                Content = new Dictionary<string, string>(
                    source.Content ?? [], StringComparer.Ordinal),
                Schema = (source.Schema ?? new Dictionary<string, StoreManifestField>())
                    .ToDictionary(
                        pair => pair.Key,
                        pair => new CompositionFieldSpec(
                            pair.Key,
                            pair.Value.Label,
                            ParseKind(pair.Value.Kind),
                            pair.Value.Required,
                            pair.Value.Options?.ToArray()),
                        StringComparer.Ordinal)
            };
            layers.Add(layer);
        }

        var compositionViolations = CompositionRevisionValidator.Validate(slug, layers);
        if (compositionViolations.Count > 0)
            return StoreManifestCompilationResult.Fail(compositionViolations
                .Select(v => new StoreManifestViolation(v.Code, "$.composition", v.Message))
                .ToList());

        var definition = Deals.DealPatternCatalog.For(manifest.Chain.Pattern);
        var requestedStages = manifest.Chain.Stages.ToHashSet(StringComparer.Ordinal);
        var orderedStages = definition.StageOrder
            .Select(s => s.ToString())
            .Where(requestedStages.Contains)
            .ToList();
        var actors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stage, actor) in manifest.Chain.StageActors)
            actors[stage] = actor;

        var chain = new DealChainSaveRequest(
            manifest.Chain.Pattern,
            manifest.Chain.PreviewLabelAr,
            manifest.Chain.PreviewLabelEn,
            orderedStages,
            actors,
            manifest.Chain.ExtraParties
                .Select(p => new DealChainExtraParty(p.Key, p.LabelAr, p.LabelEn))
                .ToList(),
            string.IsNullOrWhiteSpace(manifest.Chain.OperationShippingProvider)
                ? null
                : manifest.Chain.OperationShippingProvider);

        var capabilities = manifest.Capabilities
            .Select(c => new StoreManifestCapabilitySelection(
                c.Key,
                c.Providers.Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList()))
            .OrderBy(c => c.CapabilityKey, StringComparer.Ordinal)
            .ToList();

        var canonical = StoreManifestCanonicalizer.Canonicalize(manifest);
        var compiled = new CompiledStoreManifest(
            manifest,
            canonical,
            StoreManifestCanonicalizer.HashJson(canonical),
            layers,
            chain,
            capabilities);
        return StoreManifestCompilationResult.Success(compiled);
    }

    private static CompositionFieldKind ParseKind(string kind) => kind switch
    {
        "text" => CompositionFieldKind.Text,
        "longText" => CompositionFieldKind.LongText,
        "number" => CompositionFieldKind.Number,
        "boolean" => CompositionFieldKind.Boolean,
        "singleSelect" => CompositionFieldKind.SingleSelect,
        "multiSelect" => CompositionFieldKind.MultiSelect,
        "date" => CompositionFieldKind.Date,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown field kind.")
    };
}
