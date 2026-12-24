using System.Text.RegularExpressions;
using System.Xml.Linq;
using ACommerce.Templates.Customer.Marketplace.Services.Events;
using ACommerce.Templates.Customer.Marketplace.Services.Modules;
using ACommerce.Templates.Customer.Marketplace.Services.ReadModels;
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
        var pureFolders = new[]
            {
                "Capabilities", "Composition", "Scopes", "Agents",
                "Events", "ReadModels", "Modules"
            }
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

    private static readonly (string Folder, string Module)[] PureModules =
    [
        ("Capabilities", ModuleKeys.Capabilities),
        ("Composition", ModuleKeys.Composition),
        ("Scopes", ModuleKeys.Scopes),
        ("Agents", ModuleKeys.Agents),
        ("Events", ModuleKeys.Events),
        ("ReadModels", ModuleKeys.ReadModels),
        ("Modules", ModuleKeys.Modules),
    ];

    [Fact]
    public void Pure_modules_declare_acyclic_boundaries_and_do_not_cross_them()
    {
        var graph = ModuleCatalog.ValidateGraph();
        output.WriteLine($"modules: {ModuleCatalog.All.Count}; graph violations: {graph.Count}");
        Assert.Empty(graph);

        var services = Path.Combine(Root, "libs/templates/ACommerce.Templates.Customer.Marketplace/Services");
        var pureByFolder = PureModules.ToDictionary(x => x.Folder, x => x.Module, StringComparer.Ordinal);
        var knownModules = ModuleCatalog.All.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var violations = new List<string>();
        var scanned = 0;

        foreach (var descriptor in ModuleCatalog.All)
        {
            if (!knownModules.Contains(descriptor.Key))
                violations.Add($"unknown module {descriptor.Key}");
            foreach (var dependency in descriptor.DependsOn)
                if (!knownModules.Contains(dependency))
                    violations.Add($"{descriptor.Key} -> {dependency} (unknown)");
            foreach (var owned in descriptor.OwnedPaths)
            {
                var path = Path.Combine(services, owned.Replace("Services/", "", StringComparison.Ordinal));
                if (!File.Exists(path) && !Directory.Exists(path) && owned.Contains('/'))
                    violations.Add($"{descriptor.Key} owns missing {owned}");
            }
        }

        foreach (var (folder, module) in PureModules)
        {
            var dir = Path.Combine(services, folder);
            Assert.True(Directory.Exists(dir), $"missing pure folder {folder}");
            var declared = ModuleCatalog.DependenciesOf(module).ToHashSet(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                var text = File.ReadAllText(file);
                foreach (Match match in Regex.Matches(
                             text,
                             @"ACommerce\.Templates\.Customer\.Marketplace\.Services\.([A-Za-z]+)"))
                {
                    var referenced = match.Groups[1].Value;
                    if (!pureByFolder.TryGetValue(referenced, out var dependency) || dependency == module)
                        continue;
                    if (!declared.Contains(dependency))
                        violations.Add(
                            $"{Path.GetRelativePath(Root, file)}: {module} -> {dependency} undeclared");
                }
            }
        }

        Assert.True(scanned > 0, "ouja: no pure module source scanned.");
        Assert.Empty(violations);
    }

    [Fact]
    public void Event_and_read_model_catalogues_match_declared_module_ownership()
    {
        var composition = ModuleCatalog.Find(ModuleKeys.Composition)!;
        Assert.Equal(
            DomainEventCatalog.All.Select(d => d.EventType).Order(StringComparer.Ordinal),
            composition.PublishedEventTypes.Order(StringComparer.Ordinal));
        Assert.All(DomainEventCatalog.All, descriptor =>
        {
            Assert.True(ModuleCatalog.IsKnown(composition.Key));
            Assert.Equal(DomainEventAggregateTypes.StoreComposition, descriptor.AggregateType);
            Assert.Equal(DomainEventCatalog.CurrentSchemaVersion, descriptor.SchemaVersion);
            Assert.True(DomainEventTypes.IsKnown(descriptor.EventType));
            Assert.Equal(descriptor.EventType, DomainEventCatalog.Find(descriptor.EventType)!.EventType);
        });
        Assert.NotNull(DomainEventCatalog.Find(DomainEventTypes.StoreCompositionPublished));
        Assert.Null(DomainEventCatalog.Find("composition.unknown"));

        var readModels = ModuleCatalog.Find(ModuleKeys.ReadModels)!;
        Assert.Equal(
            ReadModelCatalog.All.Select(d => d.Key).Order(StringComparer.Ordinal),
            readModels.OwnedReadModels.Order(StringComparer.Ordinal));
        foreach (var descriptor in ReadModelCatalog.All)
        {
            Assert.Equal(ModuleKeys.ReadModels, descriptor.Module);
            Assert.Equal(StoreActivityReadModel.DocumentId, descriptor.DocumentId);
            Assert.All(descriptor.SourceEventTypes, type => Assert.True(DomainEventCatalog.IsKnown(type)));
            Assert.NotNull(ReadModelCatalog.Find(descriptor.Key));
        }
    }
}
