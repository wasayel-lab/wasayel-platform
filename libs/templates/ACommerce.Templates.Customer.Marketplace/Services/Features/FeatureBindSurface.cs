using ACommerce.Modules.Capabilities;
using ACommerce.Platform.Providers;
using Microsoft.AspNetCore.Http;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features;

public static class FeatureBindSurface
{
    public sealed record Read(
        string? RefusalCode,
        FeatureDefinition? Feature,
        FeatureProviderDefinition? Provider,
        IReadOnlyDictionary<string, StoredValue> Values)
    {
        public string FeatureKey => Feature?.Key ?? "";
        public string ProviderSlug => Provider?.Slug ?? "";
    }

    public const string FeatureUnknown = "feature_unknown";
    public const string ProviderUnknown = "provider_unknown";
    public const string ProviderNotBindable = "provider_not_bindable";
    public const string PaymentManagedCanonically = "payment_managed_canonically";
    public const string VaultUnavailable = ProviderVault.Unavailable;

    private static readonly IReadOnlyDictionary<string, StoredValue> NoValues =
        new Dictionary<string, StoredValue>(0, StringComparer.Ordinal);

    public static bool NeedsVault(FeatureProviderDefinition provider)
        => provider.Fields.Any(f => ProviderVault.Seals(f.Kind));

    public static IReadOnlyList<FeatureProviderDefinition> Offered(
        FeatureDefinition feature, ProviderVault? vault)
        => feature.Providers
            .Where(p => !NeedsVault(p) || vault is { IsAvailable: true })
            .ToArray();

    public static string AadFor(
        string tenantSlug, string featureKey, string providerSlug, string fieldCode)
        => ProviderVault.AadOf(tenantSlug, "feature", featureKey, providerSlug, fieldCode);

    public static Read FromForm(HttpRequest req, string tenantSlug, ProviderVault vault)
        => FromForm(
            req.Form["feature"].ToString().Trim(),
            req.Form["provider"].ToString().Trim(),
            code => req.Form[code].ToString(),
            tenantSlug,
            vault);

    public static Read FromForm(
        string featureKey,
        string providerSlug,
        Func<string, string?> field,
        string tenantSlug,
        ProviderVault? vault)
    {
        var feature = FeatureCatalog.Find(featureKey);
        if (feature is null) return new(FeatureUnknown, null, null, NoValues);
        if (feature.ManagedCanonically)
            return new(PaymentManagedCanonically, feature, null, NoValues);

        var provider = FeatureCatalog.FindProvider(featureKey, providerSlug);
        if (provider is null) return new(ProviderUnknown, feature, null, NoValues);
        if (NeedsVault(provider) && vault is not { IsAvailable: true })
            return new(VaultUnavailable, feature, provider, NoValues);

        var values = new Dictionary<string, StoredValue>(StringComparer.Ordinal);
        foreach (var f in provider.Fields)
        {
            var raw = (field(f.Code) ?? "").Trim();
            var refusal = ProviderValueValidator.Refuse(f, raw);
            if (refusal is not null)
                return new(refusal, feature, provider, NoValues);
            if (raw.Length == 0) continue;

            values[f.Code] = ProviderVault.Seals(f.Kind)
                ? StoredValue.Sealed(vault!, f.Kind, raw,
                    AadFor(tenantSlug, feature.Key, provider.Slug, f.Code))
                : StoredValue.Explicit(f.Kind, raw);
        }

        return new(null, feature, provider, values);
    }

    public static string Display(StoredValue value)
        => value.IsSealed ? value.Censored
         : value.Kind == CredentialKinds.None ? value.Plain ?? ""
         : value.Censored;

    public static string AuditLine(FeatureBindingEntry? entry)
        => entry is null
            ? "feature=-; provider=-; status=-"
            : $"feature={entry.FeatureKey}; " +
              ProviderSecrecy.ForAudit(entry.ProviderSlug, entry.Status, entry.Values);
}
