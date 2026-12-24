namespace ACommerce.Platform.Manifests;

public sealed class StoreManifestDocument
{
    public int SchemaVersion { get; init; }
    public StoreManifestStore Store { get; init; } = new();
    public List<StoreManifestCapability> Capabilities { get; init; } = [];
    public StoreManifestChain Chain { get; init; } = new();
    public StoreManifestComposition Composition { get; init; } = new();
}

public sealed class StoreManifestStore
{
    public string Slug { get; init; } = "";
    public StoreManifestLabel Label { get; init; } = new();
}

public sealed class StoreManifestLabel
{
    public string Ar { get; init; } = "";
    public string En { get; init; } = "";
}

public sealed class StoreManifestCapability
{
    public string Key { get; init; } = "";
    public List<string> Providers { get; init; } = [];
}

public sealed class StoreManifestChain
{
    public string Pattern { get; init; } = "";
    public string PreviewLabelAr { get; init; } = "";
    public string PreviewLabelEn { get; init; } = "";
    public List<string> Stages { get; init; } = [];
    public Dictionary<string, string> StageActors { get; init; } = new(StringComparer.Ordinal);
    public List<StoreManifestParty> ExtraParties { get; init; } = [];
    public string? OperationShippingProvider { get; init; }
}

public sealed class StoreManifestParty
{
    public string Key { get; init; } = "";
    public string LabelAr { get; init; } = "";
    public string LabelEn { get; init; } = "";
}

public sealed class StoreManifestComposition
{
    public List<StoreManifestLayer> Layers { get; init; } = [];
}

public sealed class StoreManifestLayer
{
    public string Kind { get; init; } = "";
    public string? SellerId { get; init; }
    public string? ProductId { get; init; }
    public Dictionary<string, string>? Tokens { get; init; }
    public Dictionary<string, string>? Variants { get; init; }
    public Dictionary<string, string>? Content { get; init; }
    public Dictionary<string, StoreManifestField>? Schema { get; init; }
}

public sealed class StoreManifestField
{
    public string Label { get; init; } = "";
    public string Kind { get; init; } = "";
    public bool Required { get; init; }
    public List<string>? Options { get; init; }
}
