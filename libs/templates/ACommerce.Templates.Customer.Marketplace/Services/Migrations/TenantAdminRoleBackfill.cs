using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Migrations;

/// <summary>زرع دور مدير المتجر في المتاجر القائمة التي تفتقده عند الإقلاع.</summary>
public static class TenantAdminRoleBackfill
{
    private static readonly HashSet<string> FixtureSlugs = new(StringComparer.Ordinal)
    {
        "theme-demo",
        "owner-test",
    };

    public static async Task<int> BackfillAsync(IDocumentStore store, CancellationToken ct = default)
    {
        await using var qs = store.QuerySession();
        var tenants = (await qs.Query<Tenant>().ToListAsync(ct)).ToList();
        var missing = tenants
            .Where(t => !FixtureSlugs.Contains(t.Id) && !t.Roles.Any(TenantAdminRolePolicy.IsAdmin))
            .Select(t => t.Id)
            .ToList();
        if (missing.Count == 0) return 0;

        var updated = 0;
        foreach (var slug in missing)
        {
            for (var attempt = 1; ; attempt++)
            {
                await using var ws = store.LightweightSession();
                var tenant = await ws.LoadAsync<Tenant>(slug, ct);
                if (tenant is null || tenant.Roles.Any(TenantAdminRolePolicy.IsAdmin)) break;
                tenant.Roles = TenantAdminRolePolicy.Include(tenant.Roles);
                ws.Store(tenant);
                try
                {
                    await ws.SaveChangesAsync(ct);
                    updated++;
                    break;
                }
                catch (JasperFx.ConcurrencyException) when (attempt < 2) { }
            }
        }
        return updated;
    }
}
