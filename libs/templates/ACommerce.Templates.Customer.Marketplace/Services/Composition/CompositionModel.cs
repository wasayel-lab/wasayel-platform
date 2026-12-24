using ACommerce.Kit.Theme;

namespace ACommerce.Templates.Customer.Marketplace.Services.Composition;

public enum CompositionLayerKind
{
    Platform = 0,
    Store = 1,
    Seller = 2,
    Product = 3
}

public enum CompositionFieldKind
{
    Text = 0,
    LongText = 1,
    Number = 2,
    Boolean = 3,
    SingleSelect = 4,
    MultiSelect = 5,
    Date = 6
}

public sealed record CompositionLayerRef(
    CompositionLayerKind Kind,
    string StoreSlug,
    Guid? SellerId = null,
    string? ProductId = null)
{
    public static CompositionLayerRef Platform { get; } =
        new(CompositionLayerKind.Platform, "");

    public static CompositionLayerRef StoreLayer(string storeSlug) =>
        new(CompositionLayerKind.Store, NormalizeSlug(storeSlug));

    public static CompositionLayerRef SellerLayer(string storeSlug, Guid sellerId) =>
        new(CompositionLayerKind.Seller, NormalizeSlug(storeSlug), sellerId);

    public static CompositionLayerRef ProductLayer(
        string storeSlug, string productId, Guid? sellerId = null) =>
        new(CompositionLayerKind.Product, NormalizeSlug(storeSlug), sellerId,
            CompositionScopeRules.NormalizeProductId(productId));

    public static string NormalizeSlug(string? slug) =>
        (slug ?? "").Trim().ToLowerInvariant();

    public int Rank => (int)Kind;

    public bool IsValid => CompositionScopeRules.IsValidLayerRef(this);

    public string Key => Kind switch
    {
        CompositionLayerKind.Platform => "platform",
        CompositionLayerKind.Store => $"store:{NormalizeSlug(StoreSlug)}",
        CompositionLayerKind.Seller =>
            $"store:{NormalizeSlug(StoreSlug)}/seller:{SellerId?.ToString("D") ?? ""}",
        CompositionLayerKind.Product =>
            $"store:{NormalizeSlug(StoreSlug)}" +
            (SellerId is { } sid ? $"/seller:{sid:D}" : "") +
            $"/product:{CompositionScopeRules.NormalizeProductId(ProductId)}",
        _ => "invalid"
    };
}

public sealed record CompositionFieldSpec(
    string Key,
    string Label,
    CompositionFieldKind Kind,
    bool Required = false,
    IReadOnlyList<string>? Options = null)
{
    public CompositionFieldSpec Copy() => this with
    {
        Options = Options is null ? null : Options.ToArray()
    };
}

public sealed class CompositionLayer
{
    public CompositionLayerRef Ref { get; set; } = CompositionLayerRef.Platform;

    public Dictionary<string, string> Tokens { get; set; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, string> Variants { get; set; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, string> Content { get; set; } =
        new(StringComparer.Ordinal);

    public Dictionary<string, CompositionFieldSpec> Schema { get; set; } =
        new(StringComparer.Ordinal);

    public bool HasOverrides =>
        Tokens.Count > 0 || Variants.Count > 0 || Content.Count > 0 || Schema.Count > 0;

    public static CompositionLayer Empty(CompositionLayerRef layerRef) =>
        new() { Ref = layerRef };

    public CompositionLayer Clone() => new()
    {
        Ref = Ref with { StoreSlug = CompositionLayerRef.NormalizeSlug(Ref.StoreSlug) },
        Tokens = new Dictionary<string, string>(Tokens, StringComparer.Ordinal),
        Variants = new Dictionary<string, string>(Variants, StringComparer.Ordinal),
        Content = new Dictionary<string, string>(Content, StringComparer.Ordinal),
        Schema = Schema.ToDictionary(
            p => p.Key,
            p => p.Value.Copy(),
            StringComparer.Ordinal)
    };
}

public sealed record CompositionViolation(string Code, string Message);

public static class CompositionCodes
{
    public const string StoreInvalid = "store_invalid";
    public const string LayerInvalid = "layer_invalid";
    public const string LayerNotAllowed = "layer_not_allowed";
    public const string LayerScopeMismatch = "layer_scope_mismatch";
    public const string LayerDuplicate = "layer_duplicate";
    public const string RevisionTooManyLayers = "revision_too_many_layers";
    public const string TokenKeyOutOfVocabulary = "token_key_out_of_vocabulary";
    public const string VariantKeyOutOfVocabulary = "variant_key_out_of_vocabulary";
    public const string VariantValueOutOfVocabulary = "variant_value_out_of_vocabulary";
    public const string ContentKeyOutOfVocabulary = "content_key_out_of_vocabulary";
    public const string ContentValueInvalid = "content_value_invalid";
    public const string ContentTooLong = "content_too_long";
    public const string SchemaKeyInvalid = "schema_key_invalid";
    public const string SchemaKeyMismatch = "schema_key_mismatch";
    public const string SchemaKindOutOfVocabulary = "schema_kind_out_of_vocabulary";
    public const string SchemaLabelInvalid = "schema_label_invalid";
    public const string SchemaLabelTooLong = "schema_label_too_long";
    public const string SchemaOptionsRequired = "schema_options_required";
    public const string SchemaOptionsNotAllowed = "schema_options_not_allowed";
    public const string SchemaTooManyOptions = "schema_too_many_options";
    public const string SchemaOptionInvalid = "schema_option_invalid";
    public const string SchemaOptionDuplicate = "schema_option_duplicate";
    public const string SchemaTooManyFields = "schema_too_many_fields";
    public const string RevisionNotFound = "revision_not_found";
    public const string RevisionNotDraft = "revision_not_draft";
    public const string RevisionInvalid = "revision_invalid";
    public const string RevisionNotRollbackTarget = "revision_not_rollback_target";
    public const string PublishRefused = "publish_refused";
    public const string RollbackRefused = "rollback_refused";
    public const string PreviewInvalid = "preview_invalid";
    public const string Conflict = "composition_conflict";
}

public static class CompositionRevisionStatuses
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Superseded = "superseded";

    public static readonly IReadOnlyList<string> All =
        new[] { Draft, Published, Superseded };

    public static bool Contains(string? status) =>
        status is not null && All.Contains(status, StringComparer.Ordinal);
}

public sealed class CompositionRevision
{
    public string Id { get; set; } = "";
    public string StoreSlug { get; set; } = "";
    public long Number { get; set; }
    public string Status { get; set; } = CompositionRevisionStatuses.Draft;
    public List<CompositionLayer> Layers { get; set; } = new();
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string? Note { get; set; }
    public string? PublishedBy { get; set; }
    public DateTime? PublishedAt { get; set; }
    public string? RolledBackFromRevisionId { get; set; }
    public string? ManifestHash { get; set; }
    public string? ManifestJson { get; set; }

    public bool IsDraft => string.Equals(Status, CompositionRevisionStatuses.Draft, StringComparison.Ordinal);

    public bool IsPublished => string.Equals(Status, CompositionRevisionStatuses.Published, StringComparison.Ordinal);

    public CompositionRevision Copy()
    {
        var copy = new CompositionRevision
        {
            Id = Id,
            StoreSlug = StoreSlug,
            Number = Number,
            Status = Status,
            CreatedBy = CreatedBy,
            CreatedAt = CreatedAt,
            Note = Note,
            PublishedBy = PublishedBy,
            PublishedAt = PublishedAt,
            RolledBackFromRevisionId = RolledBackFromRevisionId,
            ManifestHash = ManifestHash,
            ManifestJson = ManifestJson,
            Layers = new List<CompositionLayer>(Layers.Count)
        };
        foreach (var layer in Layers) copy.Layers.Add(layer.Clone());
        return copy;
    }
}

public sealed class CompositionLedger
{
    public const string DocumentId = "composition";

    public string Id { get; set; } = DocumentId;
    public string StoreSlug { get; set; } = "";
    public long NextNumber { get; set; } = 1;
    public string? HeadRevisionId { get; set; }
    public List<CompositionRevision> Revisions { get; set; } = new();

    public CompositionRevision? FindRevision(string? revisionId) =>
        string.IsNullOrEmpty(revisionId)
            ? null
            : Revisions.FirstOrDefault(r =>
                string.Equals(r.Id, revisionId, StringComparison.Ordinal));

    public CompositionRevision? Current()
    {
        if (string.IsNullOrEmpty(HeadRevisionId)) return null;
        var head = FindRevision(HeadRevisionId);
        return head is { IsPublished: true } ? head : null;
    }

    public IReadOnlyList<CompositionRevision> OrderedRevisions() =>
        Revisions.OrderByDescending(r => r.Number).ToList();
}

public sealed class ComposedStorefront
{
    public ComposedStorefront(
        string storeSlug,
        string? revisionId,
        EffectiveTheme theme,
        IReadOnlyDictionary<string, string> content,
        IReadOnlyDictionary<string, CompositionFieldSpec> schema,
        IReadOnlyList<string> appliedLayerKeys)
    {
        StoreSlug = storeSlug;
        RevisionId = revisionId;
        Theme = theme;
        Content = content;
        Schema = schema;
        AppliedLayerKeys = appliedLayerKeys;
    }

    public string StoreSlug { get; }
    public string? RevisionId { get; }
    public EffectiveTheme Theme { get; }
    public IReadOnlyDictionary<string, string> Content { get; }
    public IReadOnlyDictionary<string, CompositionFieldSpec> Schema { get; }
    public IReadOnlyList<string> AppliedLayerKeys { get; }
    public string Css => Theme.Css;
}

public sealed record CompositionResult(
    bool Ok,
    ComposedStorefront? Value,
    IReadOnlyList<CompositionViolation> Violations)
{
    public static CompositionResult Success(ComposedStorefront value) =>
        new(true, value, Array.Empty<CompositionViolation>());

    public static CompositionResult Fail(IReadOnlyList<CompositionViolation> violations) =>
        new(false, null, violations);

    public static CompositionResult Fail(string code, string message) =>
        new(false, null, new[] { new CompositionViolation(code, message) });
}

public sealed record CompositionRevisionResult(
    bool Ok,
    CompositionRevision? Revision,
    string? Refusal,
    IReadOnlyList<CompositionViolation> Violations)
{
    public static CompositionRevisionResult Success(CompositionRevision revision) =>
        new(true, revision, null, Array.Empty<CompositionViolation>());

    public static CompositionRevisionResult Fail(
        string refusal, IReadOnlyList<CompositionViolation>? violations = null) =>
        new(false, null, refusal, violations ?? Array.Empty<CompositionViolation>());
}

public sealed record CompositionPreviewResult(
    bool Ok,
    ComposedStorefront? Value,
    string? Refusal,
    IReadOnlyList<CompositionViolation> Violations)
{
    public static CompositionPreviewResult Success(ComposedStorefront value) =>
        new(true, value, null, Array.Empty<CompositionViolation>());

    public static CompositionPreviewResult Fail(
        string refusal, IReadOnlyList<CompositionViolation>? violations = null) =>
        new(false, null, refusal, violations ?? Array.Empty<CompositionViolation>());
}
