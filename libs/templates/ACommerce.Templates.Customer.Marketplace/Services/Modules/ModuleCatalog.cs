namespace ACommerce.Templates.Customer.Marketplace.Services.Modules;

public static class ModuleKeys
{
    public const string Capabilities = "capabilities";
    public const string Composition = "composition";
    public const string Manifests = "manifests";
    public const string Scopes = "scopes";
    public const string Agents = "agents";
    public const string Events = "events";
    public const string ReadModels = "read-models";
    public const string Modules = "modules";
}

public sealed record ModuleDescriptor(
    string Key,
    string DisplayName,
    string OwnerLayer,
    IReadOnlyList<string> DependsOn,
    IReadOnlyList<string> OwnedPaths,
    IReadOnlyList<string> PublishedEventTypes,
    IReadOnlyList<string> OwnedReadModels);

public static class ModuleCatalog
{
    private static readonly IReadOnlyList<ModuleDescriptor> Descriptors =
    [
        new(
            ModuleKeys.Capabilities,
            "Capabilities",
            "domain",
            [],
            ["Services/Capabilities"],
            [],
            []),
        new(
            ModuleKeys.Composition,
            "Store composition",
            "domain",
            [],
            ["Services/Composition"],
            [
                "composition.draft_created",
                "composition.draft_updated",
                "composition.published",
                "composition.rolled_back"
            ],
            []),
        new(
            ModuleKeys.Manifests,
            "Store manifests",
            "domain",
            [ModuleKeys.Capabilities, ModuleKeys.Composition, ModuleKeys.Scopes],
            ["Services/Manifests"],
            [],
            []),
        new(
            ModuleKeys.Scopes,
            "Scopes",
            "domain",
            [],
            ["Services/Scopes"],
            [],
            []),
        new(
            ModuleKeys.Agents,
            "Scoped agents",
            "domain",
            [ModuleKeys.Composition, ModuleKeys.Scopes],
            ["Services/Agents"],
            [],
            []),
        new(
            ModuleKeys.Modules,
            "Module boundaries",
            "domain",
            [],
            ["Services/Modules"],
            [],
            []),
        new(
            ModuleKeys.Events,
            "Domain events",
            "domain",
            [ModuleKeys.Composition, ModuleKeys.Modules, ModuleKeys.Scopes],
            ["Services/Events", "Services/DomainEventOutbox.cs"],
            [],
            []),
        new(
            ModuleKeys.ReadModels,
            "Read models",
            "domain",
            [ModuleKeys.Events, ModuleKeys.Modules, ModuleKeys.Scopes],
            ["Services/ReadModels", "Services/Projections"],
            [],
            ["store-activity"]),
    ];

    public static IReadOnlyList<ModuleDescriptor> All => Descriptors;

    public static ModuleDescriptor? Find(string? key) =>
        string.IsNullOrWhiteSpace(key)
            ? null
            : Descriptors.FirstOrDefault(d =>
                string.Equals(d.Key, key, StringComparison.Ordinal));

    public static bool IsKnown(string? key) => Find(key) is not null;

    public static IReadOnlyList<string> DependenciesOf(string key) =>
        Find(key)?.DependsOn ?? Array.Empty<string>();

    public static IReadOnlyList<string> ValidateGraph()
    {
        var violations = new List<string>();
        var known = Descriptors.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var byKey = Descriptors.ToDictionary(d => d.Key, StringComparer.Ordinal);

        foreach (var descriptor in Descriptors)
        {
            foreach (var dependency in descriptor.DependsOn)
            {
                if (!known.Contains(dependency))
                    violations.Add($"{descriptor.Key} depends on unknown module {dependency}");
                else if (string.Equals(dependency, descriptor.Key, StringComparison.Ordinal))
                    violations.Add($"{descriptor.Key} depends on itself");
            }
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Visit(string key)
        {
            if (visited.Contains(key)) return;
            if (!visiting.Add(key))
            {
                violations.Add($"module dependency cycle reaches {key}");
                return;
            }

            foreach (var dependency in byKey[key].DependsOn)
                if (known.Contains(dependency))
                    Visit(dependency);

            visiting.Remove(key);
            visited.Add(key);
        }

        foreach (var descriptor in Descriptors)
            Visit(descriptor.Key);

        return violations;
    }
}
