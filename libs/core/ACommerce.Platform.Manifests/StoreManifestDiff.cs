namespace ACommerce.Platform.Manifests;

public sealed record StoreManifestChange(
    string Section,
    string Path,
    string Kind,
    string? Before,
    string? After);

public sealed record StoreManifestDiffResult(IReadOnlyList<StoreManifestChange> Changes)
{
    public bool Changed => Changes.Count > 0;

    public string Summary => Changes.Count == 0
        ? "no changes"
        : $"{Changes.Count} change(s): " +
          string.Join(", ", Changes
              .GroupBy(c => c.Section, StringComparer.Ordinal)
              .OrderBy(g => g.Key, StringComparer.Ordinal)
              .Select(g => $"{g.Key}={g.Count()}"));
}

public static class StoreManifestDiff
{
    public const string Added = "added";
    public const string Removed = "removed";
    public const string Changed = "changed";

    public static StoreManifestDiffResult Compare(
        StoreManifestDocument before, StoreManifestDocument after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changes = new List<StoreManifestChange>();

        CompareScalar(changes, "store", "store.slug", before.Store.Slug, after.Store.Slug);
        CompareScalar(changes, "store", "store.label.ar", before.Store.Label.Ar, after.Store.Label.Ar);
        CompareScalar(changes, "store", "store.label.en", before.Store.Label.En, after.Store.Label.En);

        CompareCapabilities(changes, before, after);
        CompareChain(changes, before.Chain ?? new StoreManifestChain(), after.Chain ?? new StoreManifestChain());
        CompareComposition(changes, before, after);

        return new StoreManifestDiffResult(changes
            .OrderBy(c => c.Path, StringComparer.Ordinal)
            .ThenBy(c => c.Kind, StringComparer.Ordinal)
            .ToList());
    }

    private static void CompareCapabilities(
        List<StoreManifestChange> changes,
        StoreManifestDocument before, StoreManifestDocument after)
    {
        var left = (before.Capabilities ?? []).ToDictionary(c => c.Key, StringComparer.Ordinal);
        var right = (after.Capabilities ?? []).ToDictionary(c => c.Key, StringComparer.Ordinal);
        foreach (var key in left.Keys.Union(right.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            left.TryGetValue(key, out var l);
            right.TryGetValue(key, out var r);
            if (l is null && r is not null)
            {
                changes.Add(new("capabilities", $"capabilities.{key}", Added, null,
                    string.Join(",", r.Providers.OrderBy(p => p, StringComparer.Ordinal))));
                continue;
            }
            if (l is not null && r is null)
            {
                changes.Add(new("capabilities", $"capabilities.{key}", Removed,
                    string.Join(",", l.Providers.OrderBy(p => p, StringComparer.Ordinal)), null));
                continue;
            }
            if (l is null || r is null) continue;
            var lp = l.Providers.ToHashSet(StringComparer.Ordinal);
            var rp = r.Providers.ToHashSet(StringComparer.Ordinal);
            foreach (var slug in lp.Except(rp).OrderBy(p => p, StringComparer.Ordinal))
                changes.Add(new("capabilities", $"capabilities.{key}.providers.{slug}", Removed, slug, null));
            foreach (var slug in rp.Except(lp).OrderBy(p => p, StringComparer.Ordinal))
                changes.Add(new("capabilities", $"capabilities.{key}.providers.{slug}", Added, null, slug));
        }
    }

    private static void CompareChain(
        List<StoreManifestChange> changes,
        StoreManifestChain left, StoreManifestChain right)
    {
        CompareScalar(changes, "chain", "chain.pattern", left.Pattern, right.Pattern);
        CompareScalar(changes, "chain", "chain.previewLabelAr", left.PreviewLabelAr, right.PreviewLabelAr);
        CompareScalar(changes, "chain", "chain.previewLabelEn", left.PreviewLabelEn, right.PreviewLabelEn);
        CompareScalar(changes, "chain", "chain.operationShippingProvider",
            left.OperationShippingProvider ?? "", right.OperationShippingProvider ?? "");

        var ls = (left.Stages ?? []).ToHashSet(StringComparer.Ordinal);
        var rs = (right.Stages ?? []).ToHashSet(StringComparer.Ordinal);
        foreach (var stage in ls.Except(rs).OrderBy(x => x, StringComparer.Ordinal))
            changes.Add(new("chain", $"chain.stages.{stage}", Removed, stage, null));
        foreach (var stage in rs.Except(ls).OrderBy(x => x, StringComparer.Ordinal))
            changes.Add(new("chain", $"chain.stages.{stage}", Added, null, stage));

        var la = left.StageActors ?? [];
        var ra = right.StageActors ?? [];
        foreach (var stage in la.Keys.Union(ra.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            la.TryGetValue(stage, out var l);
            ra.TryGetValue(stage, out var r);
            CompareOptional(changes, "chain", $"chain.stageActors.{stage}", l, r);
        }

        var lp = (left.ExtraParties ?? []).ToDictionary(p => p.Key, StringComparer.Ordinal);
        var rp = (right.ExtraParties ?? []).ToDictionary(p => p.Key, StringComparer.Ordinal);
        foreach (var key in lp.Keys.Union(rp.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            lp.TryGetValue(key, out var l);
            rp.TryGetValue(key, out var r);
            if (l is null && r is not null)
                changes.Add(new("chain", $"chain.extraParties.{key}", Added, null, PartyValue(r)));
            else if (l is not null && r is null)
                changes.Add(new("chain", $"chain.extraParties.{key}", Removed, PartyValue(l), null));
            else if (l is not null && r is not null && PartyValue(l) != PartyValue(r))
                changes.Add(new("chain", $"chain.extraParties.{key}", Changed, PartyValue(l), PartyValue(r)));
        }
    }

    private static string PartyValue(StoreManifestParty party) =>
        $"{party.LabelAr}|{party.LabelEn}";

    private static void CompareComposition(
        List<StoreManifestChange> changes,
        StoreManifestDocument before, StoreManifestDocument after)
    {
        var left = (before.Composition?.Layers ?? [])
            .ToDictionary(l => LayerKey(before.Store.Slug, l), StringComparer.Ordinal);
        var right = (after.Composition?.Layers ?? [])
            .ToDictionary(l => LayerKey(after.Store.Slug, l), StringComparer.Ordinal);

        foreach (var key in left.Keys.Union(right.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            left.TryGetValue(key, out var l);
            right.TryGetValue(key, out var r);
            if (l is null && r is not null)
            {
                changes.Add(new("composition", $"composition.layers.{key}", Added, null, "layer"));
                continue;
            }
            if (l is not null && r is null)
            {
                changes.Add(new("composition", $"composition.layers.{key}", Removed, "layer", null));
                continue;
            }
            if (l is null || r is null) continue;

            CompareMap(changes, "composition", $"composition.layers.{key}.tokens", l.Tokens, r.Tokens);
            CompareMap(changes, "composition", $"composition.layers.{key}.variants", l.Variants, r.Variants);
            CompareMap(changes, "composition", $"composition.layers.{key}.content", l.Content, r.Content);

            var ls = (l.Schema ?? []).ToDictionary(p => p.Key, p => FieldValue(p.Value), StringComparer.Ordinal);
            var rs = (r.Schema ?? []).ToDictionary(p => p.Key, p => FieldValue(p.Value), StringComparer.Ordinal);
            CompareMap(changes, "composition", $"composition.layers.{key}.schema", ls, rs);
        }
    }

    private static void CompareMap(
        List<StoreManifestChange> changes, string section, string basePath,
        Dictionary<string, string>? left, Dictionary<string, string>? right)
    {
        var l = left ?? [];
        var r = right ?? [];
        foreach (var key in l.Keys.Union(r.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            l.TryGetValue(key, out var lv);
            r.TryGetValue(key, out var rv);
            CompareOptional(changes, section, $"{basePath}.{key}", lv, rv);
        }
    }

    private static void CompareScalar(
        List<StoreManifestChange> changes, string section, string path,
        string? before, string? after)
    {
        if (before == after) return;
        changes.Add(new(section, path, Changed, before, after));
    }

    private static void CompareOptional(
        List<StoreManifestChange> changes, string section, string path,
        string? before, string? after)
    {
        if (before is null && after is not null)
            changes.Add(new(section, path, Added, null, after));
        else if (before is not null && after is null)
            changes.Add(new(section, path, Removed, before, null));
        else if (before is not null && after is not null && before != after)
            changes.Add(new(section, path, Changed, before, after));
    }

    private static string FieldValue(StoreManifestField field) =>
        $"{field.Kind}|{field.Label}|{field.Required.ToString().ToLowerInvariant()}|" +
        string.Join(",", field.Options ?? []);

    private static string LayerKey(string storeSlug, StoreManifestLayer layer) => layer.Kind switch
    {
        "seller" when Guid.TryParse(layer.SellerId, out var sellerId) =>
            $"store:{storeSlug}/seller:{sellerId:D}",
        "product" when Guid.TryParse(layer.SellerId, out var sellerId) =>
            $"store:{storeSlug}/seller:{sellerId:D}/product:{layer.ProductId}",
        "product" =>
            $"store:{storeSlug}/product:{layer.ProductId}",
        _ => $"store:{storeSlug}"
    };
}
