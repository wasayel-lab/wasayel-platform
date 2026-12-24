using System.Text.Json;
using System.Text.Json.Serialization;
using ACommerce.Modules.Capabilities;
using ACommerce.Platform.Providers;
using Marten;
using Npgsql;

namespace ACommerce.Templates.Customer.Marketplace.Services.Migrations;

public sealed record LegacyBindingCutoverResult(
    int ProvidersMigrated, int FeaturesMigrated, int StoresTouched, bool DroppedTables)
{
    public bool Changed => ProvidersMigrated > 0 || FeaturesMigrated > 0 || DroppedTables;
}

/// <summary>
/// One-time import of the retired dual documents into the unified capability binding
/// document, followed by removal of the old tables. Fresh databases are untouched.
/// </summary>
public static class LegacyBindingCutover
{
    private const string ProviderTable = "mt_doc_tenantproviderbinding";
    private const string FeatureTable = "mt_doc_featureconfigdocument";

    private static readonly JsonSerializerOptions LegacyJson = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static async Task<LegacyBindingCutoverResult> RunAsync(
        IDocumentStore store, CancellationToken ct = default)
    {
        await using var conn = store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);

        var hasProviders = await TableExistsAsync(conn, ProviderTable, ct);
        var hasFeatures = await TableExistsAsync(conn, FeatureTable, ct);
        if (!hasProviders && !hasFeatures) return new(0, 0, 0, false);

        var providers = hasProviders ? await ReadRowsAsync(conn, ProviderTable, ct) : [];
        var features = hasFeatures ? await ReadRowsAsync(conn, FeatureTable, ct) : [];

        var tenants = providers.Select(r => r.Tenant).Concat(features.Select(r => r.Tenant))
            .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToList();
        var migratedProviders = 0;
        var migratedFeatures = 0;
        var touched = 0;

        foreach (var tenant in tenants)
        {
            await using var s = store.LightweightSession(tenant);
            var unified = await s.LoadAsync<CapabilityBindingDocument>(
                CapabilityBindingDocument.DocumentId, ct)
                ?? new CapabilityBindingDocument { TenantSlug = tenant };
            var dirty = false;
            if (unified.TenantSlug != tenant)
            {
                unified.TenantSlug = tenant;
                dirty = true;
            }
            if (unified.SchemaVersion != CapabilityBindingDocument.CurrentSchemaVersion)
            {
                unified.SchemaVersion = CapabilityBindingDocument.CurrentSchemaVersion;
                dirty = true;
            }

            foreach (var (_, json) in providers.Where(r => r.Tenant == tenant))
            {
                var legacy = TryRead<TenantProviderBinding>(json);
                if (legacy is null) continue;
                var entry = CapabilityBindingEntry.FromTenantProvider(legacy);
                if (entry.ListingOwner is null && !ProviderCapabilities.Contains(entry.SourceCapability))
                    entry.CapabilityKey = CapabilityCatalog.CanonicalKey(entry.SourceCapability);
                if (unified.Entries.ContainsKey(entry.Key)) continue;
                unified.Entries[entry.Key] = entry;
                migratedProviders++;
                dirty = true;
            }

            foreach (var (_, json) in features.Where(r => r.Tenant == tenant))
            {
                var legacy = TryRead<FeatureConfigDocument>(json);
                if (legacy is null) continue;
                foreach (var featureEntry in legacy.Entries.Values)
                {
                    var entry = CapabilityBindingEntry.FromFeature(featureEntry);
                    if (unified.Entries.ContainsKey(entry.Key)) continue;
                    unified.Entries[entry.Key] = entry;
                    migratedFeatures++;
                    dirty = true;
                }
            }

            if (!dirty) continue;
            s.Store(unified);
            await s.SaveChangesAsync(ct);
            touched++;
        }

        if (hasProviders) await DropTableAsync(conn, ProviderTable, ct);
        if (hasFeatures) await DropTableAsync(conn, FeatureTable, ct);
        return new(migratedProviders, migratedFeatures, touched, true);
    }

    private static T? TryRead<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, LegacyJson); }
        catch (JsonException) { return null; }
    }

    private static async Task<bool> TableExistsAsync(
        NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "select count(*) from pg_catalog.pg_tables where schemaname = 'platform' and tablename = @t", conn);
        cmd.Parameters.AddWithValue("t", table);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) > 0;
    }

    private static async Task<List<(string Tenant, string Json)>> ReadRowsAsync(
        NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            $"select tenant_id::text, data::text from platform.{table} order by tenant_id, id", conn);
        var rows = new List<(string, string)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }
        return rows;
    }

    private static async Task DropTableAsync(
        NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"drop table if exists platform.{table}", conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
