using System.Text.RegularExpressions;
using System.Xml.Linq;
using ACommerce.Modules.Events;
using ACommerce.Modules.Modules;
using ACommerce.Modules.ReadModels;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

public class ArchitectureBoundaryTests(ITestOutputHelper output)
{
    private static readonly string Root = ThemeZeroEquivalenceTests.RepoRoot;

    private static readonly IReadOnlyDictionary<string, string> NamespaceModules =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Capabilities"] = ModuleKeys.Capabilities,
            ["Composition"] = ModuleKeys.Composition,
            ["Scopes"] = ModuleKeys.Scopes,
            ["Agents"] = ModuleKeys.Agents,
            ["Events"] = ModuleKeys.Events,
            ["ReadModels"] = ModuleKeys.ReadModels,
            ["Modules"] = ModuleKeys.Modules,
        };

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

    private static string ResolveProjectReference(string projectRelativePath, string include)
    {
        var projectDir = Path.GetDirectoryName(Path.Combine(Root, projectRelativePath))!;
        var full = Path.GetFullPath(Path.Combine(projectDir, include));
        return Path.GetRelativePath(Root, full).Replace('\\', '/');
    }

    private static IEnumerable<string> SourceFiles(string relativePath)
    {
        var path = Path.Combine(Root, relativePath);
        if (File.Exists(path))
        {
            yield return path;
            yield break;
        }

        if (!Directory.Exists(path)) yield break;
        foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
        {
            var norm = file.Replace('\\', '/');
            if (norm.Contains("/obj/", StringComparison.Ordinal) ||
                norm.Contains("/bin/", StringComparison.Ordinal)) continue;
            yield return file;
        }
    }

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
                    reference.StartsWith("apps/", StringComparison.OrdinalIgnoreCase) ||
                    reference.Contains("ACommerce.Modules.", StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{path} -> {reference}");

        output.WriteLine($"projects scanned: {projects.Count}; inward violations: {violations.Count}");
        Assert.Empty(violations);
    }

    [Fact]
    public void Extracted_modules_never_reference_templates_or_apps()
    {
        var projects = Projects("libs/modules").ToList();
        Assert.Equal(7, projects.Count);

        var violations = new List<string>();
        foreach (var (path, doc) in projects)
            foreach (var reference in ProjectReferences(doc))
                if (reference.Contains("Templates", StringComparison.OrdinalIgnoreCase) ||
                    reference.Contains("/apps/", StringComparison.OrdinalIgnoreCase) ||
                    reference.StartsWith("apps/", StringComparison.OrdinalIgnoreCase) ||
                    reference.EndsWith("V1.App.csproj", StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{path} -> {reference}");

        output.WriteLine($"module projects scanned: {projects.Count}; outward violations: {violations.Count}");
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
        var moduleDirs = Directory.Exists(Path.Combine(Root, "libs/modules"))
            ? Directory.EnumerateDirectories(Path.Combine(Root, "libs/modules")).ToList()
            : [];
        var manifestsDir = Path.Combine(Root, "libs/core/ACommerce.Platform.Manifests");
        if (Directory.Exists(manifestsDir)) moduleDirs.Add(manifestsDir);

        Assert.Equal(8, moduleDirs.Count);

        var violations = new List<string>();
        var scanned = 0;
        foreach (var folder in moduleDirs)
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                scanned++;
                var doc = XDocument.Load(file);
                if (doc.Root?.Attribute("Sdk")?.Value.Contains("Web", StringComparison.OrdinalIgnoreCase) == true)
                    violations.Add($"{Path.GetRelativePath(Root, file)} uses Web SDK");
                foreach (var framework in doc.Descendants("FrameworkReference"))
                {
                    var name = (string?)framework.Attribute("Include") ?? "";
                    if (name.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase))
                        violations.Add($"{Path.GetRelativePath(Root, file)} references {name}");
                }
                foreach (var package in doc.Descendants("PackageReference"))
                {
                    var name = (string?)package.Attribute("Include") ?? "";
                    if (name.Contains("Marten", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Wolverine", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase))
                        violations.Add($"{Path.GetRelativePath(Root, file)} references package {name}");
                }
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                var norm = file.Replace('\\', '/');
                if (norm.Contains("/obj/", StringComparison.Ordinal) ||
                    norm.Contains("/bin/", StringComparison.Ordinal)) continue;
                scanned++;
                var text = File.ReadAllText(file);
                foreach (var forbidden in new[]
                         {
                             "Marten", "IDocumentSession", "IDocumentStore",
                             "HttpClient", "HttpRequest", "IEndpointRouteBuilder",
                             "Microsoft.AspNetCore",
                         })
                    if (text.Contains(forbidden, StringComparison.Ordinal))
                        violations.Add($"{Path.GetRelativePath(Root, file)} contains {forbidden}");
            }
        }

        Assert.True(scanned >= 20, $"ouja: scanned only {scanned} module files.");
        Assert.Empty(violations);
    }

    [Fact]
    public void Pure_modules_declare_acyclic_boundaries_and_do_not_cross_them()
    {
        var graph = ModuleCatalog.ValidateGraph();
        output.WriteLine($"modules: {ModuleCatalog.All.Count}; graph violations: {graph.Count}");
        Assert.Empty(graph);

        var knownModules = ModuleCatalog.All.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var projectToModule = ModuleCatalog.All.ToDictionary(m => m.ProjectPath, m => m.Key, StringComparer.Ordinal);
        var violations = new List<string>();
        var scanned = 0;

        foreach (var descriptor in ModuleCatalog.All)
        {
            Assert.Contains(descriptor.Key, knownModules);
            if (!File.Exists(Path.Combine(Root, descriptor.ProjectPath)))
                violations.Add($"{descriptor.Key} project missing at {descriptor.ProjectPath}");
            if (descriptor.ProjectPath.StartsWith("libs/templates/", StringComparison.Ordinal))
                violations.Add($"{descriptor.Key} project lives inside templates");
            if (descriptor.ProjectPath.StartsWith("apps/", StringComparison.Ordinal))
                violations.Add($"{descriptor.Key} project lives inside apps");

            foreach (var dependency in descriptor.DependsOn)
                if (!knownModules.Contains(dependency))
                    violations.Add($"{descriptor.Key} -> {dependency} (unknown)");

            foreach (var owned in descriptor.OwnedPaths)
            {
                var full = Path.Combine(Root, owned);
                if (!File.Exists(full) && !Directory.Exists(full))
                    violations.Add($"{descriptor.Key} owns missing {owned}");
            }

            var declared = descriptor.DependsOn.ToHashSet(StringComparer.Ordinal);
            foreach (var file in descriptor.OwnedPaths.SelectMany(SourceFiles))
            {
                scanned++;
                var text = File.ReadAllText(file);
                foreach (Match match in Regex.Matches(text, @"(?<![/\\])ACommerce\.Modules\.([A-Za-z]+)\b"))
                {
                    if (!NamespaceModules.TryGetValue(match.Groups[1].Value, out var dependency)) continue;
                    if (dependency == descriptor.Key) continue;
                    if (!declared.Contains(dependency))
                        violations.Add(
                            $"{Path.GetRelativePath(Root, file)}: {descriptor.Key} -> {dependency} undeclared");
                }
            }

            var doc = XDocument.Load(Path.Combine(Root, descriptor.ProjectPath));
            var referencedModuleKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reference in ProjectReferences(doc))
            {
                var resolved = ResolveProjectReference(descriptor.ProjectPath, reference);
                if (!projectToModule.TryGetValue(resolved, out var referencedModule)) continue;
                referencedModuleKeys.Add(referencedModule);
                if (!declared.Contains(referencedModule))
                    violations.Add($"{descriptor.Key} project -> {referencedModule} undeclared");
            }

            if (descriptor.ProjectPath.StartsWith("libs/modules/", StringComparison.Ordinal))
            {
                var declaredModuleProjects = declared
                    .Where(key => ModuleCatalog.Find(key)!.ProjectPath.StartsWith("libs/modules/", StringComparison.Ordinal))
                    .ToHashSet(StringComparer.Ordinal);
                if (!declaredModuleProjects.SetEquals(referencedModuleKeys))
                    violations.Add(
                        $"{descriptor.Key} declared [{string.Join(",", declaredModuleProjects.Order())}] " +
                        $"but projects reference [{string.Join(",", referencedModuleKeys.Order())}]");
            }
        }

        var templateCsproj =
            "libs/templates/ACommerce.Templates.Customer.Marketplace/ACommerce.Templates.Customer.Marketplace.csproj";
        var templateDoc = XDocument.Load(Path.Combine(Root, templateCsproj));
        var templateRefs = ProjectReferences(templateDoc)
            .Select(reference => ResolveProjectReference(templateCsproj, reference))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var descriptor in ModuleCatalog.All)
            if (!templateRefs.Contains(descriptor.ProjectPath))
                violations.Add($"template does not reference module project {descriptor.ProjectPath}");

        var services = Path.Combine(Root, "libs/templates/ACommerce.Templates.Customer.Marketplace/Services");
        foreach (var legacy in new[]
                 {
                     "Capabilities", "Composition", "Scopes", "Agents",
                     "Events", "ReadModels", "Modules"
                 })
            if (Directory.Exists(Path.Combine(services, legacy)))
                violations.Add($"legacy module source still exists under template Services/{legacy}");

        Assert.True(scanned > 0, "ouja: no pure module source scanned.");
        Assert.Empty(violations);
    }

    [Fact]
    public void No_old_template_module_namespace_references_remain()
    {
        var pattern = new Regex(
            @"ACommerce\.Templates\.Customer\.Marketplace\.Services\.(Capabilities|Composition|Scopes|Agents|Events|ReadModels|Modules)\b",
            RegexOptions.Compiled);
        var violations = new List<string>();
        var scanned = 0;

        foreach (var root in new[] { "libs", "tests", "apps", "scripts" })
        {
            var dir = Path.Combine(Root, root);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                var norm = file.Replace('\\', '/');
                if (norm.Contains("/obj/", StringComparison.Ordinal) ||
                    norm.Contains("/bin/", StringComparison.Ordinal) ||
                    norm.Contains("/.git/", StringComparison.Ordinal)) continue;
                if (!(file.EndsWith(".cs", StringComparison.Ordinal) ||
                      file.EndsWith(".razor", StringComparison.Ordinal) ||
                      file.EndsWith(".csproj", StringComparison.Ordinal) ||
                      file.EndsWith(".sh", StringComparison.Ordinal) ||
                      file.EndsWith(".ps1", StringComparison.Ordinal) ||
                      file.EndsWith(".csx", StringComparison.Ordinal))) continue;
                scanned++;
                var text = File.ReadAllText(file);
                if (!pattern.IsMatch(text)) continue;
                violations.Add(Path.GetRelativePath(Root, file));
            }
        }

        Assert.True(scanned > 0, "ouja: no source scanned for old namespaces.");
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
