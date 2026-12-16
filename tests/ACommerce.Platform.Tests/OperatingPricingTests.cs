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
    public void Only_known_units_with_valid_cost_margin_and_unpublished_nonpast_dates_are_accepted()
    {
        string? Validate(bool known = true, decimal? cost = 1, decimal? margin = 0, bool free = false,
                         string day = "2026-12-16", OperatingRate[]? history = null)
            => OperatingRatePolicy.Validate(known, "listing.create", cost, margin, free, day, Today, history ?? []);
        Assert.Null(Validate());
        Assert.Null(Validate(cost: 0));
        Assert.Null(Validate(margin: OperatingRatePolicy.MaxMarginPercent, cost: 0));
        Assert.Null(Validate(cost: OperatingRatePolicy.MaxUnitPrice));
        Assert.True(OperatingRatePolicy.MaxUnitPrice * long.MaxValue <= decimal.MaxValue);
        Assert.Null(Validate(day: "2026-12-17"));
        Assert.Equal("unit_unknown", Validate(known: false));
        Assert.Equal("cost_invalid", Validate(cost: null));
        Assert.Equal("cost_invalid", Validate(cost: -1));
        Assert.Equal("cost_invalid", Validate(cost: decimal.MaxValue));
        Assert.Equal("margin_invalid", Validate(margin: null));
        Assert.Equal("margin_invalid", Validate(margin: -1));
        Assert.Equal("margin_invalid", Validate(margin: OperatingRatePolicy.MaxMarginPercent + 1));
        // ‏السَقفُ يُحرَسُ بَعدَ الضَربِ أَيضاً: تَكلِفَةٌ مَقبولَةٌ ونِسبَةٌ مَقبولَةٌ قَد يَتَجاوَزُ حاصِلُهُما سَقفَ السِعر.
        Assert.Equal("price_invalid", Validate(cost: OperatingRatePolicy.MaxUnitPrice, margin: 1));
        // ‏وقَرارُ التَعطيلِ لا يَسأَلُ عَن تَكلِفَةٍ ولا نِسبَة — ويَبقى تاريخُه مَحروساً.
        Assert.Null(Validate(free: true, cost: null, margin: null));
        Assert.Equal("date_invalid", Validate(day: "2026-02-30"));
        Assert.Equal("date_invalid", Validate(day: "16/12/2026"));
        Assert.Equal("date_past", Validate(day: "2026-12-15"));
        Assert.Equal("date_past", Validate(free: true, cost: null, margin: null, day: "2026-12-15"));
        Assert.Equal("date_published", Validate(history: [Rate("listing.create", 1)]));
    }

    /// <summary><b>السِعرُ حاصِلُ التَكلِفَةِ والنِسبَة</b>، مُقَرَّباً نُزولاً إلى اثنَتَي عَشرَةَ مَنزِلَة — فَبايتُ الرَفعِ (كَسرٌ
    /// في حُدودِ ‏10⁻¹¹ ريال) يَبقى سِعراً ولا يَصيرُ صِفراً بِالتَقريب.</summary>
    [Fact]
    public void The_price_is_the_cost_plus_its_margin_and_a_byte_sized_cost_survives_the_rounding()
    {
        Assert.Equal(1m, OperatingRatePolicy.PriceOf(1m, 0m));
        Assert.Equal(1.25m, OperatingRatePolicy.PriceOf(1m, 25m));
        Assert.Equal(0.48m, OperatingRatePolicy.PriceOf(0.12m, 300m));
        Assert.Equal(0.00000000007m, OperatingRatePolicy.PriceOf(0.00000000007m, 0m));
        Assert.NotEqual(0m, OperatingRatePolicy.PriceOf(0.00000000007m, 300m));
        // ‏التَقريبُ نُزولاً لِصالِحِ المَتجَر: ما دونَ المَنزِلَةِ الثانِيَةَ عَشرَةَ يَسقُطُ ولا يُرفَع.
        Assert.Equal(0.000000000001m, OperatingRatePolicy.PriceOf(0.0000000000019m, 0m));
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
        Assert.Equal(20, endpoint.Split('\n').Count(line => !string.IsNullOrWhiteSpace(line)));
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

    /// <summary><b>تَعطيلُ تَسعيرِ وَحدَةٍ قَرارٌ مَنشورٌ لا فَراغ</b>: يُحسَبُ صِفراً مِن يَومِ سَرَيانِه، والأَيّامُ الَّتي قَبلَه
    /// تَبقى بِقَرارِها السابِق — وفَرقُه عَن «لا قَرار» أَنّ الأَخيرَ لا يُحسَبُ أَصلاً ويَبقى الصَفُّ غَيرَ مُسَعَّر.</summary>
    [Fact]
    public void Disabling_a_unit_is_a_dated_decision_that_bills_zero_and_leaves_the_days_before_it_priced()
    {
        var priced = new OperatingRate(Guid.NewGuid(), "listing.create", 8m, "2026-12-16",
            DateTime.UtcNow, Guid.NewGuid(), 2m, 300m, false);
        var disabled = new OperatingRate(Guid.NewGuid(), "listing.create", 0m, "2026-12-18",
            DateTime.UtcNow, Guid.NewGuid(), 0m, 0m, true);
        var costs = Calculate(
            [Row("listing.create", 3, "2026-12-17"), Row("listing.create", 5, "2026-12-18"), Row("deal.create", 7)],
            priced, disabled);
        Assert.Equal(24m, costs.Lines[0].Amount);
        Assert.Equal(0m, costs.Lines[1].Amount);
        Assert.Equal(disabled.Id, costs.Lines[1].RateId);
        Assert.Null(costs.Lines[2].Amount);
        Assert.Equal(1, costs.UnpricedRows);
        Assert.Equal(24m, costs.Operations);
    }

    /// <summary>
    /// <para><b>الدَليلُ المَرجِعِيُّ يُغَطّي كُلَّ وَحدَةٍ مَرَّةً واحِدَة</b> — وَحدَةٌ بِلا صَفٍّ فيه لا تَظهَرُ في صَفحَةِ التَسعير،
    /// وصَفٌّ بِلا وَحدَةٍ يُسَمّي ما لا يُعَدّ. وتَرتيبُه فَريدٌ مُتَّصِلٌ (التَرتيبُ بِالشُيوعِ لا يَحتَمِلُ رَقَمَين لِمَوضِع)،
    /// وجُمهورُه مِن قائِمَةٍ مُغلَقَة، <b>وأَولَوِيَّتُه مَكتوبَةٌ في الأَرقام</b>: ما يَستَهلِكُه المَتجَرُ أَسبَقُ مِن كُلِّ ما
    /// يَستَهلِكُه جانِبُ المَنصَّة، ولا وَحدَةَ مِن جانِبِ المَنصَّةِ يوصى بِتَسعيرِها.</para>
    /// </summary>
    [Fact]
    public void The_guide_covers_every_unit_once_ranks_the_store_side_first_and_prices_nothing_on_the_platform_side()
    {
        var units = MeterUnitCatalog.Default.Units.Select(u => u.Code).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(units, OperatingUnitGuide.All.Select(a => a.Unit).Order(StringComparer.Ordinal));
        Assert.Equal(OperatingUnitGuide.All.Count, OperatingUnitGuide.All.Select(a => a.Rank).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, OperatingUnitGuide.All.Count), OperatingUnitGuide.All.Select(a => a.Rank).Order());
        Assert.All(OperatingUnitGuide.All, a => Assert.Contains(a.Audience, OperatingUnitAudiences.All));
        Assert.All(OperatingUnitGuide.All, a => Assert.True(a.EstimatedCostSar >= 0 && a.SuggestedMarginPercent >= 0
            && a.SuggestedMarginPercent <= OperatingRatePolicy.MaxMarginPercent, a.Unit));
        Assert.All(OperatingUnitGuide.All, a => Assert.True(a.Priced || a.SuggestedMarginPercent == 0m, a.Unit));

        var platform = OperatingUnitGuide.Of(OperatingUnitAudiences.PlatformAdmin);
        var customer = OperatingUnitGuide.Of(OperatingUnitAudiences.StoreCustomer);
        Assert.NotEmpty(platform);
        Assert.True(customer.Max(a => a.Rank) < platform.Min(a => a.Rank),
            "وَحدَةُ مَنصَّةٍ سَبَقَت وَحدَةَ مَتجَرٍ في التَرتيب — والأَولَوِيَّةُ لِما يَستَهلِكُه المَتجَر.");
        Assert.DoesNotContain(platform, a => a.Priced);
        Assert.Contains(customer, a => a.Priced);
    }

    /// <summary><b>ولا يَدخُلُ الدَليلُ حِساباً</b> (وهُوَ شَرطُ «التَسعيرُ مِن خارِجِ الكود»): خِدمَةُ الحِسابِ والنَشرِ لا تَذكُرُه
    /// بِحَرفِه — المَحسوبُ هُوَ القَرارُ المَنشورُ في وَثيقَةِ الإعداداتِ وَحدَه، والدَليلُ يَملَأُ استِمارَةً ويَقترِح.</summary>
    [Fact]
    public void The_billing_path_never_reads_the_reference_guide()
    {
        var service = File.ReadAllText(Path.Combine(ThemeZeroEquivalenceTests.RepoRoot,
            "libs", "templates", "ACommerce.Templates.Customer.Marketplace",
            "Services", "Subscriptions", "OperatingPricingService.cs"));
        var policy = File.ReadAllText(Path.Combine(ThemeZeroEquivalenceTests.RepoRoot,
            "libs", "kits", "Subscriptions", "ACommerce.Kit.Subscriptions.Core", "OperatingRate.cs"));
        Assert.True(service.Length > 300 && policy.Length > 300, "أَداةٌ عَمياء: مَصدَرٌ لَم يُقرَأ.");
        Assert.DoesNotContain("OperatingUnitGuide", service, StringComparison.Ordinal);
        Assert.DoesNotContain("OperatingUnitGuide", policy, StringComparison.Ordinal);
    }
}
