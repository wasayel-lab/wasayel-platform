using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ACommerce.Platform.Manifests;

public static class StoreManifestCanonicalizer
{
    private static readonly string[] StageOrder =
    [
        "Offered", "Booked", "Confirmed", "Paid",
        "Shipping", "Delivered", "Received", "Reviewed"
    ];

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Canonicalize(StoreManifestDocument manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", manifest.SchemaVersion);

            writer.WritePropertyName("store");
            writer.WriteStartObject();
            writer.WriteString("slug", manifest.Store.Slug);
            writer.WritePropertyName("label");
            writer.WriteStartObject();
            writer.WriteString("ar", manifest.Store.Label.Ar);
            writer.WriteString("en", manifest.Store.Label.En);
            writer.WriteEndObject();
            writer.WriteEndObject();

            writer.WritePropertyName("capabilities");
            writer.WriteStartArray();
            foreach (var capability in (manifest.Capabilities ?? [])
                         .OrderBy(c => c.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("key", capability.Key);
                writer.WritePropertyName("providers");
                writer.WriteStartArray();
                foreach (var provider in (capability.Providers ?? [])
                             .Distinct(StringComparer.Ordinal)
                             .OrderBy(p => p, StringComparer.Ordinal))
                    writer.WriteStringValue(provider);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WritePropertyName("chain");
            WriteChain(writer, manifest.Chain ?? new StoreManifestChain());

            writer.WritePropertyName("composition");
            writer.WriteStartObject();
            writer.WritePropertyName("layers");
            writer.WriteStartArray();
            foreach (var layer in manifest.Composition?.Layers ?? [])
                WriteLayer(writer, layer);
            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static string Hash(StoreManifestDocument manifest) =>
        HashJson(Canonicalize(manifest));

    public static string HashJson(string canonicalJson)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static void WriteChain(Utf8JsonWriter writer, StoreManifestChain chain)
    {
        writer.WriteStartObject();
        writer.WriteString("pattern", chain.Pattern);
        writer.WriteString("previewLabelAr", chain.PreviewLabelAr);
        writer.WriteString("previewLabelEn", chain.PreviewLabelEn);

        writer.WritePropertyName("stages");
        writer.WriteStartArray();
        var stages = (chain.Stages ?? []).ToHashSet(StringComparer.Ordinal);
        foreach (var stage in StageOrder.Where(stages.Contains))
            writer.WriteStringValue(stage);
        writer.WriteEndArray();

        writer.WritePropertyName("stageActors");
        writer.WriteStartObject();
        foreach (var (stage, actor) in (chain.StageActors ?? [])
                     .OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            writer.WriteString(stage, actor);
        }
        writer.WriteEndObject();

        writer.WritePropertyName("extraParties");
        writer.WriteStartArray();
        foreach (var party in chain.ExtraParties ?? [])
        {
            writer.WriteStartObject();
            writer.WriteString("key", party.Key);
            writer.WriteString("labelAr", party.LabelAr);
            writer.WriteString("labelEn", party.LabelEn);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        if (string.IsNullOrWhiteSpace(chain.OperationShippingProvider))
            writer.WriteNull("operationShippingProvider");
        else
            writer.WriteString("operationShippingProvider", chain.OperationShippingProvider);

        writer.WriteEndObject();
    }

    private static void WriteLayer(Utf8JsonWriter writer, StoreManifestLayer layer)
    {
        writer.WriteStartObject();
        writer.WriteString("kind", layer.Kind);
        if (layer.SellerId is not null)
        {
            writer.WriteString(
                "sellerId",
                Guid.TryParse(layer.SellerId, out var sellerId)
                    ? sellerId.ToString("D")
                    : layer.SellerId);
        }
        if (layer.ProductId is not null)
            writer.WriteString("productId", layer.ProductId);

        WriteStringMap(writer, "tokens", layer.Tokens);
        WriteStringMap(writer, "variants", layer.Variants);
        WriteStringMap(writer, "content", layer.Content);

        if (layer.Schema is { Count: > 0 })
        {
            writer.WritePropertyName("schema");
            writer.WriteStartObject();
            foreach (var (key, field) in layer.Schema.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(key);
                writer.WriteStartObject();
                writer.WriteString("label", field.Label);
                writer.WriteString("kind", field.Kind);
                writer.WriteBoolean("required", field.Required);
                if (field.Options is not null)
                {
                    writer.WritePropertyName("options");
                    writer.WriteStartArray();
                    foreach (var option in field.Options)
                        writer.WriteStringValue(option);
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    private static void WriteStringMap(
        Utf8JsonWriter writer, string name, Dictionary<string, string>? map)
    {
        if (map is null || map.Count == 0) return;
        writer.WritePropertyName(name);
        writer.WriteStartObject();
        foreach (var (key, value) in map.OrderBy(p => p.Key, StringComparer.Ordinal))
            writer.WriteString(key, value);
        writer.WriteEndObject();
    }
}
