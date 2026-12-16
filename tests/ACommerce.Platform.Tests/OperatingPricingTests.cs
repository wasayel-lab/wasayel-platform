using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;
using Xunit;

namespace ACommerce.Platform.Tests;

public sealed class OperatingPricingTests
{
    static readonly DateOnly Today = new(2026, 12, 16);
    static OperatingRate Rate(string unit, decimal price, string day = "2026-12-16")
        => new(Guid.NewGuid(), unit, price, day, DateTime.UtcNow, Guid.NewGuid());
    static MeterCountRow Row(string unit, long quantity, string day = "2026-12-16", string role = "seller")
        => new(day, "shop", Guid.NewGuid().ToString(), role, "feature", "provider", unit, 1, quantity, 0);
    static UsageCostReading Calculate(IReadOnlyList<MeterCountRow> rows, params OperatingRate[] rates)
        => OperatingPricingService.Calculate(new(MeterReadState.Data, "2026-12-16", "2026-12-16", true, DateTime.UtcNow, rows), rates);

    [Fact]
    public void Only_known_units_with_explicit_valid_prices_and_unpublished_nonpast_dates_are_accepted()
    {
        string? Validate(bool known = true, decimal? price = 1, string day = "2026-12-16", OperatingRate[]? history = null)
            => OperatingRatePolicy.Validate(known, "listing.create", price, day, Today, history ?? []);
        Assert.Null(Validate());
        Assert.Null(Validate(price: 0));
        Assert.Null(Validate(price: OperatingRatePolicy.MaxUnitPrice));
        Assert.True(OperatingRatePolicy.MaxUnitPrice * long.MaxValue <= decimal.MaxValue);
        Assert.Null(Validate(day: "2026-12-17"));
        Assert.Equal("unit_unknown", Validate(known: false));
        Assert.Equal("price_invalid", Validate(price: null));
        Assert.Equal("price_invalid", Validate(price: -1));
        Assert.Equal("price_invalid", Validate(price: decimal.MaxValue));
        Assert.Equal("date_invalid", Validate(day: "2026-02-30"));
        Assert.Equal("date_invalid", Validate(day: "16/12/2026"));
        Assert.Equal("date_past", Validate(day: "2026-12-15"));
        Assert.Equal("date_published", Validate(history: [Rate("listing.create", 1)]));
    }

    [Fact]
    public void Each_day_uses_its_own_latest_applicable_rate_and_quantity_not_entries()
    {
        var first = Rate("listing.create", 2, "2026-12-16");
        var second = Rate("listing.create", 3, "2026-12-18");
        var costs = Calculate([Row("listing.create", 4, "2026-12-17"), Row("listing.create", 5, "2026-12-18")], second, first);
        Assert.Equal(23m, costs.Operations);
        Assert.Equal(first.Id, costs.Lines[0].RateId);
        Assert.Equal(second.Id, costs.Lines[1].RateId);
    }

    [Fact]
    public void Missing_prices_are_distinct_from_an_explicit_free_rate()
    {
        var costs = Calculate([Row("listing.create", 2), Row("deal.create", 3), Row("listing.create", 1, "2026-12-15")], Rate("listing.create", 0));
        Assert.Equal(2, costs.UnpricedRows);
        Assert.Equal(0m, costs.Lines[0].Amount);
        Assert.Null(costs.Lines[1].Amount);
        Assert.Null(costs.Lines[2].Amount);
    }

    [Fact]
    public void Technology_and_operations_are_separate_and_bytes_use_the_actual_quantity()
    {
        var technology = MeterUnitCatalog.Default.Units.First(u => u.Side == MeterSides.Technology);
        var bytes = MeterUnitCatalog.Default.Units.First(u => u.Measure == MeterMeasures.Bytes);
        var costs = Calculate([Row("listing.create", 4), Row(technology.Code, 5)], Rate("listing.create", 2), Rate(technology.Code, 3));
        Assert.Equal(8m, costs.Operations);
        Assert.Equal(15m, costs.Technology);
        var byteCosts = Calculate([Row(bytes.Code, 1000)], Rate(bytes.Code, 0.0001m));
        Assert.Equal(0.1m, Assert.Single(byteCosts.Lines).Amount);
    }

    [Fact]
    public void Seed_unresolved_and_unowned_usage_remains_visible_but_is_not_billed()
    {
        var costs = Calculate([
            Row("listing.create", 2, role: MeterSentinels.Seed),
            Row("listing.create", 3, role: MeterSentinels.Unresolved),
            Row("listing.create", 4) with { Entrepreneur = MeterSentinels.Unowned },
            Row("listing.create", 5) with { Entrepreneur = Guid.Empty.ToString() }
        ], Rate("listing.create", 10));
        Assert.Equal(4, costs.ExcludedRows);
        Assert.Equal(0, costs.UnpricedRows);
        Assert.Equal(0m, costs.Operations);
        Assert.All(costs.Lines, line => Assert.Null(line.Amount));
    }

    [Fact]
    public void Price_publication_is_guarded_and_reachable_and_does_not_change_the_raw_meter()
    {
        var root = ThemeZeroEquivalenceTests.RepoRoot;
        var template = Path.Combine(root, "libs", "templates", "ACommerce.Templates.Customer.Marketplace");
        var endpoint = Assert.Single(WriteEndpointGuardTests.AllMinimalApiEndpoints(), e => e.Route == "/admin/pricing/save").Body;
        Assert.Equal(19, endpoint.Split('\n').Count(line => !string.IsNullOrWhiteSpace(line)));
        Assert.Contains("}).RequireFormBody().DisableAntiforgery();", endpoint);
        Assert.Contains("await using var s = store.LightweightSession();", endpoint);
        Assert.Contains("pricing.PublishAsync(s,", endpoint);
        Assert.Contains("await s.SaveChangesAsync(req.HttpContext.RequestAborted)", endpoint);
        Assert.Contains("catch (JasperFx.ConcurrencyException)", endpoint);
        Assert.True(endpoint.IndexOf("if (!decision.Allowed)", StringComparison.Ordinal) < endpoint.IndexOf("pricing.PublishAsync", StringComparison.Ordinal));
        var page = File.ReadAllText(Path.Combine(template, "Components", "Pages", "Admin", "OperatingPricing.razor"));
        Assert.Contains("<RequirePlatformAdmin>", page);
        Assert.True(page.IndexOf("PlatformGuard.EvaluateAsync", StringComparison.Ordinal) < page.IndexOf("Pricing.RatesAsync", StringComparison.Ordinal));
        Assert.Contains("href=\"/admin/pricing\"", File.ReadAllText(Path.Combine(template, "Components", "Pages", "Admin", "AdminHome.razor")));
        foreach (var name in new[] { "MeterIndex.razor", "MeterStore.razor" })
            Assert.Contains("<UsageCostSummary Reading=\"reading\"", File.ReadAllText(Path.Combine(template, "Components", "Pages", "Admin", name)));
        Assert.DoesNotContain(typeof(MeterCountRow).GetProperties(), property => property.Name is "Amount" or "UnitPrice");
        Assert.Empty(new PlatformSettings().OperatingRates);
    }

    [Fact]
    public void Effective_days_follow_the_meter_timezone()
    {
        Assert.Equal(new DateOnly(2026, 12, 17), OperatingPricingService.Today(new DateTime(2026, 12, 16, 21, 0, 0, DateTimeKind.Utc)));
    }
}
