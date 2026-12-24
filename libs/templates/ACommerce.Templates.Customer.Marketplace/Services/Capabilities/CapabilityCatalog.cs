using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;

namespace ACommerce.Templates.Customer.Marketplace.Services.Capabilities;

public enum CapabilityCardinality
{
    Single,
    PerOperation,
    Fanout
}

public enum CapabilityBindingSurface
{
    Feature,
    TenantProvider
}

public sealed record CapabilityProvider(
    string Slug,
    string CapabilityKey,
    string SourceCapability,
    CapabilityBindingSurface Surface,
    IReadOnlyDictionary<string, string?> Label,
    IReadOnlyDictionary<string, string?> Description,
    IReadOnlyList<ProviderFieldDefinition> Fields,
    string? DocsUrl,
    string BindingKind,
    bool IsTenantBindable)
{
    public bool NeedsVault =>
        Fields.Any(f => ProviderVault.Seals(f.Kind));
}

public sealed record CapabilityDescriptor(
    string Key,
    IReadOnlyDictionary<string, string?> Label,
    IReadOnlyDictionary<string, string?> Description,
    CapabilityCardinality Cardinality,
    bool ManagedCanonically,
    string? FeatureKey,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<CapabilityProvider> Providers)
{
    public bool SupportsBinding => Providers.Any(p => p.IsTenantBindable);
}

public sealed class CapabilityCatalog
{
    private static readonly IReadOnlyDictionary<string, string> AliasesToCanonical =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [FeatureKeys.Payments] = FeatureKeys.Payments,
            [FeatureKeys.Shipping] = FeatureKeys.Shipping,
            [ProviderCapabilities.Delivery] = FeatureKeys.Shipping,
            [FeatureKeys.Sms] = FeatureKeys.Sms,
            [ProviderCapabilities.SmsOtp] = FeatureKeys.Sms,
            [FeatureKeys.Email] = FeatureKeys.Email,
            [ProviderCapabilities.EmailOtp] = FeatureKeys.Email,
            [FeatureKeys.Notifications] = FeatureKeys.Notifications,
            [ProviderCapabilities.Nafath] = ProviderCapabilities.Nafath,
            [ProviderCapabilities.Files] = ProviderCapabilities.Files,
            [ProviderCapabilities.Cache] = ProviderCapabilities.Cache,
        };

    private static readonly IReadOnlyDictionary<string, (string Ar, string En)> BuiltInLabels =
        new Dictionary<string, (string Ar, string En)>(StringComparer.Ordinal)
        {
            [ProviderCapabilities.Nafath] = ("التحقق من الهوية (نفاذ)", "Identity verification (Nafath)"),
            [ProviderCapabilities.Files] = ("تخزين الملفات", "File storage"),
            [ProviderCapabilities.Cache] = ("الذاكرة المؤقتة", "Cache"),
        };

    public static readonly IReadOnlyList<CapabilityDescriptor> All = Build();

    public static readonly IReadOnlyList<string> AllKeys = All.Select(c => c.Key).ToArray();

    private static readonly IReadOnlyDictionary<string, CapabilityDescriptor> ByKey =
        All.ToDictionary(c => c.Key, StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, CapabilityProvider> ByProviderSlug =
        All.SelectMany(c => c.Providers)
            .GroupBy(p => p.Slug, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    public static string CanonicalKey(string key)
        => AliasesToCanonical.TryGetValue(key, out var canonical) ? canonical : key;

    public static CapabilityDescriptor? Find(string? key)
        => string.IsNullOrWhiteSpace(key) ? null
         : ByKey.TryGetValue(CanonicalKey(key), out var descriptor) ? descriptor : null;

    public static CapabilityDescriptor Require(string key)
        => Find(key) ?? throw new ArgumentException(
            $"Capability «{key}» is outside the unified catalog. Known: {string.Join(", ", AllKeys)}.",
            nameof(key));

    public static IReadOnlyList<CapabilityProvider> ProvidersFor(string key)
        => Find(key)?.Providers ?? [];

    public static CapabilityProvider? FindProvider(string? capabilityKey, string? providerSlug)
    {
        if (string.IsNullOrWhiteSpace(providerSlug)) return null;
        var capability = Find(capabilityKey);
        return capability?.Providers.FirstOrDefault(
            p => string.Equals(p.Slug, providerSlug, StringComparison.Ordinal));
    }

    public static CapabilityProvider? FindProviderBySlug(string? providerSlug)
        => string.IsNullOrWhiteSpace(providerSlug) ? null
         : ByProviderSlug.TryGetValue(providerSlug, out var provider) ? provider : null;

    public static IReadOnlyList<string> Validate()
    {
        var issues = new List<string>();

        if (All.Count == 0)
            issues.Add("capability_catalog_empty");

        if (All.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count() != All.Count)
            issues.Add("capability_key_duplicate");

        foreach (var descriptor in All)
        {
            if (string.IsNullOrWhiteSpace(descriptor.Key))
                issues.Add("capability_key_blank");
            if (!ProviderText.HasArabic(descriptor.Label))
                issues.Add($"capability_label_missing:{descriptor.Key}");
            if (descriptor.Cardinality == CapabilityCardinality.Single &&
                descriptor.Providers.Count(p => p.IsTenantBindable) > 1 &&
                !descriptor.ManagedCanonically)
                issues.Add($"single_capability_multiple_bindable_providers:{descriptor.Key}");

            foreach (var provider in descriptor.Providers)
            {
                if (!string.Equals(provider.CapabilityKey, descriptor.Key, StringComparison.Ordinal))
                    issues.Add($"provider_capability_mismatch:{provider.Slug}");
                if (!ProviderText.HasArabic(provider.Label))
                    issues.Add($"provider_label_missing:{provider.Slug}");
                if (!CredentialKinds.Contains(provider.BindingKind) &&
                    !CredentialKinds.NotYetInVocabulary.Contains(provider.BindingKind))
                    issues.Add($"provider_binding_kind_unknown:{provider.Slug}:{provider.BindingKind}");

                var codes = provider.Fields.Select(f => f.Code).ToList();
                if (codes.Distinct(StringComparer.Ordinal).Count() != codes.Count)
                    issues.Add($"provider_field_duplicate:{provider.Slug}");
            }
        }

        var duplicateSlugs = All.SelectMany(c => c.Providers)
            .GroupBy(p => p.Slug, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
        foreach (var slug in duplicateSlugs)
            issues.Add($"provider_slug_duplicate:{slug}");

        return issues;
    }

    private static IReadOnlyList<CapabilityDescriptor> Build()
    {
        var featureByKey = FeatureCatalog.All.ToDictionary(f => f.Key, StringComparer.Ordinal);
        var providerCaps = ProviderCatalog.Definitions
            .GroupBy(d => CanonicalKey(d.Capability), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var keys = new SortedSet<string>(featureByKey.Keys, StringComparer.Ordinal);
        foreach (var key in ProviderCapabilities.All) keys.Add(CanonicalKey(key));
        foreach (var key in providerCaps.Keys) keys.Add(key);

        var aliases = AliasesToCanonical
            .GroupBy(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.OrderBy(k => k, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);

        var result = new List<CapabilityDescriptor>();
        foreach (var key in keys)
        {
            featureByKey.TryGetValue(key, out var feature);
            providerCaps.TryGetValue(key, out var definitions);

            var providers = new List<CapabilityProvider>();
            if (feature is not null)
                providers.AddRange(feature.Providers.Select(p => FromFeature(key, p)));
            if (definitions is not null)
                providers.AddRange(definitions.Select(d => FromDefinition(key, d)));

            var label = feature?.Label ?? LabelFor(key);
            var description = feature?.Description ?? DescriptionFor(key);
            var cardinality = feature is null ? CapabilityCardinalityFor(key) : Map(feature.Cardinality);

            result.Add(new CapabilityDescriptor(
                key,
                label,
                description,
                cardinality,
                ManagedCanonically: feature?.ManagedCanonically ?? true,
                FeatureKey: feature?.Key,
                Aliases: aliases.TryGetValue(key, out var list) ? list : new[] { key },
                Providers: providers));
        }

        return result;
    }

    private static CapabilityProvider FromFeature(string canonicalKey, FeatureProviderDefinition p) => new(
        Slug: p.Slug,
        CapabilityKey: canonicalKey,
        SourceCapability: p.FeatureKey,
        Surface: CapabilityBindingSurface.Feature,
        Label: p.Label,
        Description: p.Description,
        Fields: p.Fields,
        DocsUrl: p.DocsUrl,
        BindingKind: HighestKind(p.Fields),
        IsTenantBindable: true);

    private static CapabilityProvider FromDefinition(string canonicalKey, ProviderDefinition d) => new(
        Slug: d.Slug,
        CapabilityKey: canonicalKey,
        SourceCapability: d.Capability,
        Surface: CapabilityBindingSurface.TenantProvider,
        Label: d.Label,
        Description: d.Description,
        Fields: d.Credential.Fields,
        DocsUrl: d.DocsUrl,
        BindingKind: d.HighestFieldKind,
        IsTenantBindable: d.IsTenantBindable);

    private static string HighestKind(IReadOnlyList<ProviderFieldDefinition> fields)
    {
        var best = CredentialKinds.None;
        foreach (var field in fields)
            if (CredentialKinds.Rank(field.Kind) > CredentialKinds.Rank(best)) best = field.Kind;
        return best;
    }

    private static CapabilityCardinality Map(FeatureCardinality cardinality) => cardinality switch
    {
        FeatureCardinality.Single => CapabilityCardinality.Single,
        FeatureCardinality.PerOperation => CapabilityCardinality.PerOperation,
        FeatureCardinality.Fanout => CapabilityCardinality.Fanout,
        _ => CapabilityCardinality.Single
    };

    private static CapabilityCardinality CapabilityCardinalityFor(string key) => key switch
    {
        FeatureKeys.Payments => CapabilityCardinality.Single,
        FeatureKeys.Shipping => CapabilityCardinality.PerOperation,
        FeatureKeys.Sms => CapabilityCardinality.Fanout,
        FeatureKeys.Email => CapabilityCardinality.Fanout,
        FeatureKeys.Notifications => CapabilityCardinality.Fanout,
        _ => CapabilityCardinality.Single
    };

    private static IReadOnlyDictionary<string, string?> LabelFor(string key)
    {
        if (!BuiltInLabels.TryGetValue(key, out var label))
            label = (key, key);
        return new Dictionary<string, string?> { ["ar"] = label.Ar, ["en"] = label.En };
    }

    private static IReadOnlyDictionary<string, string?> DescriptionFor(string key)
    {
        if (!BuiltInLabels.TryGetValue(key, out var label))
            label = (key, key);
        return new Dictionary<string, string?>
        {
            ["ar"] = "قدرة موحدة قادرة على استقبال مزودين مُعرَّفين في كاتالوج المزودين.",
            ["en"] = label.En + " capability backed by provider definitions."
        };
    }
}
