using ACommerce.Platform.Providers;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public static class DealChainStepKinds
{
    public const string Preview = "preview";
    public const string Stage = "stage";
}

public static class DealChainPartyKinds
{
    public const string Buyer = "buyer";
    public const string Seller = "seller";
    public const string Platform = "platform";
    public const string Payment = "payment";
    public const string Shipping = "shipping";
    public const string Notifications = "notifications";
    public const string Sms = "sms";
    public const string Email = "email";
    public const string Custom = "custom";
}

public static class DealChainPartyModes
{
    public const string TwoParty = "two_party";
    public const string Authority = "authority";
    public const string Single = "single";
    public const string PerOperation = "per_operation";
    public const string Fanout = "fanout";
    public const string Side = "side";
}

public static class DealChainWarnings
{
    public const string PaymentMissing = "payment_missing";
    public const string ShippingMissing = "shipping_missing";
    public const string ShippingAmbiguous = "shipping_ambiguous";
}

public static class DealChainRefusals
{
    public const string PatternUnknown = "pattern_unknown";
    public const string StageNone = "stage_none";
    public const string StageOutsidePattern = "stage_outside_pattern";
    public const string StageMissingOffered = "stage_missing_offered";
    public const string ActorUnknown = "actor_unknown";
    public const string PartyKeyInvalid = "party_key_invalid";
    public const string PartyKeyDuplicate = "party_key_duplicate";
    public const string PartyLabelMissing = "party_label_missing";
    public const string PartyTooMany = "party_too_many";
    public const string ShippingProviderNotBound = "shipping_provider_not_bound";
}

public sealed record DealChainStep(
    string Key,
    string Kind,
    string LabelAr,
    string LabelEn,
    string? Actor,
    DealStage? Stage);

public sealed record DealChainParty(
    string Key,
    string Kind,
    string LabelAr,
    string LabelEn,
    string? FeatureKey,
    string? ProviderSlug,
    string Mode,
    bool Required);

public sealed record ResolvedDealChain(
    string Pattern,
    string PreviewLabelAr,
    string PreviewLabelEn,
    IReadOnlyList<DealChainStep> Steps,
    IReadOnlyList<DealChainParty> Parties,
    string? OperationShippingProvider,
    IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<DealStage> EngineStages =>
        Steps.Where(s => s.Stage is not null).Select(s => s.Stage!.Value).ToArray();
}

public sealed record DealChainExtraParty(string Key, string LabelAr, string LabelEn);

public sealed class DealChainConfigDocument
{
    public const string DocumentId = "deal_chain";

    public string Id { get; set; } = DocumentId;
    public string TenantSlug { get; set; } = "";
    public string Pattern { get; set; } = "marketplace";
    public string PreviewLabelAr { get; set; } = "مَعايَنَة عامَّة";
    public string PreviewLabelEn { get; set; } = "Public preview";
    public List<string> Stages { get; set; } = new();
    public Dictionary<string, string> StageActors { get; set; } = new(StringComparer.Ordinal);
    public List<DealChainExtraParty> ExtraParties { get; set; } = new();
    public string? OperationShippingProvider { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string UpdatedBy { get; set; } = "";
}

public sealed record DealChainSaveRequest(
    string Pattern,
    string PreviewLabelAr,
    string PreviewLabelEn,
    IReadOnlyList<string> Stages,
    IReadOnlyDictionary<string, string> StageActors,
    IReadOnlyList<DealChainExtraParty> ExtraParties,
    string? OperationShippingProvider);

public sealed record DealChainSaveResult(bool Ok, string? RefusalCode, string Message);
