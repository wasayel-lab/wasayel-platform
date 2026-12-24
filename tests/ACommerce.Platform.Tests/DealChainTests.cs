using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;
using Xunit;

namespace ACommerce.Platform.Tests;

public class DealChainTests
{
    static FeatureBindingEntry Entry(string featureKey, string providerSlug, bool active = true) => new()
    {
        FeatureKey = featureKey,
        ProviderSlug = providerSlug,
        Status = active ? FeatureBindingStatuses.Active : FeatureBindingStatuses.Pending
    };

    static TenantProviderBinding Payment(string slug) => new()
    {
        ProviderSlug = slug,
        Status = TenantProviderBinding.StatusActive
    };

    static DealChainSaveRequest Request(
        string pattern = "marketplace",
        IReadOnlyList<string>? stages = null,
        IReadOnlyDictionary<string, string>? actors = null,
        IReadOnlyList<DealChainExtraParty>? extras = null,
        string? shipping = null)
        => new(
            pattern,
            "مُعايَنَة",
            "Preview",
            stages ?? new[] { "Offered", "Booked", "Confirmed", "Paid", "Shipping", "Delivered", "Reviewed" },
            actors ?? new Dictionary<string, string>(),
            extras ?? Array.Empty<DealChainExtraParty>(),
            shipping);

    [Fact]
    public void DefaultChain_StartsWithPublicPreview_ThenThePatternStages()
    {
        var chain = DealChainCatalog.Resolve(null, "marketplace", [], null);

        var first = chain.Steps[0];
        Assert.Equal("preview", first.Key);
        Assert.Equal(DealChainStepKinds.Preview, first.Kind);
        Assert.Null(first.Stage);
        Assert.Null(first.Actor);
        Assert.Equal(
            DealPatternCatalog.For("marketplace").StageOrder,
            chain.EngineStages);
        Assert.Equal(
            new[] { "buyer", "seller", "platform" },
            chain.Parties.Select(p => p.Key).ToArray());
    }

    [Fact]
    public void ChainConfig_SelectsStagesAndOverridesActors()
    {
        var config = new DealChainConfigDocument
        {
            Pattern = "rental",
            PreviewLabelAr = "عَرضٌ عامّ",
            PreviewLabelEn = "Open preview",
            Stages = new List<string> { "Offered", "Confirmed", "Delivered" },
            StageActors = new Dictionary<string, string>
            {
                ["Delivered"] = "initiator"
            }
        };

        var chain = DealChainCatalog.Resolve(config, "marketplace", [], null);

        Assert.Equal("rental", chain.Pattern);
        Assert.Equal("عَرضٌ عامّ", chain.PreviewLabelAr);
        Assert.Equal("Open preview", chain.PreviewLabelEn);
        Assert.Equal(
            new[] { DealStage.Offered, DealStage.Confirmed, DealStage.Delivered },
            chain.EngineStages);
        Assert.Equal("either", chain.Steps.Single(s => s.Stage == DealStage.Confirmed).Actor);
        Assert.Equal("initiator", chain.Steps.Single(s => s.Stage == DealStage.Delivered).Actor);
    }

    [Fact]
    public void Validator_RefusesUnknownPatternAndBadStageConfiguration()
    {
        var active = Array.Empty<string>();

        Assert.Equal(DealChainRefusals.PatternUnknown,
            DealChainValidator.Validate(Request(pattern: "unknown"), active));
        Assert.Equal(DealChainRefusals.StageNone,
            DealChainValidator.Validate(Request(stages: Array.Empty<string>()), active));
        Assert.Equal(DealChainRefusals.StageOutsidePattern,
            DealChainValidator.Validate(Request(pattern: "classifieds",
                stages: new[] { "Offered", "Shipping" }), active));
        Assert.Equal(DealChainRefusals.StageOutsidePattern,
            DealChainValidator.Validate(Request(pattern: "classifieds",
                stages: new[] { "Offered", "NotAStage" }), active));
        Assert.Equal(DealChainRefusals.StageMissingOffered,
            DealChainValidator.Validate(Request(
                stages: new[] { "Booked", "Confirmed" }), active));
        Assert.Equal(DealChainRefusals.ActorUnknown,
            DealChainValidator.Validate(Request(
                stages: new[] { "Offered", "Booked" },
                actors: new Dictionary<string, string> { ["Booked"] = "merchant" }), active));
        Assert.Equal(DealChainRefusals.StageOutsidePattern,
            DealChainValidator.Validate(Request(
                stages: new[] { "Offered" },
                actors: new Dictionary<string, string> { ["Paid"] = "initiator" }), active));
    }

    [Fact]
    public void Validator_RefusesBadExtraPartiesAndUnboundShipping()
    {
        var active = new[] { "shipping_standard" };

        Assert.Equal(DealChainRefusals.PartyKeyInvalid,
            DealChainValidator.Validate(Request(
                extras: new[] { new DealChainExtraParty("Bad Key", "ش", "Sh") }), active));
        Assert.Equal(DealChainRefusals.PartyKeyDuplicate,
            DealChainValidator.Validate(Request(
                extras: new[] { new DealChainExtraParty("buyer", "مُشتَرٍ", "Buyer") }), active));
        Assert.Equal(DealChainRefusals.PartyKeyDuplicate,
            DealChainValidator.Validate(Request(
                extras: new[]
                {
                    new DealChainExtraParty("partner_a", "أ", "A"),
                    new DealChainExtraParty("partner_a", "ب", "B")
                }), active));
        Assert.Equal(DealChainRefusals.PartyLabelMissing,
            DealChainValidator.Validate(Request(
                extras: new[] { new DealChainExtraParty("partner_a", "", "") }), active));
        Assert.Equal(DealChainRefusals.ShippingProviderNotBound,
            DealChainValidator.Validate(Request(shipping: "shipping_express"), active));

        Assert.Null(DealChainValidator.Validate(Request(
            extras: new[] { new DealChainExtraParty("partner_a", "شَريك", "Partner") },
            shipping: "shipping_standard"), active));
    }

    [Fact]
    public void Resolve_CarriesCardinalityPerFeature_AndShowsSideProviders()
    {
        var entries = new List<FeatureBindingEntry>
        {
            Entry(FeatureKeys.Shipping, "shipping_standard"),
            Entry(FeatureKeys.Shipping, "shipping_express"),
            Entry(FeatureKeys.Notifications, "notifications_email"),
            Entry(FeatureKeys.Notifications, "notifications_sms"),
            Entry(FeatureKeys.Sms, "sms_twilio_primary"),
            Entry(FeatureKeys.Email, "email_brevo"),
            Entry(FeatureKeys.Sms, "sms_twilio_secondary", active: false),
            Entry(FeatureKeys.Payments, "should_not_appear")
        };
        var config = new DealChainConfigDocument
        {
            Pattern = "marketplace",
            ExtraParties = new List<DealChainExtraParty>
            {
                new("partner_a", "شَريك أ", "Partner A")
            }
        };

        var chain = DealChainCatalog.Resolve(config, "marketplace", entries, Payment("moyasar_api"));

        var payment = chain.Parties.Single(p => p.Kind == DealChainPartyKinds.Payment);
        Assert.Equal("moyasar_api", payment.ProviderSlug);
        Assert.Equal(DealChainPartyModes.Single, payment.Mode);
        Assert.True(payment.Required);

        var shipping = chain.Parties.Where(p => p.Kind == DealChainPartyKinds.Shipping).ToList();
        Assert.Equal(2, shipping.Count);
        Assert.All(shipping, p => Assert.Equal(DealChainPartyModes.PerOperation, p.Mode));
        Assert.Null(chain.OperationShippingProvider);
        Assert.Contains(DealChainWarnings.ShippingAmbiguous, chain.Warnings);

        var notifications = chain.Parties.Where(p => p.Kind == DealChainPartyKinds.Notifications).ToList();
        Assert.Equal(2, notifications.Count);
        Assert.All(notifications, p => Assert.Equal(DealChainPartyModes.Fanout, p.Mode));

        Assert.Contains(chain.Parties, p => p.Kind == DealChainPartyKinds.Sms && p.ProviderSlug == "sms_twilio_primary");
        Assert.DoesNotContain(chain.Parties, p => p.ProviderSlug == "sms_twilio_secondary");
        Assert.Contains(chain.Parties, p => p.Kind == DealChainPartyKinds.Email && p.ProviderSlug == "email_brevo");
        Assert.DoesNotContain(chain.Parties, p => p.ProviderSlug == "should_not_appear");

        var side = chain.Parties.Single(p => p.Key == "partner_a");
        Assert.Equal(DealChainPartyKinds.Custom, side.Kind);
        Assert.Equal(DealChainPartyModes.Side, side.Mode);
        Assert.Equal("Partner A", side.LabelEn);
        Assert.True(chain.Parties.Count >= 8);
    }

    [Fact]
    public void Resolve_UsesChosenShippingCarrier_OrAutoSelectsSingleOne()
    {
        var single = new List<FeatureBindingEntry> { Entry(FeatureKeys.Shipping, "shipping_express") };
        var chainSingle = DealChainCatalog.Resolve(null, "marketplace", single, null);
        Assert.Equal("shipping_express", chainSingle.OperationShippingProvider);
        Assert.DoesNotContain(DealChainWarnings.ShippingAmbiguous, chainSingle.Warnings);

        var two = new List<FeatureBindingEntry>
        {
            Entry(FeatureKeys.Shipping, "shipping_standard"),
            Entry(FeatureKeys.Shipping, "shipping_express")
        };
        var config = new DealChainConfigDocument { OperationShippingProvider = "shipping_standard" };
        var chainChosen = DealChainCatalog.Resolve(config, "marketplace", two, null);
        Assert.Equal("shipping_standard", chainChosen.OperationShippingProvider);
        Assert.DoesNotContain(DealChainWarnings.ShippingAmbiguous, chainChosen.Warnings);

        var configUnbound = new DealChainConfigDocument { OperationShippingProvider = "shipping_freight" };
        var chainUnbound = DealChainCatalog.Resolve(configUnbound, "marketplace", two, null);
        Assert.Null(chainUnbound.OperationShippingProvider);
        Assert.Contains(DealChainWarnings.ShippingAmbiguous, chainUnbound.Warnings);
    }

    [Fact]
    public void Resolve_WarnsWhenSelectedFeaturesLackActiveProviders()
    {
        var chain = DealChainCatalog.Resolve(null, "marketplace", [], null);
        Assert.DoesNotContain(chain.Parties, p => p.Kind == DealChainPartyKinds.Payment);
        Assert.Contains(DealChainWarnings.PaymentMissing, chain.Warnings);
        Assert.Contains(DealChainWarnings.ShippingMissing, chain.Warnings);

        var byCashlessPattern = DealChainCatalog.Resolve(null, "classifieds", [], null);
        Assert.DoesNotContain(DealChainWarnings.PaymentMissing, byCashlessPattern.Warnings);
        Assert.DoesNotContain(DealChainWarnings.ShippingMissing, byCashlessPattern.Warnings);
    }

    [Fact]
    public void DealWithChain_UsesItsStagesAndActorOverrides()
    {
        var initiator = Guid.NewGuid();
        var counterparty = Guid.NewGuid();
        var deal = new Deal
        {
            Id = Guid.NewGuid(),
            TenantSlug = "shop",
            Pattern = "marketplace",
            ListingTitle = "Item",
            InitiatorId = initiator,
            CounterpartyId = counterparty,
            AmountSar = 100m,
            Stage = DealStage.Offered,
            Status = DealStatus.Active,
            ChainStages = new List<DealStage>
            {
                DealStage.Offered, DealStage.Confirmed, DealStage.Shipping
            },
            ChainStageActors = new Dictionary<string, string>
            {
                ["Confirmed"] = "counterparty",
                ["Shipping"] = "initiator"
            }
        };

        Assert.Equal(
            new[] { DealStage.Offered, DealStage.Confirmed, DealStage.Shipping },
            DealsPolicy.StagesFor(deal));
        Assert.Equal(DealStage.Confirmed, DealsPolicy.Next(deal));
        Assert.Equal("counterparty", DealsPolicy.RequiredActorToLeave(deal));

        var offeredTurn = DealTurnView.For(deal, DealSide.Initiator);
        Assert.False(offeredTurn.IsMine);
        Assert.Equal("counterparty", offeredTurn.ActorKey);
        Assert.Equal(DealStage.Confirmed, offeredTurn.NextStage);
        Assert.True(DealTurnView.For(deal, DealSide.Counterparty).IsMine);

        deal.Stage = DealStage.Confirmed;
        Assert.Equal(DealStage.Shipping, DealsPolicy.Next(deal));
        Assert.Equal("initiator", DealsPolicy.RequiredActorToLeave(deal));
        Assert.True(DealTurnView.For(deal, DealSide.Initiator).IsMine);
        Assert.False(DealTurnView.For(deal, DealSide.Counterparty).IsMine);
    }

    [Fact]
    public void DealWithoutChain_KeepsLegacyPatternPolicyUnchanged()
    {
        var deal = new Deal
        {
            Id = Guid.NewGuid(),
            TenantSlug = "shop",
            Pattern = "marketplace",
            ListingTitle = "Item",
            InitiatorId = Guid.NewGuid(),
            AmountSar = 100m,
            Stage = DealStage.Offered,
            Status = DealStatus.Active
        };

        Assert.Equal(DealsPolicy.StagesFor("marketplace"), DealsPolicy.StagesFor(deal));
        Assert.Equal(DealsPolicy.Next("marketplace", DealStage.Offered, null), DealsPolicy.Next(deal));
        Assert.Equal(
            DealsPolicy.RequiredActorToLeave("marketplace", DealStage.Offered, null),
            DealsPolicy.RequiredActorToLeave(deal));
    }
}
