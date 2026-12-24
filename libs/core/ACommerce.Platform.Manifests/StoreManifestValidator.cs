using System.Text.Json;
using System.Text.RegularExpressions;
using Json.Schema;

namespace ACommerce.Platform.Manifests;

public static class ManifestCodes
{
    public const string Empty = "manifest_empty";
    public const string InvalidJson = "manifest_invalid_json";
    public const string DuplicateProperty = "manifest_duplicate_property";
    public const string SchemaInvalid = "manifest_schema_invalid";
    public const string DeserializeFailed = "manifest_deserialize_failed";
    public const string LabelInvalid = "manifest_label_invalid";
    public const string StoreSlugInvalid = "store_invalid";
    public const string LabelTooLong = "manifest_label_too_long";

    public const string CapabilityDuplicate = "capability_duplicate";
    public const string CapabilityUnknown = "capability_unknown";
    public const string CapabilityProvidersEmpty = "capability_providers_empty";
    public const string CapabilityProviderUnknown = "capability_provider_unknown";
    public const string CapabilityProviderDuplicate = "capability_provider_duplicate";
    public const string CapabilityProviderNotBindable = "capability_provider_not_bindable";
    public const string CapabilityCardinality = "capability_cardinality_violation";

    public const string ChainPatternUnknown = "pattern_unknown";
    public const string ChainStageNone = "stage_none";
    public const string ChainStageOutsidePattern = "stage_outside_pattern";
    public const string ChainStageMissingOffered = "stage_missing_offered";
    public const string ChainActorUnknown = "actor_unknown";
    public const string ChainPartyKeyInvalid = "party_key_invalid";
    public const string ChainPartyKeyDuplicate = "party_key_duplicate";
    public const string ChainPartyLabelMissing = "party_label_missing";
    public const string ChainPartyTooMany = "party_too_many";
    public const string ChainShippingProviderNotBound = "shipping_provider_not_bound";

    public const string LayerDuplicate = "layer_duplicate";
    public const string LayerInvalid = "layer_invalid";
    public const string SellerInvalid = "composition_seller_invalid";
    public const string ProductInvalid = "composition_product_invalid";
    public const string TokenKeyOutOfVocabulary = "token_key_out_of_vocabulary";
    public const string VariantKeyOutOfVocabulary = "variant_key_out_of_vocabulary";
    public const string VariantValueOutOfVocabulary = "variant_value_out_of_vocabulary";
    public const string ContentKeyOutOfVocabulary = "content_key_out_of_vocabulary";
    public const string ContentValueInvalid = "content_value_invalid";
    public const string ContentTooLong = "content_too_long";
    public const string SchemaKeyInvalid = "schema_key_invalid";
    public const string SchemaKindOutOfVocabulary = "schema_kind_out_of_vocabulary";
    public const string SchemaLabelInvalid = "schema_label_invalid";
    public const string SchemaLabelTooLong = "schema_label_too_long";
    public const string SchemaOptionsRequired = "schema_options_required";
    public const string SchemaOptionsNotAllowed = "schema_options_not_allowed";
    public const string SchemaTooManyOptions = "schema_too_many_options";
    public const string SchemaOptionInvalid = "schema_option_invalid";
    public const string SchemaOptionDuplicate = "schema_option_duplicate";
    public const string SchemaTooManyFields = "schema_too_many_fields";
}

public sealed record StoreManifestViolation(string Code, string MessageAr)
{
    public string Path { get; init; } = "$";

    internal StoreManifestViolation(string code, string path, string messageAr) : this(code, messageAr)
    {
        Path = path;
    }

    public static StoreManifestViolation At(string code, string path, string messageAr) =>
        new(code, path, messageAr);
}

public sealed record StoreManifestValidationResult(
    bool Ok,
    StoreManifestDocument? Manifest,
    IReadOnlyList<StoreManifestViolation> Violations)
{
    public static StoreManifestValidationResult Success(StoreManifestDocument manifest) =>
        new(true, manifest, Array.Empty<StoreManifestViolation>());

    public static StoreManifestValidationResult Fail(params StoreManifestViolation[] violations) =>
        new(false, null, violations);

    public static StoreManifestValidationResult Fail(IReadOnlyList<StoreManifestViolation> violations) =>
        new(false, null, violations);
}

public static class StoreManifestValidator
{
    private static readonly Regex StoreSlug =
        new("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ProviderSlug =
        new("^[a-z][a-z0-9_]{1,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ProductId =
        new("^[a-z0-9][a-z0-9._-]{0,127}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FieldKey =
        new("^[a-z][a-z0-9_]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PartyKey =
        new("^[a-z][a-z0-9_]{1,31}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> FieldKinds =
        new(StringComparer.Ordinal)
        {
            "text", "longText", "number", "boolean",
            "singleSelect", "multiSelect", "date"
        };

    private static readonly HashSet<string> CorePartyKeys =
        new(StringComparer.Ordinal) { "buyer", "seller", "platform" };

    private static readonly JsonSerializerOptions StrictJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict
    };

    public static IReadOnlyList<StoreManifestViolation> ValidateViolations(
        string? json, StoreManifestCatalog catalog) => Validate(json, catalog).Violations;

    public static bool IsValid(string? json, StoreManifestCatalog catalog) =>
        Validate(json, catalog).Ok;

    public static StoreManifestValidationResult Validate(
        string? json, StoreManifestCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (string.IsNullOrWhiteSpace(json))
            return StoreManifestValidationResult.Fail(new StoreManifestViolation(
                ManifestCodes.Empty, "$", "Store manifest is empty."));

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException ex)
        {
            return StoreManifestValidationResult.Fail(new StoreManifestViolation(
                ManifestCodes.InvalidJson, "$", ex.Message));
        }

        using (document)
        {
            var violations = new List<StoreManifestViolation>();
            FindDuplicateProperties(document.RootElement, "$", violations);

            var evaluation = StoreManifestSchema.Current.Evaluate(
                document.RootElement,
                new EvaluationOptions { OutputFormat = OutputFormat.List });

            if (!evaluation.IsValid)
            {
                foreach (var detail in evaluation.Details)
                {
                    if (detail.Errors is not { Count: > 0 } errors) continue;
                    var path = string.IsNullOrEmpty(detail.InstanceLocation.ToString())
                        ? "$"
                        : detail.InstanceLocation.ToString();
                    foreach (var error in errors.OrderBy(e => e.Key, StringComparer.Ordinal))
                        violations.Add(new(
                            ManifestCodes.SchemaInvalid,
                            path,
                            $"{error.Key}: {error.Value}"));
                }

                if (violations.Count == 0)
                    violations.Add(new(
                        ManifestCodes.SchemaInvalid, "$",
                        "The manifest does not match the closed v1 schema."));
            }

            if (violations.Count > 0)
                return StoreManifestValidationResult.Fail(Normalize(violations));

            StoreManifestDocument? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<StoreManifestDocument>(
                    document.RootElement.GetRawText(), StrictJson);
            }
            catch (JsonException ex)
            {
                return StoreManifestValidationResult.Fail(new StoreManifestViolation(
                    ManifestCodes.DeserializeFailed, "$", ex.Message));
            }

            if (manifest is null)
                return StoreManifestValidationResult.Fail(new StoreManifestViolation(
                    ManifestCodes.DeserializeFailed, "$", "Manifest deserialized to null."));

            return ValidateDocument(manifest, catalog);
        }
    }

    public static StoreManifestValidationResult ValidateDocument(
        StoreManifestDocument? manifest, StoreManifestCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (manifest is null)
            return StoreManifestValidationResult.Fail(new StoreManifestViolation(
                ManifestCodes.DeserializeFailed, "$", "Manifest is null."));

        var violations = new List<StoreManifestViolation>();
        ValidateStore(manifest, violations);
        ValidateCapabilities(manifest, catalog, violations);
        ValidateChain(manifest, catalog, violations);
        ValidateComposition(manifest, catalog, violations);

        return violations.Count == 0
            ? StoreManifestValidationResult.Success(manifest)
            : StoreManifestValidationResult.Fail(Normalize(violations));
    }

    private static void ValidateStore(
        StoreManifestDocument manifest, List<StoreManifestViolation> violations)
    {
        var slug = manifest.Store?.Slug ?? "";
        if (!StoreSlug.IsMatch(slug))
            violations.Add(new(
                ManifestCodes.StoreSlugInvalid, "$.store.slug",
                $"Store slug «{slug}» is outside the closed pattern."));

        ValidateLabelText(manifest.Store?.Label?.Ar, "$.store.label.ar", "Store label", 120, violations);
        ValidateLabelText(manifest.Store?.Label?.En, "$.store.label.en", "Store label", 120, violations);
    }

    private static void ValidateCapabilities(
        StoreManifestDocument manifest, StoreManifestCatalog catalog,
        List<StoreManifestViolation> violations)
    {
        var seenCapabilities = new HashSet<string>(StringComparer.Ordinal);
        var capabilities = manifest.Capabilities ?? [];
        for (var i = 0; i < capabilities.Count; i++)
        {
            var capability = capabilities[i];
            var path = $"$.capabilities[{i}]";
            var key = capability.Key ?? "";
            if (!seenCapabilities.Add(key))
                violations.Add(new(
                    ManifestCodes.CapabilityDuplicate, path + ".key",
                    $"Capability «{key}» is declared more than once."));

            if (!catalog.Capabilities.TryGetValue(key, out var rule))
            {
                violations.Add(new(
                    ManifestCodes.CapabilityUnknown, path + ".key",
                    $"Capability «{key}» is outside the platform catalog."));
                continue;
            }

            var providers = capability.Providers ?? [];
            if (providers.Count == 0)
            {
                violations.Add(new(
                    ManifestCodes.CapabilityProvidersEmpty, path + ".providers",
                    $"Capability «{key}» must select at least one provider."));
                continue;
            }

            var seenProviders = new HashSet<string>(StringComparer.Ordinal);
            for (var j = 0; j < providers.Count; j++)
            {
                var slug = providers[j] ?? "";
                var providerPath = $"{path}.providers[{j}]";
                if (!seenProviders.Add(slug))
                    violations.Add(new(
                        ManifestCodes.CapabilityProviderDuplicate, providerPath,
                        $"Provider «{slug}» is repeated under capability «{key}»."));

                if (!ProviderSlug.IsMatch(slug)
                    || !rule.Providers.Any(p => p.Slug == slug))
                {
                    violations.Add(new(
                        ManifestCodes.CapabilityProviderUnknown, providerPath,
                        $"Provider «{slug}» does not belong to capability «{key}»."));
                    continue;
                }

                var provider = rule.Providers.First(p => p.Slug == slug);
                if (!provider.IsTenantBindable)
                    violations.Add(new(
                        ManifestCodes.CapabilityProviderNotBindable, providerPath,
                        $"Provider «{slug}» is not tenant-bindable."));
            }

            if (rule.Cardinality == StoreManifestCatalog.CardinalitySingle
                && providers.Distinct(StringComparer.Ordinal).Count() != 1)
            {
                violations.Add(new(
                    ManifestCodes.CapabilityCardinality, path + ".providers",
                    $"Capability «{key}» accepts exactly one provider."));
            }
        }
    }

    private static void ValidateChain(
        StoreManifestDocument manifest, StoreManifestCatalog catalog,
        List<StoreManifestViolation> violations)
    {
        var chain = manifest.Chain ?? new StoreManifestChain();
        var path = "$.chain";

        if (!catalog.Patterns.TryGetValue(chain.Pattern ?? "", out var pattern))
        {
            violations.Add(new(
                ManifestCodes.ChainPatternUnknown, path + ".pattern",
                $"Deal pattern «{chain.Pattern}» is outside the catalog."));
            pattern = null;
        }

        ValidateLabelText(chain.PreviewLabelAr, path + ".previewLabelAr", "Preview label", 120, violations);
        ValidateLabelText(chain.PreviewLabelEn, path + ".previewLabelEn", "Preview label", 120, violations);

        var stages = chain.Stages ?? [];
        if (stages.Count == 0)
        {
            violations.Add(new(
                ManifestCodes.ChainStageNone, path + ".stages",
                "Deal chain stages cannot be empty."));
        }
        else
        {
            var selected = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < stages.Count; i++)
            {
                var stage = stages[i] ?? "";
                if (!selected.Add(stage))
                    violations.Add(new(
                        ManifestCodes.ChainStageOutsidePattern, $"{path}.stages[{i}]",
                        $"Stage «{stage}» is repeated."));
                if (pattern is not null && !pattern.Stages.Contains(stage, StringComparer.Ordinal))
                    violations.Add(new(
                        ManifestCodes.ChainStageOutsidePattern, $"{path}.stages[{i}]",
                        $"Stage «{stage}» is outside pattern «{pattern.Key}»."));
            }

            if (!selected.Contains("Offered"))
                violations.Add(new(
                    ManifestCodes.ChainStageMissingOffered, path + ".stages",
                    "Deal chain must include the Offered stage."));

            foreach (var (stage, actor) in chain.StageActors ?? [])
            {
                if (!selected.Contains(stage))
                    violations.Add(new(
                        ManifestCodes.ChainStageOutsidePattern,
                        $"{path}.stageActors.{stage}",
                        $"Stage «{stage}» is not selected in the chain."));
                if (!catalog.Actors.Contains(actor, StringComparer.Ordinal))
                    violations.Add(new(
                        ManifestCodes.ChainActorUnknown,
                        $"{path}.stageActors.{stage}",
                        $"Actor «{actor}» is outside the closed actor list."));
            }
        }

        var extras = chain.ExtraParties ?? [];
        if (extras.Count > 5)
            violations.Add(new(
                ManifestCodes.ChainPartyTooMany, path + ".extraParties",
                "Deal chain accepts at most five extra parties."));

        var seenParties = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < extras.Count; i++)
        {
            var party = extras[i];
            var partyPath = $"{path}.extraParties[{i}]";
            var key = party.Key ?? "";
            if (!PartyKey.IsMatch(key))
                violations.Add(new(
                    ManifestCodes.ChainPartyKeyInvalid, partyPath + ".key",
                    $"Party key «{key}» is outside the closed pattern."));
            else if (CorePartyKeys.Contains(key) || !seenParties.Add(key))
                violations.Add(new(
                    ManifestCodes.ChainPartyKeyDuplicate, partyPath + ".key",
                    $"Party key «{key}» duplicates a core or declared party."));

            ValidateLabelText(party.LabelAr, partyPath + ".labelAr", "Party label", 80, violations);
            ValidateLabelText(party.LabelEn, partyPath + ".labelEn", "Party label", 80, violations);
        }

        var shipping = chain.OperationShippingProvider?.Trim() ?? "";
        if (shipping.Length > 0)
        {
            var declared = manifest.Capabilities?
                .FirstOrDefault(c => string.Equals(c.Key, "shipping", StringComparison.Ordinal));
            if (declared is null || !declared.Providers.Contains(shipping, StringComparer.Ordinal))
                violations.Add(new(
                    ManifestCodes.ChainShippingProviderNotBound,
                    path + ".operationShippingProvider",
                    $"Shipping provider «{shipping}» is not selected by the manifest shipping capability."));
        }
    }

    private static void ValidateComposition(
        StoreManifestDocument manifest, StoreManifestCatalog catalog,
        List<StoreManifestViolation> violations)
    {
        var layers = manifest.Composition?.Layers ?? [];
        if (layers.Count > 500)
            violations.Add(new(
                ManifestCodes.LayerInvalid, "$.composition.layers",
                "Composition cannot exceed 500 layers."));

        var seenLayers = new HashSet<string>(StringComparer.Ordinal);
        var storeSlug = manifest.Store?.Slug ?? "";
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            var path = $"$.composition.layers[{i}]";
            string layerKey;
            switch (layer.Kind)
            {
                case "store":
                    layerKey = $"store:{storeSlug}";
                    break;
                case "seller":
                    if (!Guid.TryParse(layer.SellerId, out var sellerId) || sellerId == Guid.Empty)
                    {
                        violations.Add(new(
                            ManifestCodes.SellerInvalid, path + ".sellerId",
                            "Seller layer requires a non-empty unique seller UUID."));
                        layerKey = $"{path}:invalid-seller";
                    }
                    else layerKey = $"store:{storeSlug}/seller:{sellerId:D}";
                    break;
                case "product":
                    var productId = layer.ProductId ?? "";
                    if (!ProductId.IsMatch(productId))
                    {
                        violations.Add(new(
                            ManifestCodes.ProductInvalid, path + ".productId",
                            $"Product id «{productId}» is outside the closed pattern."));
                    }
                    if (!string.IsNullOrEmpty(layer.SellerId)
                        && (!Guid.TryParse(layer.SellerId, out var psid) || psid == Guid.Empty))
                    {
                        violations.Add(new(
                            ManifestCodes.SellerInvalid, path + ".sellerId",
                            "Product seller owner must be a non-empty UUID."));
                        layerKey = $"{path}:invalid-product";
                    }
                    else
                    {
                        var sellerPart = Guid.TryParse(layer.SellerId, out var sid)
                            ? $"/seller:{sid:D}" : "";
                        layerKey = $"store:{storeSlug}{sellerPart}/product:{productId}";
                    }
                    break;
                default:
                    violations.Add(new(
                        ManifestCodes.LayerInvalid, path + ".kind",
                        $"Unknown layer kind «{layer.Kind}»."));
                    layerKey = $"{path}:invalid-kind";
                    break;
            }

            if (!seenLayers.Add(layerKey))
                violations.Add(new(
                    ManifestCodes.LayerDuplicate, path,
                    $"Layer «{layerKey}» is declared more than once."));

            ValidateTokens(layer, catalog, path, violations);
            ValidateVariants(layer, catalog, path, violations);
            ValidateContent(layer, catalog, path, violations);
            ValidateSchema(layer, path, violations);
        }
    }

    private static void ValidateTokens(
        StoreManifestLayer layer, StoreManifestCatalog catalog,
        string path, List<StoreManifestViolation> violations)
    {
        foreach (var (key, value) in layer.Tokens ?? [])
        {
            if (!catalog.TokenKeys.Contains(key, StringComparer.Ordinal))
                violations.Add(new(
                    ManifestCodes.TokenKeyOutOfVocabulary, $"{path}.tokens.{key}",
                    $"Token «{key}» is outside the closed theme vocabulary."));
            if (!IsPlainValue(value, 120))
                violations.Add(new(
                    ManifestCodes.TokenKeyOutOfVocabulary, $"{path}.tokens.{key}",
                    $"Token «{key}» has an unsafe or oversized value."));
        }
    }

    private static void ValidateVariants(
        StoreManifestLayer layer, StoreManifestCatalog catalog,
        string path, List<StoreManifestViolation> violations)
    {
        foreach (var (key, value) in layer.Variants ?? [])
        {
            if (!catalog.VariantSlots.TryGetValue(key, out var slot))
            {
                violations.Add(new(
                    ManifestCodes.VariantKeyOutOfVocabulary, $"{path}.variants.{key}",
                    $"Variant slot «{key}» is outside the closed vocabulary."));
                continue;
            }

            if (!slot.Values.Contains(value, StringComparer.Ordinal))
                violations.Add(new(
                    ManifestCodes.VariantValueOutOfVocabulary, $"{path}.variants.{key}",
                    $"Value «{value}» is outside slot «{key}»."));
        }
    }

    private static void ValidateContent(
        StoreManifestLayer layer, StoreManifestCatalog catalog,
        string path, List<StoreManifestViolation> violations)
    {
        foreach (var (key, value) in layer.Content ?? [])
        {
            if (!catalog.ContentSlots.TryGetValue(key, out var max))
            {
                violations.Add(new(
                    ManifestCodes.ContentKeyOutOfVocabulary, $"{path}.content.{key}",
                    $"Content slot «{key}» is outside the closed vocabulary."));
                continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                violations.Add(new(
                    ManifestCodes.ContentValueInvalid, $"{path}.content.{key}",
                    $"Content slot «{key}» is empty."));
                continue;
            }

            var trimmed = value.Trim();
            if (trimmed.Length > max)
                violations.Add(new(
                    ManifestCodes.ContentTooLong, $"{path}.content.{key}",
                    $"Content slot «{key}» exceeds {max} characters."));
            else if (!IsPlainValue(trimmed, max))
                violations.Add(new(
                    ManifestCodes.ContentValueInvalid, $"{path}.content.{key}",
                    $"Content slot «{key}» contains markup or forbidden text."));
        }
    }

    private static void ValidateSchema(
        StoreManifestLayer layer, string path, List<StoreManifestViolation> violations)
    {
        var schema = layer.Schema ?? [];
        if (schema.Count > 100)
            violations.Add(new(
                ManifestCodes.SchemaTooManyFields, path + ".schema",
                $"Layer defines {schema.Count} fields; the maximum is 100."));

        foreach (var (key, field) in schema)
        {
            var fieldPath = $"{path}.schema.{key}";
            if (!FieldKey.IsMatch(key))
                violations.Add(new(
                    ManifestCodes.SchemaKeyInvalid, fieldPath,
                    $"Field key «{key}» is outside the closed pattern."));

            if (field is null)
            {
                violations.Add(new(
                    ManifestCodes.SchemaKeyInvalid, fieldPath,
                    $"Field «{key}» has no definition."));
                continue;
            }

            if (!FieldKinds.Contains(field.Kind ?? ""))
                violations.Add(new(
                    ManifestCodes.SchemaKindOutOfVocabulary, fieldPath + ".kind",
                    $"Field kind «{field.Kind}» is outside the closed vocabulary."));

            if (string.IsNullOrWhiteSpace(field.Label) || !IsPlainText(field.Label.Trim()))
                violations.Add(new(
                    ManifestCodes.SchemaLabelInvalid, fieldPath + ".label",
                    $"Field «{key}» label is empty or contains markup."));
            else if (field.Label.Trim().Length > 80)
                violations.Add(new(
                    ManifestCodes.SchemaLabelTooLong, fieldPath + ".label",
                    $"Field «{key}» label exceeds 80 characters."));

            var isSelect = field.Kind is "singleSelect" or "multiSelect";
            var options = field.Options;
            if (isSelect && (options is null || options.Count == 0))
                violations.Add(new(
                    ManifestCodes.SchemaOptionsRequired, fieldPath + ".options",
                    $"Select field «{key}» requires options."));
            else if (!isSelect && options is not null)
                violations.Add(new(
                    ManifestCodes.SchemaOptionsNotAllowed, fieldPath + ".options",
                    $"Field «{key}» is not a select field and cannot carry options."));

            if (options is null || options.Count == 0) continue;
            if (options.Count > 50)
                violations.Add(new(
                    ManifestCodes.SchemaTooManyOptions, fieldPath + ".options",
                    $"Field «{key}» exceeds 50 options."));

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var j = 0; j < options.Count; j++)
            {
                var option = (options[j] ?? "").Trim();
                if (option.Length == 0 || option.Length > 64 || !IsPlainValue(option, 64))
                    violations.Add(new(
                        ManifestCodes.SchemaOptionInvalid, $"{fieldPath}.options[{j}]",
                        $"Option in field «{key}» is empty, too long, or contains markup."));
                else if (!seen.Add(option))
                    violations.Add(new(
                        ManifestCodes.SchemaOptionDuplicate, $"{fieldPath}.options[{j}]",
                        $"Option «{option}» is repeated in field «{key}»."));
            }
        }
    }

    private static void ValidateLabelText(
        string? value, string path, string what, int maxLength,
        List<StoreManifestViolation> violations)
    {
        if (string.IsNullOrWhiteSpace(value) || !IsPlainText(value.Trim()))
        {
            violations.Add(new(
                ManifestCodes.LabelInvalid, path,
                $"{what} is empty or contains markup or control characters."));
            return;
        }

        if (value.Trim().Length > maxLength)
            violations.Add(new(
                ManifestCodes.LabelTooLong, path,
                $"{what} exceeds {maxLength} characters."));
    }

    private static bool IsPlainValue(string? value, int maxLength)
        => !string.IsNullOrEmpty(value)
           && value.Length <= maxLength
           && IsPlainText(value);

    private static bool IsPlainText(string? value)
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

    private static void FindDuplicateProperties(
        JsonElement element, string path, List<StoreManifestViolation> violations)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    var childPath = $"{path}.{property.Name}";
                    if (!seen.Add(property.Name))
                        violations.Add(new(
                            ManifestCodes.DuplicateProperty, childPath,
                            $"Property «{property.Name}» appears more than once."));
                    FindDuplicateProperties(property.Value, childPath, violations);
                }
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    FindDuplicateProperties(item, $"{path}[{index}]", violations);
                    index++;
                }
                break;
        }
    }

    private static IReadOnlyList<StoreManifestViolation> Normalize(
        IEnumerable<StoreManifestViolation> violations) =>
        violations
            .OrderBy(v => v.Path, StringComparer.Ordinal)
            .ThenBy(v => v.Code, StringComparer.Ordinal)
            .ThenBy(v => v.MessageAr, StringComparer.Ordinal)
            .ToList();
}
