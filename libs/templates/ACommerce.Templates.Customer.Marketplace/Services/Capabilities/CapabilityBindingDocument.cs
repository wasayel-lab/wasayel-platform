using System.Text.Json.Serialization;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;

namespace ACommerce.Templates.Customer.Marketplace.Services.Capabilities;

public static class CapabilityBindingStatuses
{
    public const string Active = "active";
    public const string Pending = "pending";
    public const string Revoked = "revoked";
}

public sealed class CapabilityBindingEntry
{
    public string CapabilityKey { get; set; } = "";

    /// <summary>القُدرَةُ الأَصليَّةُ الَّتي كُتِبَت في الوَثيقَةِ القَديمَة — تَبقى لِحِفظِ سِياقِ الخَتمِ حَرفِيّاً.</summary>
    public string SourceCapability { get; set; } = "";

    public string ProviderSlug { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CapabilityBindingSurface Surface { get; set; }

    public Guid? ListingOwner { get; set; }

    public string Status { get; set; } = CapabilityBindingStatuses.Active;

    public Dictionary<string, StoredValue> Values { get; set; } = new(StringComparer.Ordinal);

    public DateTime BoundAt { get; set; }
    public string BoundBy { get; set; } = "";
    public DateTime? RevokedAt { get; set; }

    public string? WebhookId { get; set; }
    public string? WebhookRefusal { get; set; }

    [JsonIgnore]
    public bool IsActive => Status == CapabilityBindingStatuses.Active;

    [JsonIgnore]
    public bool IsPending => Status == CapabilityBindingStatuses.Pending;

    public static string KeyOf(
        string capabilityKey,
        string providerSlug,
        CapabilityBindingSurface surface,
        Guid? listingOwner = null)
    {
        var canonical = CapabilityCatalog.CanonicalKey(capabilityKey);
        if (surface == CapabilityBindingSurface.Feature)
            return $"{canonical}:feature:{providerSlug}";
        return listingOwner is { } owner
            ? $"{canonical}:vendor:{owner:D}"
            : $"{canonical}:provider";
    }

    public string Key => KeyOf(CapabilityKey, ProviderSlug, Surface, ListingOwner);

    public string AadFor(string tenantSlug, string fieldCode)
        => Surface == CapabilityBindingSurface.Feature
            ? ProviderVault.AadOf(tenantSlug, "feature", SourceCapability, ProviderSlug, fieldCode)
            : ListingOwner is { } owner
                ? ProviderVault.AadOf(tenantSlug, SourceCapability, fieldCode, owner.ToString("D"))
                : ProviderVault.AadOf(tenantSlug, SourceCapability, fieldCode);

    public string? Unseal(string tenantSlug, string fieldCode, ProviderVault? vault)
    {
        if (!Values.TryGetValue(fieldCode, out var value)) return null;
        return value.IsSealed
            ? value.Unseal(vault!, AadFor(tenantSlug, fieldCode))
            : value.Plain;
    }

    public static StoredValue Clone(StoredValue value)
        => new()
        {
            Kind = value.Kind,
            Plain = value.Plain,
            Nonce = value.Nonce,
            Cipher = value.Cipher,
            Tag = value.Tag,
            KekVersion = value.KekVersion,
            Aad = value.Aad,
            Tail4 = value.Tail4,
        };

    public static Dictionary<string, StoredValue> CloneValues(
        IReadOnlyDictionary<string, StoredValue> values)
    {
        var copy = new Dictionary<string, StoredValue>(values.Count, StringComparer.Ordinal);
        foreach (var pair in values) copy[pair.Key] = Clone(pair.Value);
        return copy;
    }

    public static CapabilityBindingEntry FromTenantProvider(TenantProviderBinding doc)
    {
        var isVendor = TenantProviderBinding.IsVendorEntryId(doc.Id, out var capability, out var owner);
        if (!isVendor) capability = string.IsNullOrWhiteSpace(doc.Id) ? doc.Slug : doc.Id;

        return new CapabilityBindingEntry
        {
            CapabilityKey = CapabilityCatalog.CanonicalKey(capability),
            SourceCapability = capability,
            ProviderSlug = doc.ProviderSlug,
            Surface = CapabilityBindingSurface.TenantProvider,
            ListingOwner = isVendor ? owner : null,
            Status = doc.Status,
            Values = CloneValues(doc.Values),
            BoundAt = doc.BoundAt,
            BoundBy = doc.BoundBy,
            RevokedAt = doc.RevokedAt,
            WebhookId = doc.WebhookId,
            WebhookRefusal = doc.WebhookRefusal,
        };
    }

    public TenantProviderBinding ToTenantProvider(string tenantSlug)
    {
        var id = ListingOwner is { } owner
            ? ProviderCapabilities.Contains(SourceCapability)
                ? TenantProviderBinding.VendorEntryId(SourceCapability, owner)
                : $"{SourceCapability}{TenantProviderBinding.VendorEntrySeparator}{owner:D}"
            : SourceCapability;

        return new TenantProviderBinding
        {
            Id = id,
            Slug = SourceCapability,
            TenantSlug = tenantSlug,
            ProviderSlug = ProviderSlug,
            Status = Status,
            Values = CloneValues(Values),
            BoundAt = BoundAt,
            BoundBy = BoundBy,
            RevokedAt = RevokedAt,
            WebhookId = WebhookId,
            WebhookRefusal = WebhookRefusal,
        };
    }

    public static CapabilityBindingEntry FromFeature(FeatureBindingEntry entry)
        => new()
        {
            CapabilityKey = CapabilityCatalog.CanonicalKey(entry.FeatureKey),
            SourceCapability = entry.FeatureKey,
            ProviderSlug = entry.ProviderSlug,
            Surface = CapabilityBindingSurface.Feature,
            ListingOwner = null,
            Status = entry.Status,
            Values = CloneValues(entry.Values),
            BoundAt = entry.BoundAt,
            BoundBy = entry.BoundBy,
            RevokedAt = entry.RevokedAt,
        };

    public FeatureBindingEntry ToFeature()
        => new()
        {
            FeatureKey = string.IsNullOrWhiteSpace(SourceCapability) ? CapabilityKey : SourceCapability,
            ProviderSlug = ProviderSlug,
            Status = Status,
            Values = CloneValues(Values),
            BoundAt = BoundAt,
            BoundBy = BoundBy,
            RevokedAt = RevokedAt,
        };
}

public sealed class CapabilityBindingDocument
{
    public const string DocumentId = "capability-bindings";
    public const int CurrentSchemaVersion = 1;

    public string Id { get; set; } = DocumentId;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string TenantSlug { get; set; } = "";
    public Dictionary<string, CapabilityBindingEntry> Entries { get; set; } = new(StringComparer.Ordinal);

    public CapabilityBindingEntry Upsert(CapabilityBindingEntry entry)
    {
        var key = entry.Key;
        Entries[key] = entry;
        return entry;
    }

    public CapabilityBindingEntry? FindFeature(string featureKey, string providerSlug)
        => Entries.TryGetValue(
            CapabilityBindingEntry.KeyOf(featureKey, providerSlug, CapabilityBindingSurface.Feature),
            out var entry) ? entry : null;

    public CapabilityBindingEntry? FindProvider(string capability)
        => Entries.TryGetValue(
            CapabilityBindingEntry.KeyOf(capability, "", CapabilityBindingSurface.TenantProvider),
            out var entry) ? entry : null;

    public CapabilityBindingEntry? FindVendor(string capability, Guid listingOwner)
        => Entries.TryGetValue(
            CapabilityBindingEntry.KeyOf(capability, "", CapabilityBindingSurface.TenantProvider, listingOwner),
            out var entry) ? entry : null;

    public IEnumerable<CapabilityBindingEntry> ForSurface(CapabilityBindingSurface surface)
        => Entries.Values.Where(e => e.Surface == surface);

    public IEnumerable<CapabilityBindingEntry> FeaturesFor(string featureKey)
    {
        var canonical = CapabilityCatalog.CanonicalKey(featureKey);
        return Entries.Values.Where(e =>
            e.Surface == CapabilityBindingSurface.Feature &&
            string.Equals(e.CapabilityKey, canonical, StringComparison.Ordinal));
    }

    public static CapabilityBindingBackfill Backfill(
        CapabilityBindingDocument document,
        string tenantSlug,
        IEnumerable<TenantProviderBinding> providerDocs,
        FeatureConfigDocument? featureDoc)
    {
        document.TenantSlug = tenantSlug;
        document.SchemaVersion = CurrentSchemaVersion;

        var added = 0;
        var updated = 0;
        var unchanged = 0;

        void Merge(CapabilityBindingEntry incoming)
        {
            var key = incoming.Key;
            if (!document.Entries.TryGetValue(key, out var existing))
            {
                document.Entries[key] = incoming;
                added++;
                return;
            }

            if (Same(existing, incoming))
            {
                unchanged++;
                return;
            }

            document.Entries[key] = incoming;
            updated++;
        }

        foreach (var provider in providerDocs)
            Merge(CapabilityBindingEntry.FromTenantProvider(provider));

        if (featureDoc is not null)
        {
            foreach (var entry in featureDoc.Entries.Values)
                Merge(CapabilityBindingEntry.FromFeature(entry));
        }

        return new CapabilityBindingBackfill(document, added, updated, unchanged);
    }

    public static bool SameValues(
        IReadOnlyDictionary<string, StoredValue> left,
        IReadOnlyDictionary<string, StoredValue> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var other)) return false;
            var a = pair.Value;
            var b = other;
            if (a.Kind != b.Kind || a.Plain != b.Plain || a.Nonce != b.Nonce ||
                a.Cipher != b.Cipher || a.Tag != b.Tag || a.KekVersion != b.KekVersion ||
                a.Aad != b.Aad || a.Tail4 != b.Tail4)
                return false;
        }
        return true;
    }

    public static bool Same(CapabilityBindingEntry left, CapabilityBindingEntry right)
        => left.CapabilityKey == right.CapabilityKey &&
           left.SourceCapability == right.SourceCapability &&
           left.ProviderSlug == right.ProviderSlug &&
           left.Surface == right.Surface &&
           left.ListingOwner == right.ListingOwner &&
           left.Status == right.Status &&
           left.BoundAt == right.BoundAt &&
           left.BoundBy == right.BoundBy &&
           left.RevokedAt == right.RevokedAt &&
           left.WebhookId == right.WebhookId &&
           left.WebhookRefusal == right.WebhookRefusal &&
           SameValues(left.Values, right.Values);
}

public sealed record CapabilityBindingBackfill(
    CapabilityBindingDocument Document, int Added, int Updated, int Unchanged)
{
    public bool Changed => Added > 0 || Updated > 0;
}
