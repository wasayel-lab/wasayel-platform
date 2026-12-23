using ACommerce.Templates.Customer.Marketplace.Components.Pages.Admin;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

// ═══ تَوصيفُ تَعطيلِ حاضِنَةِ المُشرِفِ (‏2026-12-23) ═══
//
// كانَت هذِه الشَهادةُ تُثبِّتُ جَلَساتِ المَنَصَّةِ وَأَبوابَ `/admin/incubator/*`. أُطفِئَ التَحليلُ مِن كُلِّ أَقسامِ المَنَصَّة،
// فَصارات الشَهادةُ تُثبِّتُ الغِيابَ: لا خُدمَةَ تَحليلٍ في صَفحاتِ الحاضِنَةِ، ولا بابَ في المَصدَر.

public class LiveAdminIncubatorPlatformSessionCharacterizationTests(ITestOutputHelper output)
{
    private const string Template = "libs/templates/ACommerce.Templates.Customer.Marketplace";

    [Fact]
    public void The_incubator_pages_and_doors_are_retired()
    {
        var pages = new[] { "IncubatorHome.razor", "IncubatorWizard.razor", "IncubatorStudy.razor" }
            .Select(p => File.ReadAllText(Path.Combine(ThemeZeroEquivalenceTests.RepoRoot, Template, "Components/Pages/Admin", p)))
            .ToList();
        output.WriteLine($"صَفَحاتٌ مَفحوصَة: {pages.Count}");
        Assert.All(pages, p =>
        {
            Assert.Contains("admin.incubator.retired", p, StringComparison.Ordinal);
            Assert.DoesNotContain("FeasibilityAnalysisService", p, StringComparison.Ordinal);
            Assert.DoesNotContain("/analyze", p, StringComparison.Ordinal);
            Assert.DoesNotContain("action=\"/admin/incubator", p, StringComparison.Ordinal);
        });
        Assert.True(typeof(IncubatorWizard).IsAssignableTo(typeof(Microsoft.AspNetCore.Components.IComponent)));
        Assert.True(typeof(IncubatorStudy).IsAssignableTo(typeof(Microsoft.AspNetCore.Components.IComponent)));
    }
}
