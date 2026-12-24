using ACommerce.Modules.Capabilities;
using Marten;
using Npgsql;

namespace ACommerce.Templates.Customer.Marketplace.Services.Migrations;

public sealed record DemoStoreResetResult(int StoresChanged, int EntriesRemoved)
{
    public bool Changed => StoresChanged > 0 || EntriesRemoved > 0;
}

/// <summary>
/// Rebuilds the demo stores' unified capability bindings against the current
/// manifest catalog, dropping entries that no longer map to a known capability/provider.
/// </summary>
public static class DemoStoreReset
{
    public static readonly IReadOnlyList<string> DemoStores =
        ["ashare", "ejar", "order", "injez", "theme-demo", "owner-test", "hissa-demo"];

    public static async Task<DemoStoreResetResult> RunAsync(
        IDocumentStore store, CancellationToken ct = default)
    {
        await using (var conn = store.Storage.Database.CreateConnection())
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "select to_regclass('platform.mt_doc_capabilitybindingdocument') is not null", conn);
            if (!Convert.ToBoolean(await cmd.ExecuteScalarAsync(ct))) return new(0, 0);
        }

        var changed = 0;
        var removedTotal = 0;
        foreach (var slug in DemoStores)
        {
            await using var s = store.LightweightSession(slug);
            var doc = await s.LoadAsync<CapabilityBindingDocument>(
                CapabilityBindingDocument.DocumentId, ct);
            if (doc is null) continue;

            var dirty = false;
            if (doc.SchemaVersion != CapabilityBindingDocument.CurrentSchemaVersion)
            {
                doc.SchemaVersion = CapabilityBindingDocument.CurrentSchemaVersion;
                dirty = true;
            }
            if (doc.TenantSlug != slug)
            {
                doc.TenantSlug = slug;
                dirty = true;
            }

            var normalized = new Dictionary<string, CapabilityBindingEntry>(StringComparer.Ordinal);
            foreach (var (storedKey, entry) in doc.Entries)
            {
                if (!IsValid(entry))
                {
                    removedTotal++;
                    dirty = true;
                    continue;
                }
                var canonical = CapabilityCatalog.CanonicalKey(entry.CapabilityKey);
                if (!string.Equals(entry.CapabilityKey, canonical, StringComparison.Ordinal))
                {
                    entry.CapabilityKey = canonical;
                    dirty = true;
                }
                if (!string.Equals(storedKey, entry.Key, StringComparison.Ordinal)) dirty = true;
                if (!normalized.TryAdd(entry.Key, entry)) dirty = true;
            }
            if (dirty) doc.Entries = normalized;

            if (!dirty) continue;
            s.Store(doc);
            await s.SaveChangesAsync(ct);
            changed++;
        }
        return new(changed, removedTotal);
    }

    private static bool IsValid(CapabilityBindingEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.ProviderSlug)) return false;
        var capability = string.IsNullOrWhiteSpace(entry.SourceCapability)
            ? entry.CapabilityKey
            : entry.SourceCapability;
        if (string.IsNullOrWhiteSpace(capability)) return false;
        return entry.Surface switch
        {
            CapabilityBindingSurface.Feature =>
                FeatureCatalog.Find(capability) is not null &&
                FeatureCatalog.FindProvider(capability, entry.ProviderSlug) is not null,
            CapabilityBindingSurface.TenantProvider =>
                CapabilityCatalog.FindProvider(capability, entry.ProviderSlug) is not null,
            _ => false,
        };
    }
}
