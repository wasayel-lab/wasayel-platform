using System.Text.Json;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;

namespace ACommerce.Templates.Customer.Marketplace.Services.Agents;

public static class ScopedStoreAgentTools
{
    public const string CurrentTool = "store_composition_current";
    public const string PreviewTool = "store_composition_preview";
    public const string ApplyTool = "store_composition_apply";
    public const string RollbackTool = "store_composition_rollback";

    public static readonly ScopeRequirement Requirement =
        ScopeRequirement.StoreScope("tenant.manage", allowPlatformAdmin: true);

    private const string CurrentSchema = """
    {
      "type": "object",
      "required": ["slug"],
      "properties": {
        "slug": {"type": "string", "pattern": "^[A-Za-z0-9_-]+$"},
        "seller_id": {"type": "string"},
        "product_id": {"type": "string"}
      }
    }
    """;

    private const string PreviewSchema = """
    {
      "type": "object",
      "required": ["slug"],
      "properties": {
        "slug": {"type": "string", "pattern": "^[A-Za-z0-9_-]+$"},
        "revision_id": {"type": "string"},
        "seller_id": {"type": "string"},
        "product_id": {"type": "string"}
      }
    }
    """;

    private const string ApplySchema = """
    {
      "type": "object",
      "required": ["slug", "revision_id"],
      "properties": {
        "slug": {"type": "string", "pattern": "^[A-Za-z0-9_-]+$"},
        "revision_id": {"type": "string"},
        "target_revision_id": {"type": "string"},
        "note": {"type": "string"}
      }
    }
    """;

    private const string RollbackSchema = """
    {
      "type": "object",
      "required": ["slug", "target_revision_id"],
      "properties": {
        "slug": {"type": "string", "pattern": "^[A-Za-z0-9_-]+$"},
        "target_revision_id": {"type": "string"},
        "note": {"type": "string"}
      }
    }
    """;

    public static IReadOnlyList<AgentToolDescriptor> Descriptors() =>
    [
        new(
            CurrentTool,
            "يَقرَأُ مادَّةَ مَتجَرٍ مَنشورَةً (الثيم وَالمَحتوى وَالمُخَطَّط) داخِلَ نِطاقِه.",
            CurrentSchema,
            Requirement,
            new(AgentToolPreview.ReadOnly, AgentToolApply.Immediate, AgentToolRollback.None)),
        new(
            PreviewTool,
            "يُعايِنُ مُراجَعَةَ تَركيبٍ بِلا نَشرٍ داخِلَ نِطاقِ المَتجَر.",
            PreviewSchema,
            Requirement,
            new(AgentToolPreview.DryRun, AgentToolApply.None, AgentToolRollback.None)),
        new(
            ApplyTool,
            "يَنشُرُ مُراجَعَةَ تَركيبٍ مَسودَةً داخِلَ نِطاقِ المَتجَر؛ وَلَه مُعايَنَةٌ وَتَرجيعٌ مُعَوِّض.",
            ApplySchema,
            Requirement,
            new(AgentToolPreview.DryRun, AgentToolApply.ExplicitApproval,
                AgentToolRollback.CompensatingUseCase, RollbackTool)),
        new(
            RollbackTool,
            "يُرجِعُ تَركيبَ المَتجَرِ عَبرَ مُراجَعَةٍ مَنشورَةٍ جَديدَةٍ داخِلَ نِطاقِه.",
            RollbackSchema,
            Requirement,
            new(AgentToolPreview.None, AgentToolApply.ExplicitApproval,
                AgentToolRollback.CompensatingUseCase, RollbackTool))
    ];

    public static IReadOnlyList<AgentToolRegistration> Registrations(
        StoreCompositionService compositions)
    {
        ArgumentNullException.ThrowIfNull(compositions);
        var handler = new Handler(compositions);
        return Descriptors()
            .Select(descriptor => new AgentToolRegistration(descriptor, handler))
            .ToList();
    }

    private sealed class Handler : IScopedAgentToolHandler
    {
        private readonly StoreCompositionService _compositions;

        public Handler(StoreCompositionService compositions) => _compositions = compositions;

        public Task<AgentToolHandlerResult> ExecuteAsync(
            AgentToolDescriptor descriptor,
            AgentToolStage stage,
            ScopeContext context,
            JsonElement input,
            CancellationToken ct)
        {
            if (SlugRefusal(input, context) is { } refusal)
                return Task.FromResult(refusal);

            var slug = context.Scope.StoreSlug!;
            return descriptor.Name switch
            {
                CurrentTool => CurrentAsync(slug, input, ct),
                PreviewTool => PreviewAsync(slug, input, ct),
                ApplyTool => ApplyAsync(slug, input, stage, context, ct),
                RollbackTool => RollbackAsync(slug, input, context, ct),
                _ => Task.FromResult(AgentToolHandlerResult.Fail(
                    $"أَداة غَير مَرخَّصَةٍ لِنِطاقِ المَتجَر: {descriptor.Name}",
                    "agent_tool_unknown"))
            };
        }

        private async Task<AgentToolHandlerResult> CurrentAsync(
            string slug, JsonElement input, CancellationToken ct)
        {
            if (ScopeArgumentRefusal(input, out var sellerId, out var productId) is { } badArgs)
                return badArgs;

            var result = await _compositions.CurrentAsync(slug, sellerId, productId, ct);
            if (!result.Ok || result.Value is null)
                return ViolationsFail("تَعَذَّرَ قِراءَةُ تَركيبِ المَتجَر.", result.Violations);

            return AgentToolHandlerResult.Success(
                $"تَركيبُ المَتجَر «{slug}» مَقروء.",
                StorefrontJson(result.Value));
        }

        private async Task<AgentToolHandlerResult> PreviewAsync(
            string slug, JsonElement input, CancellationToken ct)
        {
            if (ScopeArgumentRefusal(input, out var sellerId, out var productId) is { } badArgs)
                return badArgs;

            var revisionId = OptionalString(input, "revision_id");
            if (string.IsNullOrWhiteSpace(revisionId))
            {
                var ledger = await _compositions.GetLedgerAsync(slug, ct);
                revisionId = ledger.HeadRevisionId;
            }

            var result = await _compositions.PreviewAsync(
                slug, revisionId, sellerId, productId, ct);
            if (!result.Ok || result.Value is null)
                return ViolationsFail(
                    $"تَعَذَّرَت مُعايَنَةُ مُراجَعَةِ التَركيبِ لِلمَتجَر «{slug}».",
                    result.Violations,
                    result.Refusal);

            return AgentToolHandlerResult.Success(
                $"مُعايَنَةُ مُراجَعَةِ التَركيبِ لِلمَتجَر «{slug}» جاهِزَة.",
                StorefrontJson(result.Value));
        }

        private async Task<AgentToolHandlerResult> ApplyAsync(
            string slug, JsonElement input, AgentToolStage stage, ScopeContext context, CancellationToken ct)
        {
            if (stage == AgentToolStage.Preview)
                return await PreviewAsync(slug, input, ct);

            if (stage == AgentToolStage.Rollback)
                return await RollbackAsync(slug, input, context, ct);

            var revisionId = OptionalString(input, "revision_id");
            if (string.IsNullOrWhiteSpace(revisionId))
                return AgentToolHandlerResult.Fail(
                    "revision_id مَطلوب لِنَشرِ مُراجَعَةِ التَركيبِ.",
                    "agent_tool_argument_missing");

            var note = OptionalString(input, "note");
            var result = await _compositions.PublishAsync(
                slug, revisionId, ActorLabel(context), DateTime.UtcNow, ct);
            if (!result.Ok || result.Revision is null)
                return ViolationsFail(
                    $"رُفِضَ نَشرُ مُراجَعَةِ التَركيبِ لِلمَتجَر «{slug}».",
                    result.Violations,
                    result.Refusal);

            return AgentToolHandlerResult.Success(
                $"نُشِرَت مُراجَعَةُ التَركيبِ «{result.Revision.Id}» لِلمَتجَر «{slug}».",
                RevisionJson(slug, result.Revision, note));
        }

        private async Task<AgentToolHandlerResult> RollbackAsync(
            string slug, JsonElement input, ScopeContext context, CancellationToken ct)
        {
            var target = OptionalString(input, "target_revision_id");
            if (string.IsNullOrWhiteSpace(target))
                target = OptionalString(input, "revision_id");
            if (string.IsNullOrWhiteSpace(target))
                return AgentToolHandlerResult.Fail(
                    "target_revision_id مَطلوب لِتَرجيعِ التَركيبِ.",
                    "agent_tool_argument_missing");

            var note = OptionalString(input, "note");
            var result = await _compositions.RollbackAsync(
                slug, target, ActorLabel(context), DateTime.UtcNow, note, ct);
            if (!result.Ok || result.Revision is null)
                return ViolationsFail(
                    $"رُفِضَ تَرجيعُ تَركيبِ المَتجَر «{slug}».",
                    result.Violations,
                    result.Refusal);

            return AgentToolHandlerResult.Success(
                $"رُجِعَ تَركيبُ المَتجَر «{slug}» إِلى «{target}» بِمُراجَعَةٍ جَديدَةٍ «{result.Revision.Id}».",
                RevisionJson(slug, result.Revision, note));
        }
    }

    private static AgentToolHandlerResult? SlugRefusal(JsonElement input, ScopeContext context)
    {
        var requested = OptionalString(input, "slug")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(requested))
            return AgentToolHandlerResult.Fail(
                "slug مَطلوب لِأَدَواتِ تَركيبِ المَتجَر.",
                "agent_tool_argument_missing");
        if (!string.Equals(requested, context.Scope.StoreSlug, StringComparison.Ordinal))
            return AgentToolHandlerResult.Fail(
                $"المَتجَر «{requested}» خارِجَ نِطاقِ المَتجَر «{context.Scope.StoreSlug}».",
                ScopeRefusalCodes.WrongScope);
        return null;
    }

    private static AgentToolHandlerResult? ScopeArgumentRefusal(
        JsonElement input, out Guid? sellerId, out string? productId)
    {
        sellerId = null;
        productId = null;

        if (input.TryGetProperty("seller_id", out var sellerElement))
        {
            if (sellerElement.ValueKind == JsonValueKind.String
                && Guid.TryParse(sellerElement.GetString(), out var parsedSeller)
                && parsedSeller != Guid.Empty)
            {
                sellerId = parsedSeller;
            }
            else if (sellerElement.ValueKind is not JsonValueKind.Null)
            {
                return AgentToolHandlerResult.Fail(
                    "seller_id غَير صالِح.", "agent_tool_schema_invalid");
            }
        }

        if (input.TryGetProperty("product_id", out var productElement))
        {
            if (productElement.ValueKind == JsonValueKind.String)
                productId = productElement.GetString()?.Trim();
            else if (productElement.ValueKind is not JsonValueKind.Null)
                return AgentToolHandlerResult.Fail(
                    "product_id غَير صالِح.", "agent_tool_schema_invalid");
        }

        return null;
    }

    private static string? OptionalString(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var element)) return null;
        return element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
    }

    private static string ActorLabel(ScopeContext context)
    {
        var id = context.Principal.StudioUserId ?? context.Principal.UserId;
        return id is { } actorId && actorId != Guid.Empty
            ? actorId.ToString("D")
            : context.Principal.Kind.ToString();
    }

    private static string StorefrontJson(ComposedStorefront storefront)
    {
        var schema = storefront.Schema.ToDictionary(
            pair => pair.Key,
            pair => new
            {
                key = pair.Value.Key,
                label = pair.Value.Label,
                kind = pair.Value.Kind.ToString(),
                required = pair.Value.Required,
                options = pair.Value.Options
            },
            StringComparer.Ordinal);

        return JsonSerializer.Serialize(new
        {
            slug = storefront.StoreSlug,
            revision_id = storefront.RevisionId,
            theme = new
            {
                slug = storefront.Theme.Slug,
                values = storefront.Theme.Values,
                variants = storefront.Theme.Variants,
                css = storefront.Theme.Css
            },
            content = storefront.Content,
            schema,
            applied_layer_keys = storefront.AppliedLayerKeys
        });
    }

    private static string RevisionJson(
        string slug, CompositionRevision revision, string? note)
        => JsonSerializer.Serialize(new
        {
            slug,
            revision_id = revision.Id,
            number = revision.Number,
            status = revision.Status,
            note = note ?? revision.Note,
            rolled_back_from_revision_id = revision.RolledBackFromRevisionId,
            published_at = revision.PublishedAt
        });

    private static AgentToolHandlerResult ViolationsFail(
        string message,
        IReadOnlyList<CompositionViolation> violations,
        string? refusal = null)
    {
        var detail = violations.Count == 0
            ? null
            : " | " + string.Join(" | ", violations.Select(v => $"{v.Code}: {v.Message}"));
        var code = refusal ?? violations.FirstOrDefault()?.Code ?? "composition_refused";
        return AgentToolHandlerResult.Fail(message + detail, code);
    }
}
