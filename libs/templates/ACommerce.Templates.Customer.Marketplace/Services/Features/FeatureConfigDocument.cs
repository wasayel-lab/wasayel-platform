using ACommerce.Platform.Providers;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features;

public static class FeatureBindingStatuses
{
    public const string Active = "active";
    public const string Pending = "pending";
    public const string Revoked = "revoked";
}

public sealed class FeatureBindingEntry
{
    public string FeatureKey { get; set; } = "";
    public string ProviderSlug { get; set; } = "";
    public string Status { get; set; } = FeatureBindingStatuses.Active;
    public Dictionary<string, StoredValue> Values { get; set; } = new(StringComparer.Ordinal);
    public DateTime BoundAt { get; set; }
    public string BoundBy { get; set; } = "";
    public DateTime? RevokedAt { get; set; }

    public bool IsActive => Status == FeatureBindingStatuses.Active;
    public bool IsPending => Status == FeatureBindingStatuses.Pending;
}

public sealed class FeatureConfigDocument
{
    public const string DocumentId = "features";

    public string Id { get; set; } = DocumentId;
    public string TenantSlug { get; set; } = "";
    public Dictionary<string, FeatureBindingEntry> Entries { get; set; } = new(StringComparer.Ordinal);

    public static string EntryKey(string featureKey, string providerSlug)
        => featureKey + ":" + providerSlug;
}
