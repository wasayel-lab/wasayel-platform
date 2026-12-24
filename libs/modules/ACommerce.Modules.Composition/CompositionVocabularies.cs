using System.Text.RegularExpressions;
using ACommerce.Kit.Theme;

namespace ACommerce.Modules.Composition;

public static class CompositionScopeRules
{
    private static readonly Regex StoreSlugPattern =
        new("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ProductIdPattern =
        new("^[a-z0-9][a-z0-9._-]{0,127}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string NormalizeProductId(string? productId) =>
        (productId ?? "").Trim().ToLowerInvariant();

    public static bool IsValidSlug(string? slug)
    {
        var normalized = CompositionLayerRef.NormalizeSlug(slug);
        return normalized.Length > 0 && StoreSlugPattern.IsMatch(normalized);
    }

    public static bool IsValidProductId(string? productId)
    {
        var normalized = NormalizeProductId(productId);
        return normalized.Length > 0 && ProductIdPattern.IsMatch(normalized);
    }

    public static bool IsValidLayerRef(CompositionLayerRef? r)
    {
        if (r is null) return false;
        if (!Enum.IsDefined(r.Kind)) return false;

        var slug = CompositionLayerRef.NormalizeSlug(r.StoreSlug);
        if (r.Kind == CompositionLayerKind.Platform)
            return string.IsNullOrEmpty(r.StoreSlug) && r.SellerId is null && r.ProductId is null;

        if (!IsValidSlug(slug)) return false;

        return r.Kind switch
        {
            CompositionLayerKind.Store =>
                r.SellerId is null && r.ProductId is null,
            CompositionLayerKind.Seller =>
                r.SellerId is { } sellerId && sellerId != Guid.Empty
                && r.ProductId is null,
            CompositionLayerKind.Product =>
                IsValidProductId(r.ProductId)
                && (r.SellerId is null || r.SellerId.Value != Guid.Empty),
            _ => false
        };
    }

    public static bool IsValidForStore(CompositionLayerRef? r, string? storeSlug)
    {
        if (!IsValidLayerRef(r)) return false;
        var store = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!IsValidSlug(store)) return false;
        if (r!.Kind == CompositionLayerKind.Platform) return false;
        return string.Equals(
            CompositionLayerRef.NormalizeSlug(r.StoreSlug),
            store, StringComparison.Ordinal);
    }
}

public static class CompositionContentCatalog
{
    private static readonly IReadOnlyDictionary<string, int> Slots =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["hero.title"] = 120,
            ["hero.subtitle"] = 240,
            ["hero.ctaLabel"] = 40,
            ["announcement.text"] = 240,
            ["store.description"] = 1000,
            ["store.contactNote"] = 400,
            ["seller.tagline"] = 160,
            ["product.badgeLabel"] = 40,
            ["product.ctaLabel"] = 40
        };

    public static IReadOnlyDictionary<string, int> All => Slots;

    public static bool Contains(string? key) =>
        !string.IsNullOrEmpty(key) && Slots.ContainsKey(key);

    public static int MaxLength(string key) => Slots[key];

    public static bool IsPlainText(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        foreach (var ch in value)
        {
            if (ch is '<' or '>' or '{' or '}' or '\0') return false;
            if (ch < 0x20 && ch is not ('\n' or '\t')) return false;
        }
        var lowered = value.ToLowerInvariant();
        return !lowered.Contains("javascript:", StringComparison.Ordinal)
            && !lowered.Contains("vbscript:", StringComparison.Ordinal)
            && !lowered.Contains("expression(", StringComparison.Ordinal)
            && !lowered.Contains("url(", StringComparison.Ordinal);
    }

    public static CompositionViolation? Validate(string key, string? value)
    {
        if (!Slots.TryGetValue(key, out var max))
            return new(CompositionCodes.ContentKeyOutOfVocabulary,
                $"مفتاح المحتوى «{key}» خارج معجم التركيب المغلق.");

        if (string.IsNullOrWhiteSpace(value))
            return new(CompositionCodes.ContentValueInvalid,
                $"قيمة المحتوى للمفتاح «{key}» فارغة — النصّ العاديّ مطلوب.");

        var trimmed = value.Trim();
        if (trimmed.Length > max)
            return new(CompositionCodes.ContentTooLong,
                $"قيمة المحتوى للمفتاح «{key}» أطول من الحدّ {max}.");

        if (!IsPlainText(trimmed))
            return new(CompositionCodes.ContentValueInvalid,
                $"قيمة المحتوى للمفتاح «{key}» تحمل وسماً أو نصاً غير مسموح.");

        return null;
    }
}

public static class CompositionSchemaRules
{
    public const int MaxFieldsPerLayer = 100;
    public const int MaxLabelLength = 80;
    public const int MaxOptions = 50;
    public const int MaxOptionLength = 64;

    private static readonly Regex FieldKeyPattern =
        new("^[a-z][a-z0-9_]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValidFieldKey(string? key) =>
        !string.IsNullOrEmpty(key) && FieldKeyPattern.IsMatch(key);

    private static bool IsPlainLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        foreach (var ch in value)
        {
            if (ch is '<' or '>' or '{' or '}' or '\0') return false;
            if (ch < 0x20 && ch != '\t') return false;
        }
        return true;
    }

    public static void Validate(
        string mapKey, CompositionFieldSpec? spec, List<CompositionViolation> violations)
    {
        if (spec is null)
        {
            violations.Add(new(CompositionCodes.SchemaKeyInvalid,
                $"الحقل «{mapKey}» بلا تعريف."));
            return;
        }

        if (!IsValidFieldKey(mapKey))
            violations.Add(new(CompositionCodes.SchemaKeyInvalid,
                $"مفتاح الحقل «{mapKey}» خارج النمط المغلق للحقول."));

        if (!string.Equals(spec.Key, mapKey, StringComparison.Ordinal))
            violations.Add(new(CompositionCodes.SchemaKeyMismatch,
                $"الحقل «{mapKey}» يحمل مفتاحاً مختلفاً: «{spec.Key}»."));

        if (!Enum.IsDefined(spec.Kind))
            violations.Add(new(CompositionCodes.SchemaKindOutOfVocabulary,
                $"نوع الحقل «{mapKey}» خارج معجم الأنواع المغلق."));

        if (!IsPlainLabel(spec.Label))
            violations.Add(new(CompositionCodes.SchemaLabelInvalid,
                $"تسمية الحقل «{mapKey}» فارغة أو تحمل وسماً."));

        if (spec.Label is not null && spec.Label.Trim().Length > MaxLabelLength)
            violations.Add(new(CompositionCodes.SchemaLabelTooLong,
                $"تسمية الحقل «{mapKey}» أطول من الحدّ {MaxLabelLength}."));

        var requiresOptions =
            spec.Kind is CompositionFieldKind.SingleSelect or CompositionFieldKind.MultiSelect;
        var options = spec.Options;

        if (requiresOptions && (options is null || options.Count == 0))
        {
            violations.Add(new(CompositionCodes.SchemaOptionsRequired,
                $"الحقل «{mapKey}» من نوع قائمة ويحتاج خيارات على الأقل."));
        }
        else if (!requiresOptions && options is { Count: > 0 })
        {
            violations.Add(new(CompositionCodes.SchemaOptionsNotAllowed,
                $"الحقل «{mapKey}» ليس قائمة فلا يقبل خيارات."));
        }

        if (options is null || options.Count == 0) return;

        if (options.Count > MaxOptions)
            violations.Add(new(CompositionCodes.SchemaTooManyOptions,
                $"الحقل «{mapKey}» يتجاوز الحدّ {MaxOptions} خياراً."));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in options)
        {
            var option = (raw ?? "").Trim();
            if (!IsPlainLabel(option) || option.Length > MaxOptionLength)
            {
                violations.Add(new(CompositionCodes.SchemaOptionInvalid,
                    $"خيار في الحقل «{mapKey}» فارغ أو طويل أو يحمل وسماً."));
                continue;
            }

            if (!seen.Add(option))
                violations.Add(new(CompositionCodes.SchemaOptionDuplicate,
                    $"الخيار «{option}» مكرّر في الحقل «{mapKey}»."));
        }
    }
}

public static class CompositionLayerValidator
{
    public static IReadOnlyList<CompositionViolation> ValidateLayer(CompositionLayer? layer)
    {
        var violations = new List<CompositionViolation>();
        if (layer is null)
        {
            violations.Add(new(CompositionCodes.LayerInvalid, "طبقة التركيب فارغة."));
            return violations;
        }

        if (layer.Ref is null || !CompositionScopeRules.IsValidLayerRef(layer.Ref))
        {
            violations.Add(new(CompositionCodes.LayerInvalid,
                "مرجع طبقة التركيب خارج النطاق المغلق."));
        }

        ValidateTheme(layer, violations);
        ValidateContent(layer, violations);
        ValidateSchema(layer, violations);
        return violations;
    }

    public static bool IsValidLayer(CompositionLayer? layer) => ValidateLayer(layer).Count == 0;

    private static void ValidateTheme(
        CompositionLayer layer, List<CompositionViolation> violations)
    {
        var tokens = layer.Tokens ?? new Dictionary<string, string>();
        var variants = layer.Variants ?? new Dictionary<string, string>();
        if (tokens.Count == 0 && variants.Count == 0) return;

        var safeTokens = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in tokens)
        {
            if (string.IsNullOrEmpty(key))
            {
                violations.Add(new(CompositionCodes.LayerInvalid,
                    "رمز في الطبقة بلا مفتاح."));
                continue;
            }
            safeTokens[key] = value ?? "";
        }

        var safeVariants = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in variants)
        {
            if (string.IsNullOrEmpty(key))
            {
                violations.Add(new(CompositionCodes.LayerInvalid,
                    "متغيّر في الطبقة بلا مفتاح."));
                continue;
            }
            safeVariants[key] = value ?? "";
        }

        var overlay = new ThemeDefinition
        {
            Slug = "composition_layer",
            Label = new ThemeLabel("طبقة تركيب"),
            Tokens = safeTokens,
            Variants = safeVariants
        };

        foreach (var v in ThemeDefinitionValidator.Validate(overlay))
            violations.Add(new(v.Code, v.MessageAr));
    }

    private static void ValidateContent(
        CompositionLayer layer, List<CompositionViolation> violations)
    {
        var content = layer.Content ?? new Dictionary<string, string>();
        foreach (var (key, value) in content.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (CompositionContentCatalog.Validate(key, value) is { } violation)
                violations.Add(violation);
        }
    }

    private static void ValidateSchema(
        CompositionLayer layer, List<CompositionViolation> violations)
    {
        var schema = layer.Schema ?? new Dictionary<string, CompositionFieldSpec>();
        if (schema.Count > CompositionSchemaRules.MaxFieldsPerLayer)
        {
            violations.Add(new(CompositionCodes.SchemaTooManyFields,
                $"الطبقة تحمل {schema.Count} حقلاً — الحدّ " +
                $"{CompositionSchemaRules.MaxFieldsPerLayer}."));
        }

        foreach (var (key, spec) in schema.OrderBy(p => p.Key, StringComparer.Ordinal))
            CompositionSchemaRules.Validate(key, spec, violations);
    }
}

public static class CompositionRevisionValidator
{
    public const int MaxLayers = 500;

    public static IReadOnlyList<CompositionViolation> Validate(
        string? storeSlug, IEnumerable<CompositionLayer>? layers)
    {
        var violations = new List<CompositionViolation>();
        var store = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(store))
        {
            violations.Add(new(CompositionCodes.StoreInvalid,
                $"متجر التركيب «{storeSlug}» خارج النمط المغلق."));
            return violations;
        }

        if (layers is null)
        {
            violations.Add(new(CompositionCodes.LayerInvalid,
                "قائمة طبقات التركيب فارغة."));
            return violations;
        }

        var list = layers.ToList();
        if (list.Count > MaxLayers)
            violations.Add(new(CompositionCodes.RevisionTooManyLayers,
                $"المراجعة تحمل {list.Count} طبقة — الحدّ {MaxLayers}."));

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in list)
        {
            if (layer is null)
            {
                violations.Add(new(CompositionCodes.LayerInvalid,
                    "طبقة تركيب فارغة داخل المراجعة."));
                continue;
            }

            if (layer.Ref is null)
            {
                violations.Add(new(CompositionCodes.LayerInvalid,
                    "طبقة بلا مرجع داخل المراجعة."));
                continue;
            }

            if (layer.Ref.Kind == CompositionLayerKind.Platform)
            {
                violations.Add(new(CompositionCodes.LayerNotAllowed,
                    "طبقة المنصّة مدمجة في الأساس ولا تُخزَّن في مراجعة متجر."));
                continue;
            }

            if (!CompositionScopeRules.IsValidLayerRef(layer.Ref))
            {
                violations.Add(new(CompositionCodes.LayerInvalid,
                    "مرجع طبقة داخل المراجعة خارج النطاق المغلق."));
                continue;
            }

            if (!CompositionScopeRules.IsValidForStore(layer.Ref, store))
            {
                violations.Add(new(CompositionCodes.LayerScopeMismatch,
                    $"الطبقة «{layer.Ref.Key}» لا تنتمي إلى المتجر «{store}»."));
                continue;
            }

            var key = layer.Ref.Key;
            if (!seen.Add(key))
                violations.Add(new(CompositionCodes.LayerDuplicate,
                    $"الطبقة «{key}» مكرّرة في المراجعة."));

            violations.AddRange(CompositionLayerValidator.ValidateLayer(layer));
        }

        return violations;
    }
}
