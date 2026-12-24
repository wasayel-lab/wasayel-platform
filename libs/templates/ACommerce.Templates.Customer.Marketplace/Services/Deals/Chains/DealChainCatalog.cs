using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public static class DealChainCatalog
{
    public static readonly IReadOnlyList<string> PatternKeys =
        new[] { "trip", "rental", "marketplace", "classifieds", "service" };

    public static readonly IReadOnlyList<DealChainParty> CoreParties = new[]
    {
        new DealChainParty("buyer", DealChainPartyKinds.Buyer,
            "المُشتَري", "Buyer", null, null, DealChainPartyModes.TwoParty, true),
        new DealChainParty("seller", DealChainPartyKinds.Seller,
            "البائِع", "Seller", null, null, DealChainPartyModes.TwoParty, true),
        new DealChainParty("platform", DealChainPartyKinds.Platform,
            "سُلطَةُ المَتجَر", "Store authority", null, null, DealChainPartyModes.Authority, true),
    };

    public static bool IsKnownPattern(string? pattern)
        => pattern is not null && DealPatternCatalog.Patterns.ContainsKey(pattern);

    public static string StageLabelEn(DealStage stage) => stage switch
    {
        DealStage.Offered => "Offer",
        DealStage.Booked => "Booking",
        DealStage.Confirmed => "Confirmation",
        DealStage.Paid => "Payment",
        DealStage.Shipping => "Shipping",
        DealStage.Delivered => "Delivery",
        DealStage.Received => "Receipt",
        DealStage.Reviewed => "Review",
        _ => stage.ToString()
    };

    public static ResolvedDealChain Resolve(
        DealChainConfigDocument? config,
        string fallbackPattern,
        IReadOnlyList<FeatureBindingEntry> entries,
        TenantProviderBinding? paymentBinding)
    {
        var pattern = config is not null && IsKnownPattern(config.Pattern)
            ? config.Pattern
            : IsKnownPattern(fallbackPattern) ? fallbackPattern : "marketplace";

        var definition = DealPatternCatalog.For(pattern);
        var selected = config?.Stages is { Count: > 0 } chosen
            ? definition.StageOrder
                .Where(s => chosen.Contains(s.ToString(), StringComparer.Ordinal))
                .ToList()
            : definition.StageOrder.ToList();
        if (selected.Count == 0) selected = definition.StageOrder.ToList();

        var previewAr = string.IsNullOrWhiteSpace(config?.PreviewLabelAr)
            ? "مَعايَنَة عامَّة" : config!.PreviewLabelAr.Trim();
        var previewEn = string.IsNullOrWhiteSpace(config?.PreviewLabelEn)
            ? "Public preview" : config!.PreviewLabelEn.Trim();

        var steps = new List<DealChainStep>
        {
            new("preview", DealChainStepKinds.Preview, previewAr, previewEn, null, null)
        };

        foreach (var stage in selected)
        {
            var actor = config?.StageActors is { } overrides
                        && overrides.TryGetValue(stage.ToString(), out var chosenActor)
                        && DealPatternCatalog.Actors.Contains(chosenActor, StringComparer.Ordinal)
                ? chosenActor
                : definition.ActorFor(stage) ?? DealPatternCatalog.PlatformActor;
            steps.Add(new DealChainStep(
                stage.ToString(), DealChainStepKinds.Stage,
                definition.LabelFor(stage) ?? DealsPolicy.LabelAr(stage),
                StageLabelEn(stage), actor, stage));
        }

        var active = entries
            .Where(e => e.IsActive && e.FeatureKey != FeatureKeys.Payments)
            .OrderBy(e => e.FeatureKey, StringComparer.Ordinal)
            .ThenBy(e => e.ProviderSlug, StringComparer.Ordinal)
            .ToList();

        var warnings = new List<string>();
        var parties = new List<DealChainParty>();
        parties.AddRange(CoreParties);

        if (paymentBinding is { IsActive: true })
        {
            parties.Add(ProviderParty(FeatureKeys.Payments, paymentBinding.ProviderSlug,
                DealChainPartyKinds.Payment, DealChainPartyModes.Single, required: true));
        }
        else if (selected.Contains(DealStage.Paid))
        {
            warnings.Add(DealChainWarnings.PaymentMissing);
        }

        var shipping = active.Where(e => e.FeatureKey == FeatureKeys.Shipping).ToList();
        var activeShipping = shipping.Select(e => e.ProviderSlug).ToList();
        var operationShipping = config?.OperationShippingProvider;
        if (operationShipping is not null
            && !activeShipping.Contains(operationShipping, StringComparer.Ordinal))
            operationShipping = null;
        if (operationShipping is null && activeShipping.Count == 1)
            operationShipping = activeShipping[0];
        if (operationShipping is null && activeShipping.Count > 1)
            warnings.Add(DealChainWarnings.ShippingAmbiguous);
        if (activeShipping.Count == 0 && selected.Contains(DealStage.Shipping))
            warnings.Add(DealChainWarnings.ShippingMissing);

        foreach (var entry in active)
        {
            var kind = entry.FeatureKey switch
            {
                FeatureKeys.Shipping => DealChainPartyKinds.Shipping,
                FeatureKeys.Notifications => DealChainPartyKinds.Notifications,
                FeatureKeys.Sms => DealChainPartyKinds.Sms,
                FeatureKeys.Email => DealChainPartyKinds.Email,
                _ => DealChainPartyKinds.Custom
            };
            var mode = entry.FeatureKey == FeatureKeys.Shipping
                ? DealChainPartyModes.PerOperation
                : DealChainPartyModes.Fanout;
            parties.Add(ProviderParty(entry.FeatureKey, entry.ProviderSlug, kind, mode,
                required: false));
        }

        foreach (var extra in config?.ExtraParties ?? new List<DealChainExtraParty>())
        {
            var key = (extra.Key ?? "").Trim().ToLowerInvariant();
            var labelAr = string.IsNullOrWhiteSpace(extra.LabelAr) ? extra.LabelEn : extra.LabelAr;
            var labelEn = string.IsNullOrWhiteSpace(extra.LabelEn) ? extra.LabelAr : extra.LabelEn;
            if (key.Length == 0 || string.IsNullOrWhiteSpace(labelAr) || string.IsNullOrWhiteSpace(labelEn))
                continue;
            if (parties.Any(p => p.Key == key)) continue;
            parties.Add(new DealChainParty(key, DealChainPartyKinds.Custom,
                labelAr.Trim(), labelEn.Trim(), null, null,
                DealChainPartyModes.Side, false));
        }

        return new ResolvedDealChain(
            pattern, previewAr, previewEn,
            steps, parties, operationShipping, warnings);
    }

    static DealChainParty ProviderParty(
        string featureKey, string providerSlug, string kind, string mode, bool required)
    {
        var definition = FeatureCatalog.FindProvider(featureKey, providerSlug);
        var labelAr = definition is null
            ? providerSlug : ProviderText.Get(definition.Label, "ar") ?? providerSlug;
        var labelEn = definition is null
            ? providerSlug : ProviderText.Get(definition.Label, "en") ?? providerSlug;
        return new DealChainParty(
            $"{featureKey}:{providerSlug}", kind, labelAr, labelEn,
            featureKey, providerSlug, mode, required);
    }
}
