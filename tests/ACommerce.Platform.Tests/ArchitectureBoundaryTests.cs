using System.Xml.Linq;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

public class ArchitectureBoundaryTests(ITestOutputHelper output)
{
    private static readonly string Root = ThemeZeroEquivalenceTests.RepoRoot;

    private static IEnumerable<(string Path, XDocument Doc)> Projects(params string[] roots)
    {
        foreach (var root in roots)
        {
            var dir = Path.Combine(Root, root);
            if (!Directory.Exists(dir)) continue;

            foreach (var file in Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories))
            {
                var norm = file.Replace('\\', '/');
                if (norm.Contains("/bin/", StringComparison.Ordinal) ||
                    norm.Contains("/obj/", StringComparison.Ordinal)) continue;
                yield return (Path.GetRelativePath(Root, file).Replace('\\', '/'), XDocument.Load(file));
            }
        }
    }

    private static IReadOnlyList<string> ProjectReferences(XDocument doc)
        => doc.Descendants("ProjectReference")
            .Select(e => (string?)e.Attribute("Include"))
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Replace('\\', '/'))
            .ToList();

    [Fact]
    public void Core_and_kits_never_reference_templates_or_apps()
    {
        var projects = Projects("libs/core", "libs/kits").ToList();
        Assert.True(projects.Count >= 20, $"ouja: scanned only {projects.Count} projects.");

        var violations = new List<string>();
        foreach (var (path, doc) in projects)
            foreach (var reference in ProjectReferences(doc))
                if (reference.Contains("Templates", StringComparison.OrdinalIgnoreCase) ||
                    reference.Contains("/apps/", StringComparison.OrdinalIgnoreCase) ||
                    reference.StartsWith("apps/", StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{path} -> {reference}");

        output.WriteLine($"projects scanned: {projects.Count}; inward violations: {violations.Count}");
        Assert.Empty(violations);
    }

    [Fact]
    public void Provider_catalogue_remains_a_pure_definition_library()
    {
        var path = Path.Combine(Root, "libs/core/ACommerce.Platform.Providers/ACommerce.Platform.Providers.csproj");
        var doc = XDocument.Load(path);

        Assert.Empty(doc.Descendants("PackageReference"));
        Assert.Empty(doc.Descendants("FrameworkReference"));

        var refs = ProjectReferences(doc);
        Assert.Equal(new[] { "../ACommerce.Platform.Flows/ACommerce.Platform.Flows.csproj" }, refs);
    }

    [Fact]
    public void New_architecture_folders_have_no_http_or_marten_dependency()
    {
        var services = Path.Combine(Root, "libs/templates/ACommerce.Templates.Customer.Marketplace/Services");
        var pureFolders = new[] { "Capabilities", "Composition", "Scopes" }
            .Select(f => Path.Combine(services, f))
            .Where(Directory.Exists)
            .ToList();

        if (pureFolders.Count == 0)
        {
            output.WriteLine("no architecture folders yet (phase 0 baseline)");
            return;
        }

        var violations = new List<string>();
        var scanned = 0;
        foreach (var folder in pureFolders)
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                var text = File.ReadAllText(file);
                foreach (var forbidden in new[]
                         {
                             "Marten", "IDocumentSession", "IDocumentStore",
                             "HttpClient", "HttpRequest", "IEndpointRouteBuilder",
                         })
                    if (text.Contains(forbidden, StringComparison.Ordinal))
                        violations.Add($"{Path.GetRelativePath(Root, file)} contains {forbidden}");
            }

        Assert.True(scanned > 0, "ouja: folders exist but no source was scanned.");
        Assert.Empty(violations);
    }
}
