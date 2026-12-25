using ACommerce.Kit.Roles;
using ACommerce.Kit.Tenants;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;

public static class TenantAdminRolePolicy
{
    public const string AdminCatalogSlug = "tenant_admin";

    public static bool IsAdmin(Role? role)
        => role is not null
           && string.Equals(role.CatalogSlug ?? role.Slug, AdminCatalogSlug, StringComparison.Ordinal);

    public static int NonAdminCount(IEnumerable<Role> roles)
        => roles.Count(r => !IsAdmin(r));

    public static List<Role> Include(IEnumerable<Role> roles, int? maxNonAdmin = null)
    {
        var source = roles.ToList();
        var result = new List<Role>();
        Role? admin = null;
        var nonAdminTaken = 0;

        foreach (var role in source)
        {
            if (IsAdmin(role))
            {
                admin ??= role;
                continue;
            }
            if (maxNonAdmin is int max && nonAdminTaken >= max) continue;
            nonAdminTaken++;
            result.Add(role);
        }

        if (admin is null)
            admin = RoleCatalog.InstantiateRole(RoleCatalog.Find(AdminCatalogSlug)!, result.Count);
        else
        {
            admin.CatalogSlug ??= AdminCatalogSlug;
            admin.Slug = string.IsNullOrWhiteSpace(admin.Slug) ? AdminCatalogSlug : admin.Slug;
        }

        result.Add(admin);
        for (var i = 0; i < result.Count; i++) result[i].SortOrder = i;
        return result;
    }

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
            .Where(t => !FixtureSlugs.Contains(t.Id) && !t.Roles.Any(IsAdmin))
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
                if (tenant is null || tenant.Roles.Any(IsAdmin)) break;
                tenant.Roles = Include(tenant.Roles);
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
