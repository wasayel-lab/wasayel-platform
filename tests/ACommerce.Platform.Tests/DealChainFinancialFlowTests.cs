using ACommerce.Platform.Flows;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;
using Xunit;

namespace ACommerce.Platform.Tests;

public class DealChainFinancialFlowTests
{
    static readonly DateTime At = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    public static TheoryData<string> Patterns() => new()
    {
        "trip", "rental", "marketplace", "classifieds", "service"
    };

    [Theory]
    [MemberData(nameof(Patterns))]
    public void Chain_flow_definition_matches_pattern_bridge_and_passes_validator(string pattern)
    {
        var chain = DealChainCatalog.Resolve(null, pattern, [], null);
        var definition = DealChainFlow.Definition(chain);
        var bridge = DealPatternFlowBridge.ToFlow(DealPatternCatalog.For(pattern));

        Assert.Equal(bridge.StateKeys, definition.StateKeys);
        Assert.Equal(bridge.Initial, definition.Initial);
        Assert.Equal(bridge.Transitions.Count, definition.Transitions.Count);
        Assert.Empty(FlowDefinitionValidator.Validate(definition));

        foreach (var state in bridge.States)
        {
            var actual = definition.State(state.Key);
            Assert.NotNull(actual);
            Assert.Equal(state.Label.Ar, actual!.Label.Ar);
            Assert.Equal(state.IsTerminal, actual.IsTerminal);
        }

        foreach (var transition in bridge.Transitions)
        {
            var actual = definition.Transitions.SingleOrDefault(t =>
                t.From == transition.From
                && t.To == transition.To
                && t.Actor == transition.Actor);
            Assert.NotNull(actual);
            Assert.Equal(transition.Label.Ar, actual!.Label.Ar);
            Assert.Equal(transition.EffectKeys, actual.EffectKeys);
        }
    }

    [Fact]
    public void Trimmed_chain_with_actor_override_projects_that_exact_chain()
    {
        var config = new DealChainConfigDocument
        {
            Pattern = "rental",
            Stages = new List<string> { "Offered", "Confirmed", "Delivered" },
            StageActors = new Dictionary<string, string>
            {
                ["Delivered"] = "initiator"
            }
        };
        var chain = DealChainCatalog.Resolve(config, "marketplace", [], null);
        var definition = DealChainFlow.Definition(chain);

        Assert.Equal(new[] { "Offered", "Confirmed", "Delivered" }, definition.StateKeys);
        Assert.Equal("Offered", definition.Initial);
        Assert.True(definition.State("Delivered")!.IsTerminal);
        Assert.Equal("either", definition.Transition("Offered", "Confirmed", "initiator")!.Actor);
        Assert.NotNull(definition.Transition("Offered", "Confirmed", "counterparty"));
        Assert.Equal("initiator", definition.Transition("Confirmed", "Delivered", "initiator")!.Actor);
        Assert.Null(definition.Transition("Confirmed", "Delivered", "counterparty"));
        Assert.Empty(FlowDefinitionValidator.Validate(definition));
    }

    [Fact]
    public void Flow_engine_drives_default_marketplace_chain_to_completion()
    {
        var chain = DealChainCatalog.Resolve(null, "marketplace", [], null);
        var definition = DealChainFlow.Definition(chain);
        var process = FlowEngine.Start(definition, "deal:1", At).Process!;

        var steps = new (string To, string Actor)[]
        {
            ("Booked", "counterparty"),
            ("Confirmed", "initiator"),
            ("Paid", "initiator"),
            ("Shipping", "counterparty"),
            ("Delivered", "counterparty"),
            ("Reviewed", "counterparty")
        };

        var minute = 1;
        foreach (var (to, actor) in steps)
        {
            var advanced = FlowEngine.Advance(
                process, definition, to, actor, At.AddMinutes(minute++));
            Assert.True(advanced.Ok, $"{to}: {advanced.RefusalCode} {advanced.MessageAr}");
            Assert.Equal(to, process.State);
        }

        Assert.Equal(FlowProcessStatuses.Completed, process.Status);
        Assert.Equal(7, process.Events.Count);
        var paidEvent = process.Events.Single(e => e.To == "Paid");
        Assert.Contains("capture_payment", paidEvent.Effects);
    }

    [Theory]
    [InlineData("marketplace", "Reviewed")]
    [InlineData("service", "Reviewed")]
    [InlineData("rental", "Received")]
    public void Payment_plan_matches_chain_release_state(string pattern, string expectedDue)
    {
        var chain = DealChainCatalog.Resolve(null, pattern, [], null);
        var built = DealChainFlow.BuildPlan(
            $"plan:{pattern}", $"deal:{pattern}", chain, 250m, "SAR", at: At);

        Assert.True(built.Ok, built.MessageAr);
        var plan = built.Plan!;
        Assert.Equal(3, plan.Stages.Count);
        Assert.Equal(50m, plan.Stages[0].Amount);
        Assert.Equal(200m, plan.Stages[1].Amount);
        Assert.Equal(250m, plan.Stages[2].Amount);
        Assert.Equal(PaymentPlanStageKinds.Deposit, plan.Stages[0].Kind);
        Assert.Equal(PaymentPlanStageKinds.Escrow, plan.Stages[1].Kind);
        Assert.Equal(PaymentPlanStageKinds.Settlement, plan.Stages[2].Kind);
        Assert.Equal("Paid", plan.Stages[0].DueState);
        Assert.Equal("Paid", plan.Stages[1].DueState);
        Assert.Equal(expectedDue, plan.Stages[2].DueState);
    }

    [Fact]
    public void Payment_plan_posts_through_ledger_and_settles()
    {
        var chain = DealChainCatalog.Resolve(null, "marketplace", [], null);
        var plan = DealChainFlow.BuildPlan(
            "plan:1", "deal:1", chain, 250m, "SAR", at: At).Plan!;
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");

        Assert.True(PaymentPlans.RecordStage(plan, "deposit", ledger, At).Ok);
        Assert.True(PaymentPlans.RecordStage(plan, "escrow", ledger, At.AddMinutes(1)).Ok);
        Assert.Equal(250m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));
        Assert.Equal(-250m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));

        var settled = PaymentPlans.RecordStage(plan, "settlement", ledger, At.AddMinutes(2));
        Assert.True(settled.Ok);
        Assert.Equal(PaymentPlanStatuses.Settled, plan.Status);
        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));
        Assert.Equal(250m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Seller, "SAR"));
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public void Payment_plan_supports_negotiation_and_rounds_deposit()
    {
        var chain = DealChainCatalog.Resolve(null, "marketplace", [], null);

        var negotiated = DealChainFlow.BuildPlan(
            "plan:neg", "deal:neg", chain, 100m, "SAR",
            includeNegotiation: true, at: At);
        Assert.True(negotiated.Ok);
        Assert.Equal(
            new[] { "negotiation", "deposit", "escrow", "settlement" },
            negotiated.Plan!.Stages.Select(s => s.Key).ToArray());

        var rounded = DealChainFlow.BuildPlan(
            "plan:round", "deal:round", chain, 99.99m, "SAR", at: At);
        Assert.True(rounded.Ok);
        Assert.Equal(20m, rounded.Plan!.Stages[0].Amount);
        Assert.Equal(79.99m, rounded.Plan.Stages[1].Amount);
        Assert.Equal(99.99m, rounded.Plan.Stages[2].Amount);
        Assert.Equal(99.99m, rounded.Plan.Stages[0].Amount + rounded.Plan.Stages[1].Amount);
    }

    [Fact]
    public void Payment_plan_refuses_chains_without_payment()
    {
        var classifieds = DealChainCatalog.Resolve(null, "classifieds", [], null);
        var noPaid = DealChainFlow.BuildPlan(
            "plan:1", "deal:1", classifieds, 100m, "SAR", at: At);
        Assert.False(noPaid.Ok);
        Assert.Equal(PaymentPlanCodes.StagesMissing, noPaid.RefusalCode);

        var trip = DealChainCatalog.Resolve(null, "trip", [], null);
        var tripNoPaid = DealChainFlow.BuildPlan(
            "plan:2", "deal:2", trip, 100m, "SAR", at: At);
        Assert.False(tripNoPaid.Ok);
        Assert.Equal(PaymentPlanCodes.StagesMissing, tripNoPaid.RefusalCode);

        var marketplace = DealChainCatalog.Resolve(null, "marketplace", [], null);
        var zero = DealChainFlow.BuildPlan(
            "plan:1", "deal:1", marketplace, 0m, "SAR", at: At);
        Assert.False(zero.Ok);
        Assert.Equal(PaymentPlanCodes.StagesMissing, zero.RefusalCode);

        var badCurrency = DealChainFlow.BuildPlan(
            "plan:1", "deal:1", marketplace, 100m, "US", at: At);
        Assert.False(badCurrency.Ok);
        Assert.Equal(PaymentPlanCodes.CurrencyInvalid, badCurrency.RefusalCode);
    }
}
