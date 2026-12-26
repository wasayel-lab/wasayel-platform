using System.Text.Json;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.Shared;
using Marten;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;

namespace ACommerce.Templates.Customer.Marketplace.Services.Migrations;

/// <summary>
/// <para><b>زرع الكتالوج الجغرافي الكامل للمتاجر الجديدة، واستكمال
/// المتاجر القائمة الهزيلة عند الإقلاع.</b> لا يمسّ المتاجر التجريبية
/// الثابتة ولا يستبدل تغطية إنتاجية كتبها صاحب المتجر بنفسه.</para>
/// </summary>
public static class RegionsCatalogProvisioner
{
    private static readonly HashSet<string> FixtureSlugs = new(StringComparer.Ordinal)
    {
        "theme-demo",
        "owner-test",
    };

    public static async Task<bool> EnsureNewStoreAsync(
        IDocumentStore store, string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug) || FixtureSlugs.Contains(slug)) return false;
        var catalog = RegionsCatalog.Records(DateTime.UtcNow);
        if (catalog.Count == 0) return false;

        await using var session = store.LightweightSession(slug);
        var existing = await session.Query<ImportedRecord>()
            .Where(x => x.Table == RegionsSaveService.Table)
            .ToListAsync(ct);
        if (existing.Count > 0) return false;

        foreach (var record in catalog) session.Store(record);
        await session.SaveChangesAsync(ct);
        return true;
    }

    public static async Task<int> BackfillAsync(
        IDocumentStore store, CancellationToken ct = default)
    {
        await using var query = store.QuerySession();
        var slugs = await query.Query<Tenant>().Select(t => t.Id).ToListAsync(ct);
        var updated = 0;
        foreach (var slug in slugs)
        {
            if (FixtureSlugs.Contains(slug)) continue;
            if (await EnsureCoverageAsync(store, slug, ct)) updated++;
        }
        return updated;
    }

    public static async Task<bool> EnsureCoverageAsync(
        IDocumentStore store, string slug, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(slug) || FixtureSlugs.Contains(slug)) return false;
        var catalog = RegionsCatalog.Records(DateTime.UtcNow);
        if (catalog.Count == 0) return false;

        await using var session = store.LightweightSession(slug);
        var existing = await session.Query<ImportedRecord>()
            .Where(x => x.Table == RegionsSaveService.Table)
            .ToListAsync(ct);
        if (existing.Count > 0)
        {
            if (RegionsCoverage.IsProductionReady(Rebuild(existing))) return false;
            foreach (var record in existing) session.Delete(record);
        }

        foreach (var record in catalog) session.Store(record);
        await session.SaveChangesAsync(ct);
        return true;
    }

    public static List<ParsedCity> Rebuild(IReadOnlyList<ImportedRecord> records)
    {
        var cities = new List<(string Id, string Name, int Order, int Index)>();
        var districts = new List<(string ParentId, string Name, int Order, int Index)>();

        for (var i = 0; i < records.Count; i++)
        {
            var record = records[i];
            var id = Field(record, "Id") ?? record.SourceId ?? "";
            var name = Field(record, "Name")?.Trim() ?? "";
            if (id.Length == 0 || name.Length == 0) continue;

            var parentId = Field(record, "ParentId");
            var levelRaw = Field(record, "Level");
            var level = int.TryParse(levelRaw, out var parsed)
                ? parsed
                : string.IsNullOrEmpty(parentId) ? 1 : 2;
            var order = int.TryParse(Field(record, "SortOrder"), out var sortOrder) ? sortOrder : 0;

            if (level == 1 || string.IsNullOrEmpty(parentId))
                cities.Add((id, name, order, i));
            else
                districts.Add((parentId!, name, order, i));
        }

        var result = new List<ParsedCity>();
        var seenCities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var city in cities.OrderBy(c => c.Order).ThenBy(c => c.Index))
        {
            if (!seenCities.Add(city.Id)) continue;
            var kids = districts
                .Where(d => string.Equals(d.ParentId, city.Id, StringComparison.Ordinal))
                .OrderBy(d => d.Order)
                .ThenBy(d => d.Index)
                .Select(d => d.Name)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            result.Add(new ParsedCity(city.Name, kids));
        }
        return result;
    }

    private static string? Field(ImportedRecord record, string key)
    {
        if (!record.Data.TryGetValue(key, out var value) || value is null) return null;
        if (value is JsonElement el)
            return el.ValueKind == JsonValueKind.Null ? null : el.ToString();
        return value.ToString();
    }
}
