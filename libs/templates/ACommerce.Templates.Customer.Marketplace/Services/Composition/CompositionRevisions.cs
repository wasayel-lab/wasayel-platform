namespace ACommerce.Templates.Customer.Marketplace.Services.Composition;

public static class CompositionRevisions
{
    public static CompositionLedger NewLedger(string? storeSlug) => new()
    {
        Id = CompositionLedger.DocumentId,
        StoreSlug = CompositionLayerRef.NormalizeSlug(storeSlug),
        NextNumber = 1,
        Revisions = new List<CompositionRevision>()
    };

    public static CompositionRevisionResult CreateDraft(
        CompositionLedger ledger,
        IEnumerable<CompositionLayer>? layers,
        string? by,
        DateTime at,
        string? note = null,
        string? manifestHash = null,
        string? manifestJson = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var layerList = layers?.ToList() ?? new List<CompositionLayer>();
        var violations = CompositionRevisionValidator.Validate(ledger.StoreSlug, layerList);
        if (violations.Count > 0)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionInvalid, violations);

        var number = ledger.NextNumber > 0 ? ledger.NextNumber : 1;
        var revision = new CompositionRevision
        {
            Id = $"rev-{number}",
            StoreSlug = CompositionLayerRef.NormalizeSlug(ledger.StoreSlug),
            Number = number,
            Status = CompositionRevisionStatuses.Draft,
            Layers = CloneLayers(layerList),
            CreatedBy = by ?? "",
            CreatedAt = at,
            Note = note,
            ManifestHash = manifestHash,
            ManifestJson = manifestJson
        };
        ledger.NextNumber = number + 1;
        ledger.Revisions.Add(revision);
        return CompositionRevisionResult.Success(revision);
    }

    public static CompositionRevisionResult UpdateDraft(
        CompositionLedger ledger,
        string? revisionId,
        IEnumerable<CompositionLayer>? layers,
        string? note = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var revision = ledger.FindRevision(revisionId);
        if (revision is null)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotFound);
        if (!revision.IsDraft)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotDraft);

        var layerList = layers?.ToList() ?? new List<CompositionLayer>();
        var violations = CompositionRevisionValidator.Validate(ledger.StoreSlug, layerList);
        if (violations.Count > 0)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionInvalid, violations);

        revision.Layers = CloneLayers(layerList);
        revision.Note = note;
        revision.ManifestHash = null;
        revision.ManifestJson = null;
        return CompositionRevisionResult.Success(revision);
    }

    public static CompositionPreviewResult Preview(
        CompositionLedger ledger,
        string? revisionId,
        Guid? sellerId = null,
        string? productId = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var revision = ledger.FindRevision(revisionId);
        if (revision is null)
            return CompositionPreviewResult.Fail(CompositionCodes.RevisionNotFound);

        var resolved = CompositionEngine.Resolve(
            revision.Layers, ledger.StoreSlug, sellerId, productId, revision.Id);
        return resolved.Ok && resolved.Value is not null
            ? CompositionPreviewResult.Success(resolved.Value)
            : CompositionPreviewResult.Fail(CompositionCodes.PreviewInvalid, resolved.Violations);
    }

    public static CompositionRevisionResult Publish(
        CompositionLedger ledger,
        string? revisionId,
        string? by,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var revision = ledger.FindRevision(revisionId);
        if (revision is null)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotFound);
        if (!revision.IsDraft)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotDraft);

        var violations = ValidateAllScopes(ledger, revision);
        if (violations.Count > 0)
            return CompositionRevisionResult.Fail(CompositionCodes.PublishRefused, violations);

        foreach (var other in ledger.Revisions)
            if (other.IsPublished)
                other.Status = CompositionRevisionStatuses.Superseded;

        revision.Status = CompositionRevisionStatuses.Published;
        revision.PublishedBy = by ?? "";
        revision.PublishedAt = at;
        ledger.HeadRevisionId = revision.Id;
        return CompositionRevisionResult.Success(revision);
    }

    public static CompositionRevisionResult Rollback(
        CompositionLedger ledger,
        string? targetRevisionId,
        string? by,
        DateTime at,
        string? note = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var target = ledger.FindRevision(targetRevisionId);
        if (target is null)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotFound);
        if (target.Status == CompositionRevisionStatuses.Draft)
            return CompositionRevisionResult.Fail(CompositionCodes.RevisionNotRollbackTarget);

        var violations = ValidateAllScopes(ledger, target);
        if (violations.Count > 0)
            return CompositionRevisionResult.Fail(CompositionCodes.RollbackRefused, violations);

        var number = ledger.NextNumber > 0 ? ledger.NextNumber : 1;
        var revision = new CompositionRevision
        {
            Id = $"rev-{number}",
            StoreSlug = CompositionLayerRef.NormalizeSlug(ledger.StoreSlug),
            Number = number,
            Status = CompositionRevisionStatuses.Published,
            Layers = CloneLayers(target.Layers),
            CreatedBy = by ?? "",
            CreatedAt = at,
            Note = note,
            PublishedBy = by ?? "",
            PublishedAt = at,
            RolledBackFromRevisionId = target.Id,
            ManifestHash = target.ManifestHash,
            ManifestJson = target.ManifestJson
        };

        foreach (var other in ledger.Revisions)
            if (other.IsPublished)
                other.Status = CompositionRevisionStatuses.Superseded;

        ledger.NextNumber = number + 1;
        ledger.Revisions.Add(revision);
        ledger.HeadRevisionId = revision.Id;
        return CompositionRevisionResult.Success(revision);
    }

    public static CompositionRevision? Current(CompositionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        return ledger.Current();
    }

    public static CompositionResult ResolvePublished(
        CompositionLedger ledger,
        Guid? sellerId = null,
        string? productId = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var head = ledger.Current();
        return head is null
            ? CompositionEngine.Resolve(
                Array.Empty<CompositionLayer>(), ledger.StoreSlug, sellerId, productId, null)
            : CompositionEngine.Resolve(
                head.Layers, ledger.StoreSlug, sellerId, productId, head.Id);
    }

    private static List<CompositionLayer> CloneLayers(IEnumerable<CompositionLayer> layers) =>
        layers.Select(l => l.Clone()).ToList();

    private static IReadOnlyList<CompositionViolation> ValidateAllScopes(
        CompositionLedger ledger, CompositionRevision revision)
    {
        var violations = CompositionRevisionValidator
            .Validate(ledger.StoreSlug, revision.Layers)
            .ToList();
        if (violations.Count > 0) return violations;

        var checkedScopes = new HashSet<string>(StringComparer.Ordinal);

        void Check(Guid? sellerId, string? productId)
        {
            var key = $"{sellerId?.ToString("D") ?? ""}/" +
                      $"{CompositionScopeRules.NormalizeProductId(productId)}";
            if (!checkedScopes.Add(key)) return;

            var result = CompositionEngine.Resolve(
                revision.Layers, ledger.StoreSlug, sellerId, productId, revision.Id);
            if (!result.Ok)
                violations.AddRange(result.Violations);
        }

        Check(null, null);

        foreach (var layer in revision.Layers)
        {
            if (layer.Ref.Kind == CompositionLayerKind.Seller)
                Check(layer.Ref.SellerId, null);
            else if (layer.Ref.Kind == CompositionLayerKind.Product)
                Check(layer.Ref.SellerId, layer.Ref.ProductId);
        }

        return violations;
    }
}
