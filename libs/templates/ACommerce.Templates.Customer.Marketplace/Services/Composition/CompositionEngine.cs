using ACommerce.Kit.Theme;

namespace ACommerce.Templates.Customer.Marketplace.Services.Composition;

public static class CompositionEngine
{
    public static CompositionResult Resolve(
        IEnumerable<CompositionLayer>? layers,
        string? storeSlug,
        Guid? sellerId = null,
        string? productId = null,
        string? revisionId = null)
    {
        var store = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(store))
            return CompositionResult.Fail(
                CompositionCodes.StoreInvalid,
                $"متجر التركيب «{storeSlug}» خارج النمط المغلق.");

        var product = CompositionScopeRules.NormalizeProductId(productId);
        if (product.Length > 0 && !CompositionScopeRules.IsValidProductId(product))
            return CompositionResult.Fail(
                CompositionCodes.LayerInvalid,
                $"معرّف المنتج «{productId}» خارج النمط المغلق.");

        var all = layers?.ToList() ?? new List<CompositionLayer>();
        var layerViolations = new List<CompositionViolation>();
        foreach (var layer in all)
            layerViolations.AddRange(CompositionLayerValidator.ValidateLayer(layer));
        if (layerViolations.Count > 0)
            return CompositionResult.Fail(layerViolations);

        var selected = all
            .Where(l => Applies(l.Ref, store, sellerId, product))
            .OrderBy(l => l.Ref.Rank)
            .ThenBy(l => l.Ref.Key, StringComparer.Ordinal)
            .ToList();

        var theme = ThemeCatalog.Default;
        var content = new Dictionary<string, string>(StringComparer.Ordinal);
        var schema = new Dictionary<string, CompositionFieldSpec>(StringComparer.Ordinal);
        var applied = new List<string>();

        foreach (var layer in selected)
        {
            if (!layer.HasOverrides) continue;
            applied.Add(layer.Ref.Key);

            if (layer.Tokens.Count > 0 || layer.Variants.Count > 0)
            {
                var overlay = new ThemeDefinition
                {
                    Slug = "composition_overlay",
                    Label = new ThemeLabel("طبقة تركيب"),
                    Tokens = layer.Tokens.ToDictionary(
                        p => p.Key, p => (p.Value ?? "").Trim(), StringComparer.Ordinal),
                    Variants = layer.Variants.ToDictionary(
                        p => p.Key, p => (p.Value ?? "").Trim(), StringComparer.Ordinal)
                };
                theme = EffectiveTheme.Compose(theme, overlay);
            }

            foreach (var (key, value) in layer.Content)
                content[key] = (value ?? "").Trim();

            foreach (var (key, spec) in layer.Schema)
                schema[key] = spec.Copy();
        }

        var full = new ThemeDefinition
        {
            Slug = "composition",
            Label = new ThemeLabel("تركيب"),
            Tokens = new Dictionary<string, string>(theme.Values, StringComparer.Ordinal),
            Variants = new Dictionary<string, string>(theme.Variants, StringComparer.Ordinal)
        };
        var composedViolations = ThemeDefinitionValidator.ValidateTenantDefinition(full);
        if (composedViolations.Count > 0)
            return CompositionResult.Fail(composedViolations
                .Select(v => new CompositionViolation(v.Code, v.MessageAr))
                .ToList());

        var snapshot = new ComposedStorefront(
            store,
            revisionId,
            theme,
            content,
            schema,
            applied);
        return CompositionResult.Success(snapshot);
    }

    private static bool Applies(
        CompositionLayerRef r, string store, Guid? sellerId, string product)
    {
        var layerStore = CompositionLayerRef.NormalizeSlug(r.StoreSlug);
        return r.Kind switch
        {
            CompositionLayerKind.Platform => true,
            CompositionLayerKind.Store =>
                string.Equals(layerStore, store, StringComparison.Ordinal),
            CompositionLayerKind.Seller =>
                string.Equals(layerStore, store, StringComparison.Ordinal)
                && sellerId is { } sid && sid != Guid.Empty
                && r.SellerId == sid,
            CompositionLayerKind.Product =>
                string.Equals(layerStore, store, StringComparison.Ordinal)
                && product.Length > 0
                && string.Equals(
                    CompositionScopeRules.NormalizeProductId(r.ProductId),
                    product, StringComparison.Ordinal)
                && (r.SellerId is null
                    || (sellerId is { } psid && r.SellerId == psid)),
            _ => false
        };
    }
}
