using ACommerce.Platform.Manifests;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Composition;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Manifests;

public static class StoreManifestRuntimeCodes
{
    public const string StoreMismatch = "manifest_store_mismatch";
    public const string CurrentMissing = "manifest_current_missing";
    public const string CurrentInvalid = "manifest_current_invalid";
    public const string TenantProviderMultiple = "capability_tenant_provider_multiple";
}

public sealed record StoreManifestHead(
    string StoreSlug,
    string? RevisionId,
    string? ManifestHash,
    string? ManifestJson);

public sealed record StoreManifestPreviewResult(
    bool Ok,
    CompiledStoreManifest? Compiled,
    ComposedStorefront? Storefront,
    string? Refusal,
    string Message,
    IReadOnlyList<StoreManifestViolation> Violations);

public sealed record StoreManifestPublishResult(
    bool Ok,
    CompiledStoreManifest? Compiled,
    CompositionRevision? Revision,
    string? Refusal,
    string Message,
    IReadOnlyList<StoreManifestViolation> Violations);

public sealed record StoreManifestRollbackResult(
    bool Ok,
    CompositionRevision? Revision,
    string? Refusal,
    string Message,
    IReadOnlyList<CompositionViolation> Violations);

public sealed record StoreManifestDiffPreviewResult(
    bool Ok,
    StoreManifestDiffResult? Diff,
    string? Refusal,
    string Message,
    IReadOnlyList<StoreManifestViolation> Violations);

public sealed class StoreManifestRuntime
{
    private readonly IDocumentStore _store;
    private readonly StoreCompositionService _compositions;
    private readonly TenantFeatureService _features;
    private readonly TenantProviderService _providers;
    private readonly DealChainConfigService _chains;

    public StoreManifestRuntime(
        IDocumentStore store,
        StoreCompositionService compositions,
        TenantFeatureService features,
        TenantProviderService providers,
        DealChainConfigService chains)
    {
        _store = store;
        _compositions = compositions;
        _features = features;
        _providers = providers;
        _chains = chains;
    }

    public StoreManifestPreviewResult Preview(
        string expectedStoreSlug,
        string? manifestJson,
        Guid? sellerId = null,
        string? productId = null,
        DateTime? at = null,
        string? note = null)
    {
        if (!TryPrepare(expectedStoreSlug, manifestJson,
                out var slug, out var compiled, out var refusal, out var violations))
            return new(false, null, null, refusal, "مَعايَنَةُ البَيانِ مَرفوضَة.", violations);

        var ledger = CompositionRevisions.NewLedger(slug);
        var draft = CompositionRevisions.CreateDraft(
            ledger,
            compiled!.Layers,
            "manifest-preview",
            at ?? DateTime.UtcNow,
            note,
            compiled.Hash,
            compiled.CanonicalJson);
        if (!draft.Ok || draft.Revision is null)
            return new(false, compiled, null, draft.Refusal, "تَعَذَّرَ إِنشاءُ مُسَوَّدَةِ المَعايَنَة.",
                ToViolations(draft.Violations));

        var preview = CompositionRevisions.Preview(ledger, draft.Revision.Id, sellerId, productId);
        if (!preview.Ok || preview.Value is null)
            return new(false, compiled, null, preview.Refusal, "تَعَذَّرَت مُعالَجَةُ المَعايَنَة.",
                ToViolations(preview.Violations));

        return new(true, compiled, preview.Value, null, "المَعايَنَةُ جاهِزَة.",
            Array.Empty<StoreManifestViolation>());
    }

    public async Task<StoreManifestPublishResult> PublishAsync(
        string expectedStoreSlug,
        string? manifestJson,
        string by,
        DateTime? at = null,
        string? note = null,
        CancellationToken ct = default)
    {
        if (!TryPrepare(expectedStoreSlug, manifestJson,
                out var slug, out var compiled, out var refusal, out var violations))
            return new(false, null, null, refusal, "نَشرُ البَيانِ مَرفوض.", violations);

        var stamp = at ?? DateTime.UtcNow;
        var author = string.IsNullOrWhiteSpace(by) ? "manifest" : by;

        var chainPreflight = await PreflightChainAsync(slug, compiled!, ct);
        if (chainPreflight is not null)
            return new(false, compiled, null, chainPreflight.RefusalCode,
                chainPreflight.Message, Array.Empty<StoreManifestViolation>());

        var featureSelections = FeatureSelections(compiled!);
        if (featureSelections.Count > 0)
        {
            var featureResult = await _features.ApplySelectionsAsync(
                slug, featureSelections, author, ct);
            if (!featureResult.Ok)
                return new(false, compiled, null, featureResult.RefusalCode,
                    featureResult.Message, Array.Empty<StoreManifestViolation>());
        }

        var providerResult = await ApplyTenantProviderSelectionsAsync(
            slug, compiled!, author, stamp, ct);
        if (!providerResult.Ok)
            return new(false, compiled, null, providerResult.RefusalCode,
                providerResult.Message, Array.Empty<StoreManifestViolation>());

        var chainResult = await _chains.SaveAsync(slug, compiled!.Chain, author, ct);
        if (!chainResult.Ok)
            return new(false, compiled, null, chainResult.RefusalCode,
                chainResult.Message, Array.Empty<StoreManifestViolation>());

        var draft = await _compositions.CreateDraftAsync(
            slug,
            compiled.Layers,
            author,
            stamp,
            note,
            ct,
            compiled.Hash,
            compiled.CanonicalJson);
        if (!draft.Ok || draft.Revision is null)
            return new(false, compiled, null, draft.Refusal,
                "تَعَذَّرَ إِنشاءُ مُسَوَّدَةِ التَركيب.",
                ToViolations(draft.Violations));

        var published = await _compositions.PublishAsync(
            slug, draft.Revision.Id, author, stamp, ct);
        if (!published.Ok || published.Revision is null)
            return new(false, compiled, null, published.Refusal,
                "تَعَذَّرَ نَشرُ التَركيب.",
                ToViolations(published.Violations));

        return new(true, compiled, published.Revision, null, "نُشِرَ بَيانُ المَتجَر.",
            Array.Empty<StoreManifestViolation>());
    }

    public async Task<StoreManifestRollbackResult> RollbackAsync(
        string expectedStoreSlug,
        string? targetRevisionId,
        string by,
        DateTime? at = null,
        string? note = null,
        CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(expectedStoreSlug);
        if (!CompositionScopeRules.IsValidSlug(slug))
            return new(false, null, ManifestCodes.StoreSlugInvalid, "مُعَرِّفُ المَتجَرِ خارِجَ النَمَطِ المَغلَق.",
                Array.Empty<CompositionViolation>());

        var author = string.IsNullOrWhiteSpace(by) ? "manifest" : by;
        var stamp = at ?? DateTime.UtcNow;

        var ledger = await _compositions.GetLedgerAsync(slug, ct);
        var target = ledger.FindRevision(targetRevisionId);
        if (target is null)
            return FailRollback(CompositionCodes.RevisionNotFound,
                "المُراجَعَةُ المُطَلَّبَةُ غَيرُ مَوجودَة.");
        if (target.Status == CompositionRevisionStatuses.Draft)
            return FailRollback(CompositionCodes.RevisionNotRollbackTarget,
                "لا يُمكِنُ الرُجوعُ إِلى مُسَوَّدَة.");

        if (!string.IsNullOrWhiteSpace(target.ManifestJson))
        {
            if (!TryPrepare(slug, target.ManifestJson,
                    out _, out var compiled, out var refusal, out var manifestViolations))
                return new(false, null, refusal ?? CompositionCodes.RevisionInvalid,
                    "بَيانُ المُراجَعَةِ المُطَلَّبَةِ غَيرُ صالِح.",
                    manifestViolations
                        .Select(v => new CompositionViolation(v.Code, v.Message))
                        .ToList());

            var chainPreflight = await PreflightChainAsync(slug, compiled!, ct);
            if (chainPreflight is not null)
                return FailRollback(chainPreflight.RefusalCode!, chainPreflight.Message);

            var featureSelections = FeatureSelections(compiled!);
            if (featureSelections.Count > 0)
            {
                var featureResult = await _features.ApplySelectionsAsync(
                    slug, featureSelections, author, ct);
                if (!featureResult.Ok)
                    return FailRollback(featureResult.RefusalCode!, featureResult.Message);
            }

            var providerResult = await ApplyTenantProviderSelectionsAsync(
                slug, compiled!, author, stamp, ct);
            if (!providerResult.Ok)
                return FailRollback(providerResult.RefusalCode!, providerResult.Message);

            var chainResult = await _chains.SaveAsync(slug, compiled!.Chain, author, ct);
            if (!chainResult.Ok)
                return FailRollback(chainResult.RefusalCode!, chainResult.Message);
        }

        var result = await _compositions.RollbackAsync(
            slug, targetRevisionId, author, stamp, note, ct);
        if (!result.Ok || result.Revision is null)
            return new(false, null, result.Refusal, "تَعَذَّرَ الرُجوعُ إِلى المُراجَعَةِ المُطَلَّبَة.",
                result.Violations);

        return new(true, result.Revision, null, "تَمَّ الرُجوعُ إِلى المُراجَعَةِ المُطَلَّبَة.",
            Array.Empty<CompositionViolation>());
    }

    public async Task<StoreManifestHead?> CurrentHeadAsync(
        string storeSlug, CancellationToken ct = default)
    {
        var slug = CompositionLayerRef.NormalizeSlug(storeSlug);
        if (!CompositionScopeRules.IsValidSlug(slug)) return null;
        var ledger = await _compositions.GetLedgerAsync(slug, ct);
        var head = ledger.Current();
        if (head is null) return null;
        return new StoreManifestHead(ledger.StoreSlug, head.Id, head.ManifestHash, head.ManifestJson);
    }

    public async Task<string?> CurrentManifestJsonAsync(
        string storeSlug, CancellationToken ct = default)
        => (await CurrentHeadAsync(storeSlug, ct))?.ManifestJson;

    public async Task<StoreManifestDiffPreviewResult> DiffAsync(
        string expectedStoreSlug,
        string? manifestJson,
        CancellationToken ct = default)
    {
        if (!TryPrepare(expectedStoreSlug, manifestJson,
                out var slug, out var compiled, out var refusal, out var violations))
            return new(false, null, refusal, "مُقارَنَةُ البَيانِ مَرفوضَة.", violations);

        var head = await CurrentHeadAsync(slug, ct);
        if (string.IsNullOrWhiteSpace(head?.ManifestJson))
            return new(false, null, StoreManifestRuntimeCodes.CurrentMissing,
                "لا بَيانَ مَنشوراً لِهذا المَتجَر.", Array.Empty<StoreManifestViolation>());

        var current = StoreManifestValidator.Validate(
            head!.ManifestJson, StoreManifestCatalogFactory.Current);
        if (!current.Ok || current.Manifest is null)
            return new(false, null, StoreManifestRuntimeCodes.CurrentInvalid,
                "البَيانُ المَنشورُ الحاليُّ غَيرُ صالِح.", current.Violations);

        var diff = StoreManifestDiff.Compare(current.Manifest, compiled!.Manifest);
        return new(true, diff, null, diff.Summary, Array.Empty<StoreManifestViolation>());
    }

    private async Task<DealChainSaveResult?> PreflightChainAsync(
        string slug, CompiledStoreManifest compiled, CancellationToken ct)
    {
        var entries = await _features.EntriesAsync(slug, FeatureKeys.Shipping, ct);
        var active = entries
            .Where(e => e.FeatureKey == FeatureKeys.Shipping && e.IsActive)
            .Select(e => e.ProviderSlug)
            .ToHashSet(StringComparer.Ordinal);

        var shippingSelection = compiled.Capabilities.FirstOrDefault(c =>
            string.Equals(
                CapabilityCatalog.CanonicalKey(c.CapabilityKey),
                FeatureKeys.Shipping,
                StringComparison.Ordinal));
        if (shippingSelection is not null)
        {
            var predicted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var providerSlug in shippingSelection.ProviderSlugs)
            {
                var provider = CapabilityCatalog.FindProvider(FeatureKeys.Shipping, providerSlug);
                if (provider is null || provider.Surface != CapabilityBindingSurface.Feature)
                    continue;
                if (active.Contains(providerSlug) ||
                    !provider.Fields.Any(f => f.IsRequired))
                    predicted.Add(providerSlug);
            }
            active = predicted;
        }

        var refusal = DealChainValidator.Validate(
            compiled.Chain,
            active.OrderBy(s => s, StringComparer.Ordinal).ToList());
        return refusal is null
            ? null
            : new DealChainSaveResult(false, refusal, "سِلسِلَةُ الصَفَقاتِ مَرفوضَةٌ قَبلَ النَشر.");
    }

    private static List<(string FeatureKey, IReadOnlyList<string> ProviderSlugs)> FeatureSelections(
        CompiledStoreManifest compiled)
    {
        var selections = new List<(string, IReadOnlyList<string>)>();
        foreach (var capability in compiled.Capabilities)
        {
            var descriptor = CapabilityCatalog.Find(capability.CapabilityKey);
            if (descriptor?.FeatureKey is not { } featureKey) continue;
            var providerSlugs = capability.ProviderSlugs
                .Where(slug =>
                    CapabilityCatalog.FindProvider(capability.CapabilityKey, slug)?.Surface
                    == CapabilityBindingSurface.Feature)
                .ToList();
            if (providerSlugs.Count > 0)
                selections.Add((featureKey, providerSlugs));
        }
        return selections;
    }

    private async Task<TenantProviderApplyResult> ApplyTenantProviderSelectionsAsync(
        string slug,
        CompiledStoreManifest compiled,
        string by,
        DateTime now,
        CancellationToken ct)
    {
        var plans = new List<(string CanonicalKey, CapabilityProvider Provider)>();
        foreach (var capability in compiled.Capabilities)
        {
            var selected = capability.ProviderSlugs
                .Select(slugValue => CapabilityCatalog.FindProvider(
                    capability.CapabilityKey, slugValue))
                .Where(provider => provider is
                {
                    Surface: CapabilityBindingSurface.TenantProvider,
                    IsTenantBindable: true
                })
                .Select(provider => provider!)
                .ToList();
            if (selected.Count > 1)
                return new(false, StoreManifestRuntimeCodes.TenantProviderMultiple,
                    $"القُدرَةُ «{capability.CapabilityKey}» لا تَقبَلُ أَكثَرَ مِن مُزَوِّدٍ واحِدٍ في هذا المَوضِع.");
            if (selected.Count == 1)
                plans.Add((CapabilityCatalog.CanonicalKey(capability.CapabilityKey), selected[0]));
        }

        if (plans.Count == 0)
            return new(true, null, "لا اختِيارَاتِ مُزَوِّدٍ خارِجِيَّة.");

        await using var s = _store.LightweightSession(slug);
        var unified = await s.LoadAsync<CapabilityBindingDocument>(
            CapabilityBindingDocument.DocumentId, ct)
            ?? new CapabilityBindingDocument { TenantSlug = slug };
        unified.TenantSlug = slug;

        var unifiedDirty = false;
        var legacyDirty = false;

        foreach (var (canonical, provider) in plans)
        {
            var legacyId = ProviderCapabilities.Contains(provider.SourceCapability)
                ? provider.SourceCapability
                : canonical;
            var legacy = ProviderCapabilities.Contains(legacyId)
                ? await s.LoadAsync<TenantProviderBinding>(legacyId, ct)
                : null;
            var existing = unified.FindProvider(canonical);
            var sameUnified = existing is not null &&
                              existing.ProviderSlug == provider.Slug;
            var sameLegacy = legacy is not null &&
                             legacy.ProviderSlug == provider.Slug;
            var required = provider.Fields.Any(f => f.IsRequired);

            CapabilityBindingEntry entry;
            if (sameUnified && existing!.IsActive)
            {
                entry = existing;
            }
            else if (sameLegacy && legacy!.IsActive)
            {
                entry = CapabilityBindingEntry.FromTenantProvider(legacy);
            }
            else
            {
                var values = sameUnified
                    ? CapabilityBindingEntry.CloneValues(existing!.Values)
                    : sameLegacy
                        ? CapabilityBindingEntry.CloneValues(legacy!.Values)
                        : new Dictionary<string, StoredValue>(StringComparer.Ordinal);
                entry = new CapabilityBindingEntry
                {
                    CapabilityKey = canonical,
                    SourceCapability = provider.SourceCapability,
                    ProviderSlug = provider.Slug,
                    Surface = CapabilityBindingSurface.TenantProvider,
                    ListingOwner = null,
                    Status = required && !HasRequiredValues(provider, values)
                        ? CapabilityBindingStatuses.Pending
                        : CapabilityBindingStatuses.Active,
                    Values = values,
                    BoundAt = sameUnified && existing!.BoundAt != default
                        ? existing.BoundAt
                        : now,
                    BoundBy = sameUnified && !string.IsNullOrEmpty(existing!.BoundBy)
                        ? existing.BoundBy
                        : by,
                    RevokedAt = null,
                    WebhookId = sameUnified ? existing?.WebhookId : legacy?.WebhookId,
                    WebhookRefusal = sameUnified ? existing?.WebhookRefusal : legacy?.WebhookRefusal
                };
            }

            if (existing is null || !CapabilityBindingDocument.Same(existing, entry))
            {
                unified.Upsert(entry);
                unifiedDirty = true;
            }

            if (entry.IsActive)
            {
                if (legacy is null)
                {
                    var created = entry.ToTenantProvider(slug);
                    created.Id = legacyId;
                    created.Slug = legacyId;
                    s.Store(created);
                    legacyDirty = true;
                }
                else if (legacy.ProviderSlug != provider.Slug ||
                         legacy.Status != TenantProviderBinding.StatusActive ||
                         !CapabilityBindingDocument.SameValues(legacy.Values, entry.Values))
                {
                    legacy.ProviderSlug = provider.Slug;
                    legacy.Status = TenantProviderBinding.StatusActive;
                    legacy.Values = CapabilityBindingEntry.CloneValues(entry.Values);
                    legacy.BoundAt = entry.BoundAt;
                    legacy.BoundBy = entry.BoundBy;
                    legacy.RevokedAt = null;
                    legacy.WebhookId = entry.WebhookId;
                    legacy.WebhookRefusal = entry.WebhookRefusal;
                    s.Store(legacy);
                    legacyDirty = true;
                }
            }
            else if (legacy is not null &&
                     legacy.Status != TenantProviderBinding.StatusRevoked)
            {
                legacy.Status = TenantProviderBinding.StatusRevoked;
                legacy.RevokedAt = now;
                s.Store(legacy);
                legacyDirty = true;
            }
        }

        if (unifiedDirty) s.Store(unified);
        if (unifiedDirty || legacyDirty)
        {
            await s.SaveChangesAsync(ct);
            _providers.Invalidate(slug);
        }
        return new(true, null, "ضُبِطَت اختِيارَاتُ المُزَوِّدين.");
    }

    private static bool HasRequiredValues(
        CapabilityProvider provider, IReadOnlyDictionary<string, StoredValue> values)
        => provider.Fields
            .Where(f => f.IsRequired)
            .All(f => values.TryGetValue(f.Code, out var value) &&
                      (value.IsSealed || !string.IsNullOrWhiteSpace(value.Plain)));

    private static bool TryPrepare(
        string expectedStoreSlug,
        string? manifestJson,
        out string slug,
        out CompiledStoreManifest? compiled,
        out string? refusal,
        out IReadOnlyList<StoreManifestViolation> violations)
    {
        slug = CompositionLayerRef.NormalizeSlug(expectedStoreSlug);
        compiled = null;
        refusal = null;
        violations = Array.Empty<StoreManifestViolation>();

        if (!CompositionScopeRules.IsValidSlug(slug))
        {
            refusal = ManifestCodes.StoreSlugInvalid;
            violations = new[]
            {
                new StoreManifestViolation(
                    ManifestCodes.StoreSlugInvalid,
                    "$.store.slug",
                    $"Store slug «{expectedStoreSlug}» is outside the closed pattern.")
            };
            return false;
        }

        var validation = StoreManifestValidator.Validate(
            manifestJson, StoreManifestCatalogFactory.Current);
        if (!validation.Ok || validation.Manifest is null)
        {
            violations = validation.Violations;
            refusal = violations.Count > 0
                ? violations[0].Code
                : ManifestCodes.SchemaInvalid;
            return false;
        }

        if (!string.Equals(validation.Manifest.Store.Slug, slug, StringComparison.Ordinal))
        {
            refusal = StoreManifestRuntimeCodes.StoreMismatch;
            violations = new[]
            {
                new StoreManifestViolation(
                    StoreManifestRuntimeCodes.StoreMismatch,
                    "$.store.slug",
                    $"Manifest targets «{validation.Manifest.Store.Slug}», not «{slug}».")
            };
            return false;
        }

        var compilation = StoreManifestCompiler.Compile(validation);
        if (!compilation.Ok || compilation.Value is null)
        {
            violations = compilation.Violations;
            refusal = violations.Count > 0
                ? violations[0].Code
                : ManifestCodes.SchemaInvalid;
            return false;
        }

        compiled = compilation.Value;
        return true;
    }

    private static IReadOnlyList<StoreManifestViolation> ToViolations(
        IReadOnlyList<CompositionViolation> violations) =>
        violations.Count == 0
            ? Array.Empty<StoreManifestViolation>()
            : violations.Select(v => new StoreManifestViolation(
                v.Code, "$.composition", v.Message)).ToList();

    private static StoreManifestRollbackResult FailRollback(string refusal, string message) =>
        new(false, null, refusal, message, Array.Empty<CompositionViolation>());

    private sealed record TenantProviderApplyResult(
        bool Ok, string? RefusalCode, string Message);
}
