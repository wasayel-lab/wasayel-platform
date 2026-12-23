using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

// ═══ وَكيلُ التَحليلِ مُعَطَّلٌ عَن كُلِّ أَقسامِ المَنَصَّة (‏2026-12-23) ═══
//
// أُزيلَت نِقاطُ `/admin/incubator/*` كُلُّها، وصارَت صَفَحاتُ الحاضِنَةِ نَصَّ إيقافٍ ساكِتاً بِلا استِمارَةٍ ولا بابٍ ولا حَقنِ خِدمَةِ تَحليل.

public class AdminIncubatorPlatformSessionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("/admin/incubator/start")]
    [InlineData("/admin/incubator/{id:guid}/answer")]
    [InlineData("/admin/incubator/{id:guid}/analyze")]
    [InlineData("/admin/incubator/restart")]
    public void A_retired_admin_incubator_route_is_mapped_by_no_endpoint(string route)
    {
        var all = WriteEndpointGuardTests.AllMinimalApiEndpoints().ToList();
        output.WriteLine($"نِقاطٌ مَفحوصَة: {all.Count} · المَسارُ المُعَطَّل: {route}");
        Assert.DoesNotContain(all, e => e.Route == route);
    }

    [Theory]
    [InlineData("IncubatorHome.razor")]
    [InlineData("IncubatorWizard.razor")]
    [InlineData("IncubatorStudy.razor")]
    public void The_incubator_pages_show_only_the_retired_notice(string page)
    {
        var code = WriteEndpointGuardTests.StripMarkupComments(File.ReadAllText(Path.Combine(ThemeZeroEquivalenceTests.RepoRoot,
            "libs/templates/ACommerce.Templates.Customer.Marketplace/Components/Pages/Admin", page)));
        Assert.Contains("admin.incubator.retired", code, StringComparison.Ordinal);
        foreach (var gone in new[] { "FeasibilityAnalysisService", "LoadPlatformAsync", "<form", "<textarea", "analyze" })
            Assert.DoesNotContain(gone, code, StringComparison.OrdinalIgnoreCase);
    }
}
