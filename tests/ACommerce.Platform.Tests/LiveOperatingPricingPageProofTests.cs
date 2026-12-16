using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Components.Pages.Admin;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;
using static ACommerce.Platform.Tests.LiveStoreBirthOnceCharacterizationTests;

namespace ACommerce.Platform.Tests;

// ═══ صَفحَةُ التَسعيرِ حَيَّةً — تَكلِفَةٌ ونِسبَةٌ وتَعطيلٌ، وكُلُّ وَحدَةٍ مُرَتَّبَةٌ بِشُيوعِها ═══════════════════════════
// (‏2026-12-16). **شاشَةٌ لَم تُصَيَّر لَيسَت مُسَلَّمَة**: الصَفحَةُ بِخِدماتِها هِيَ (`HtmlRenderer` عَلى `LiveTemplateDoorHost`)،
// بِبَوّابَةِ `RequirePlatformAdmin` تَقرَأُ كوكيَّ الاستوديو مِن القاعِدَةِ الحَقيقِيَّة، وبِقَرارَينِ مَنشورَينِ فِعلاً في
// وَثيقَةِ الإعدادات: واحِدٌ بِتَكلِفَةٍ ونِسبَة، وآخَرُ مُعَطَّلُ التَسعير.
//
// **وما يُقاس**: (١) كُلُّ وَحدَةٍ في المُعجَمِ لَها صَفٌّ — فَلا وَحدَةَ تُعَدُّ ولا تُرى؛ (٢) قِسمُ المَتجَرِ قَبلَ قِسمِ
// المَنصَّةِ في الصَفحَةِ نَفسِها لا في الجَدوَلِ وَحدَه؛ (٣) الحالاتُ الثَلاثُ مُتَمَيِّزَة: مُسَعَّرَةٌ ومُعَطَّلَةٌ وبِلا قَرار؛
// (٤) السِعرُ المَعروضُ حاصِلُ التَكلِفَةِ والنِسبَةِ لا رَقَمٌ آخَر؛ (٥) الاستِمارَةُ تَسأَلُ تَكلِفَةً ونِسبَةً، ولِكُلِّ
// وَحدَةٍ مُفَعَّلَةٍ رايَةُ تَعطيل؛ (٦) المَجهولُ لا يُرسَمُ لَه صَفٌّ واحِد.
//
// ووَثيقَةُ الإعداداتِ مُفرَدَةٌ في القاعِدَةِ المُشتَرَكَة، فَتُلتَقَطُ قَبلَ الصَفِّ وتُعادُ بَعدَه بِحَرفِها — بُرهانٌ لا
// يُوَرِّثُ غَيرَه حالَةً.
[Collection(LiveProofCollection.Name)]
public class LiveOperatingPricingPageProofTests(ITestOutputHelper output)
{
    private static bool Enabled
        => LiveDealConcurrencyProofTests.Enabled && !string.IsNullOrEmpty(LiveDealConcurrencyProofTests.ConnectionString);

    private const string Priced = "otp.sms.send";
    private const string Disabled = "chat.message";
    private const string Unset = "review.create";
    private const decimal Cost = 0.731m;
    private const decimal Margin = 25m;

    private static async Task<string> RenderAsync(LiveTemplateDoorHost host, string? token)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var ctx = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        ctx.Request.Scheme = "http";
        ctx.Request.Host = new HostString("localhost");
        ctx.Request.Path = "/admin/pricing";
        if (token is not null) ctx.Request.Headers.Cookie = $"{StudioAuth.CookieName}={token}";
        if (scope.ServiceProvider.GetService<IHttpContextAccessor>() is { } accessor) accessor.HttpContext = ctx;
        if (scope.ServiceProvider.GetService<NavigationManager>() is Microsoft.AspNetCore.Components.Routing.IHostEnvironmentNavigationManager nav)
            nav.Initialize("http://localhost/", "http://localhost/admin/pricing");
        await using var renderer = new HtmlRenderer(scope.ServiceProvider, NullLoggerFactory.Instance);
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<OperatingPricing>(ParameterView.Empty)).ToHtmlString()));
    }

    /// <summary>صَفُّ وَحدَةٍ كامِلاً — مِن سِمَتِه حَتّى سِمَةِ الصَفِّ التالي (أَو آخِرِ الصَفحَة)، فَلا يَقتَطِعُ طولٌ مَظنونٌ زِرّاً.</summary>
    private static string Row(string html, string unit)
    {
        var at = html.IndexOf($"data-pricing-unit=\"{unit}\"", StringComparison.Ordinal);
        if (at < 0) return "";
        var next = html.IndexOf("data-pricing-unit=\"", at + 1, StringComparison.Ordinal);
        return next < 0 ? html[at..] : html[at..next];
    }

    [Fact]
    public async Task Every_unit_has_a_ranked_row_the_store_side_comes_first_and_the_three_decisions_read_differently()
    {
        if (!Enabled) { output.WriteLine("مُتَخَطّى: WASAYEL_LIVE_PROOF غَيرُ مَضبوط."); return; }
        await using var host = LiveTemplateDoorHost.Build();
        var admin = default(Probe);
        List<OperatingRate>? restore = null;
        try
        {
            admin = await UserAsync(host, consented: false, platformAdmin: true);
            await using (var s = host.Store.LightweightSession())
            {
                var settings = await s.LoadAsync<PlatformSettings>(PlatformSettings.SingletonId) ?? new PlatformSettings();
                restore = [.. settings.OperatingRates];
                settings.OperatingRates.Clear();
                settings.OperatingRates.Add(new OperatingRate(Guid.NewGuid(), Priced,
                    OperatingRatePolicy.PriceOf(Cost, Margin), "2026-01-01", DateTime.UtcNow, admin.User.Id, Cost, Margin, false));
                settings.OperatingRates.Add(new OperatingRate(Guid.NewGuid(), Disabled,
                    0m, "2026-01-01", DateTime.UtcNow, admin.User.Id, 0m, 0m, true));
                s.Store(settings);
                await s.SaveChangesAsync();
            }

            var page = await RenderAsync(host, admin.Token);
            var anonymous = await RenderAsync(host, null);

            var rows = System.Text.RegularExpressions.Regex.Matches(page, "data-pricing-unit=\"").Count;
            var customers = page.IndexOf("data-pricing-audience=\"store_customer\"", StringComparison.Ordinal);
            var platform = page.IndexOf("data-pricing-audience=\"platform_admin\"", StringComparison.Ordinal);
            output.WriteLine($"[تَسعير] صُفوفُ الوَحَدات {rows} مِن {MeterUnitCatalog.Default.Units.Count} · قِسمُ المَتجَرِ عِندَ {customers} وقِسمُ المَنصَّةِ عِندَ {platform} · "
                             + $"صُفوفُ المَجهول {System.Text.RegularExpressions.Regex.Matches(anonymous, "data-pricing-unit=\"").Count}");

            Assert.Equal(MeterUnitCatalog.Default.Units.Count, rows);
            Assert.All(MeterUnitCatalog.Default.Units, u => Assert.Contains($"data-pricing-unit=\"{u.Code}\"", page, StringComparison.Ordinal));
            Assert.True(customers >= 0 && platform > customers, "قِسمُ وَحَداتِ المَنصَّةِ سَبَقَ قِسمَ وَحَداتِ المَتجَر.");

            Assert.Contains("data-pricing-state=\"priced\"", Row(page, Priced), StringComparison.Ordinal);
            Assert.Contains("data-pricing-state=\"disabled\"", Row(page, Disabled), StringComparison.Ordinal);
            Assert.Contains("data-pricing-state=\"unset\"", Row(page, Unset), StringComparison.Ordinal);

            // ‏السِعرُ المَعروضُ حاصِلُ التَكلِفَةِ والنِسبَة — لا التَكلِفَةُ وَحدَها ولا رَقَمٌ مَكتوبٌ بِاليَد.
            Assert.Equal(0.91375m, OperatingRatePolicy.PriceOf(Cost, Margin));
            Assert.Contains("0.91375", Row(page, Priced), StringComparison.Ordinal);

            // ‏الاستِمارَةُ تَسأَلُ تَكلِفَةً ونِسبَةً لا سِعراً خاماً، ولِلمُفَعَّلَةِ رايَةُ تَعطيل.
            Assert.Contains("name=\"cost\"", page, StringComparison.Ordinal);
            Assert.Contains("name=\"margin\"", page, StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"price\"", page, StringComparison.Ordinal);
            Assert.Contains("name=\"free\"", Row(page, Priced), StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"free\"", Row(page, Disabled), StringComparison.Ordinal);

            Assert.DoesNotContain("data-pricing-unit=\"", anonymous, StringComparison.Ordinal);
        }
        finally
        {
            if (restore is not null)
            {
                await using var s = host.Store.LightweightSession();
                var settings = await s.LoadAsync<PlatformSettings>(PlatformSettings.SingletonId) ?? new PlatformSettings();
                settings.OperatingRates = restore;
                s.Store(settings);
                await s.SaveChangesAsync();
            }
            await CleanAsync(host, new[] { admin }.OfType<Probe>());
        }
    }
}
