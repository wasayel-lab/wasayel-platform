using System.Reflection;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Shared;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Migrations;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;
using Xunit;

namespace ACommerce.Platform.Tests;

public sealed class RegionsCatalogProductionTests
{
    private static string Root => ThemeZeroEquivalenceTests.RepoRoot;

    [Fact]
    public void The_embedded_catalog_covers_saudi_regions_cities_and_districts_densely()
    {
        var cities = RegionsCatalog.Cities;

        Assert.True(cities.Count >= 80, $"كتالوج المدن ناقص: {cities.Count} مدينة.");
        var names = cities.Select(c => c.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());

        var districts = cities.SelectMany(c => c.Districts).ToList();
        Assert.True(districts.Count >= 600, $"كتالوج الأحياء ناقص: {districts.Count} حي.");
        Assert.All(cities, c => Assert.True(c.Districts.Count >= 2,
            $"المدينة «{c.Name}» تحمل {c.Districts.Count} حي فقط."));

        foreach (var required in new[] { "الرياض", "جدة", "الدمام", "مكة المكرمة", "المدينة المنورة" })
            Assert.Contains(required, names, StringComparer.Ordinal);

        var riyadh = cities.Single(c => c.Name == "الرياض");
        Assert.True(riyadh.Districts.Count >= 40, $"الرياض بلا أحياء كافية: {riyadh.Districts.Count}.");
        Assert.True(RegionsCoverage.IsProductionReady(cities));
    }

    [Fact]
    public void Coverage_accepts_production_scopes_and_refuses_sparse_ones()
    {
        static List<ParsedCity> Cities(params (string Name, string[] Districts)[] rows)
            => rows.Select(r => new ParsedCity(r.Name, r.Districts)).ToList();

        Assert.False(RegionsCoverage.IsProductionReady(Array.Empty<ParsedCity>()));
        Assert.False(RegionsCoverage.IsProductionReady(Cities(("الرياض", new[] { "العليا" }))));
        Assert.False(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا", "النخيل", "الملز" }))));
        Assert.False(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا" }),
            ("جدة", new[] { "الروضة" }))));
        Assert.False(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا", "النخيل", "الملز", "الروضة" }),
            ("جدة", new string[0]))));

        Assert.True(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا", "النخيل", "الملز", "الروضة" }))));
        Assert.True(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا", "النخيل", "الملز", "الروضة" }),
            ("جدة", new[] { "الحمراء", "الروضة", "الصفا", "المروة" }))));
        Assert.True(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا", "النخيل" }),
            ("جدة", new[] { "الحمراء", "الروضة" }),
            ("الدمام", new[] { "الشاطئ", "الفيصلية" }))));

        Assert.False(RegionsCoverage.IsProductionReady(Cities(
            ("الرياض", new[] { "العليا", "النخيل" }),
            ("جدة", new[] { "الحمراء", "الروضة" }),
            ("الدمام", new[] { "الشاطئ" }))));
    }

    [Fact]
    public void Unified_records_round_trip_back_to_the_full_catalog()
    {
        var cities = RegionsCatalog.Cities;
        var records = RegionsCatalog.Records(new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(cities.Count + cities.Sum(c => c.Districts.Count), records.Count);
        Assert.All(records, r =>
        {
            Assert.Equal(RegionsSaveService.Table, r.Table);
            Assert.StartsWith($"{RegionsSaveService.Table}/", r.Id, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(r.SourceId));
            Assert.Equal(r.SourceId, r.Data["Id"]?.ToString());
            Assert.True(r.Data.ContainsKey("Name"));
            Assert.True(r.Data.ContainsKey("ParentId"));
            Assert.True(int.TryParse(r.Data["Level"]?.ToString(), out var level));
            Assert.InRange(level, 1, 2);
            Assert.True(int.TryParse(r.Data["SortOrder"]?.ToString(), out _));
        });

        var rebuilt = RegionsCatalogProvisioner.Rebuild(records);
        Assert.Equal(cities.Count, rebuilt.Count);
        Assert.Equal(cities.Select(c => c.Name), rebuilt.Select(c => c.Name));
        Assert.Equal(cities.Select(c => c.Districts.Count), rebuilt.Select(c => c.Districts.Count));
        Assert.True(RegionsCoverage.IsProductionReady(rebuilt));
    }

    [Fact]
    public void Sparse_region_save_is_rejected_with_the_closed_code()
    {
        Assert.Contains(TenantConfigCodes.RegionsSparse, TenantConfigCodes.All);
        var rejected = TenantConfigResult.Reject(TenantConfigCodes.RegionsSparse);
        Assert.Equal(TenantConfigStatus.Rejected, rejected.Status);
        Assert.Equal("regions_sparse", rejected.Code);

        Assert.False(string.IsNullOrWhiteSpace(LocaleCatalog.Text(LocaleCatalog.Arabic, "studio.app_regions.err_sparse")));
        Assert.False(string.IsNullOrWhiteSpace(LocaleCatalog.Text(LocaleCatalog.Arabic, "admin.tenant_regions.err_sparse")));

        var studio = File.ReadAllText(Path.Combine(Root, "libs", "templates",
            "ACommerce.Templates.Customer.Marketplace", "Components", "Pages", "StudioAppRegions.razor"));
        var admin = File.ReadAllText(Path.Combine(Root, "libs", "templates",
            "ACommerce.Templates.Customer.Marketplace", "Components", "Pages", "Admin", "TenantRegions.razor"));
        Assert.Contains("regions_sparse", studio, StringComparison.Ordinal);
        Assert.Contains("regions_sparse", admin, StringComparison.Ordinal);
    }

    [Fact]
    public void The_agent_is_instructed_for_full_geography_admin_and_production_readiness()
    {
        var build = typeof(AgentService).GetMethod("BuildSystemPrompt",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(build);
        var prompt = (string)build!.Invoke(null, new object[] { "" })!;

        Assert.True(prompt.Length <= AgentBudgetCatalog.Spark.SystemPromptChars,
            $"رسالة النظام {prompt.Length} تتجاوز سقف Spark {AgentBudgetCatalog.Spark.SystemPromptChars}.");
        Assert.Contains("tenant_admin", prompt, StringComparison.Ordinal);
        Assert.Contains("regions_sparse", prompt, StringComparison.Ordinal);
        Assert.Contains("set_regions", prompt, StringComparison.Ordinal);
        Assert.Contains("set_features", prompt, StringComparison.Ordinal);

        var toolsMethod = typeof(AgentService).GetMethod("BuildAbstractTools",
            BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
        Assert.NotNull(toolsMethod);
        var tools = (IReadOnlyList<AgentToolDef>)toolsMethod!.Invoke(null, null)!;
        var create = tools.Single(t => t.Name == "create_tenant");
        Assert.Contains("tenant_admin", create.Description, StringComparison.Ordinal);
        Assert.Contains("تِلقائيّاً", create.Description, StringComparison.Ordinal);
        var regions = tools.Single(t => t.Name == "set_regions");
        Assert.Contains("regions_sparse", regions.Description, StringComparison.Ordinal);
        var roles = tools.Single(t => t.Name == "set_roles");
        Assert.Contains("tenant_admin", roles.Description, StringComparison.Ordinal);
    }
}
