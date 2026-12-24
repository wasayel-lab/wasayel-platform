using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace ACommerce.Platform.Manifests;

public static class StoreManifestSchema
{
    public const int CurrentVersion = 1;
    public const string SchemaId = "https://wasayel.com/schemas/store-manifest/v1";
    public const string SchemaResourceSuffix = "store-manifest.v1.schema.json";

    private static readonly Lazy<JsonSchema> Cached = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    public static JsonSchema Current => Cached.Value;

    public static string SchemaJson { get; } = ReadSchemaText();

    public static JsonObject SchemaNode => JsonNode.Parse(SchemaJson)!.AsObject();

    private static JsonSchema Load() => JsonSchema.FromText(SchemaJson);

    private static string ReadSchemaText()
    {
        var assembly = typeof(StoreManifestSchema).Assembly;
        var name = assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(SchemaResourceSuffix, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing manifest schema resource: {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
