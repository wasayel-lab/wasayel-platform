using ACommerce.Platform.Flows;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public static class DealChainFlow
{
    public static FlowDefinition Definition(ResolvedDealChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        var overrides = chain.Steps
            .Where(s => s.Stage is not null && s.Actor is not null)
            .ToDictionary(s => s.Stage!.Value.ToString(), s => s.Actor!, StringComparer.Ordinal);
        return Definition(chain.Pattern, chain.EngineStages, overrides);
    }

    public static FlowDefinition Definition(
        string pattern,
        IEnumerable<DealStage>? stages,
        IReadOnlyDictionary<string, string>? actorOverrides = null)
    {
        var definition = DealPatternCatalog.For(pattern);
        var selected = stages?.ToList() ?? new List<DealStage>();
        if (selected.Count == 0)
            selected = definition.StageOrder.ToList();

        var actors = selected.ToDictionary(
            stage => stage.ToString(),
            stage =>
            {
                if (actorOverrides is not null
                    && actorOverrides.TryGetValue(stage.ToString(), out var chosen)
                    && DealPatternCatalog.Actors.Contains(chosen, StringComparer.Ordinal))
                    return chosen;
                return definition.ActorFor(stage) ?? DealPatternCatalog.PlatformActor;
            },
            StringComparer.Ordinal);

        var states = selected.Select((stage, index) => new FlowState(
            stage.ToString(),
            new FlowLabel(
                definition.LabelFor(stage) ?? DealsPolicy.LabelAr(stage),
                DealChainCatalog.StageLabelEn(stage)),
            index == selected.Count - 1)).ToArray();

        var transitions = new List<FlowTransition>();
        var first = selected[0];
        transitions.Add(new FlowTransition(
            FlowVocabulary.Genesis,
            first.ToString(),
            actors[first.ToString()],
            new FlowLabel(
                "اِبدَأ " + (definition.LabelFor(first) ?? DealsPolicy.LabelAr(first)),
                "Start"),
            new[] { "append_timeline" }));

        for (var i = 1; i < selected.Count; i++)
        {
            var from = selected[i - 1];
            var to = selected[i];
            var effects = new List<string> { "append_timeline" };
            if (to == DealStage.Paid) effects.Add("capture_payment");
            transitions.Add(new FlowTransition(
                from.ToString(),
                to.ToString(),
                actors[to.ToString()],
                new FlowLabel(
                    definition.LabelFor(to) ?? DealsPolicy.LabelAr(to),
                    DealChainCatalog.StageLabelEn(to)),
                effects));
        }

        return new FlowDefinition(
            "deal_stage." + definition.Pattern,
            new FlowLabel(
                "مَراحِل الصَّفقَة — " + definition.Pattern,
                "Deal stages — " + definition.Pattern),
            states,
            transitions,
            first.ToString());
    }

    public static PaymentPlanResult BuildPlan(
        string id,
        string reference,
        ResolvedDealChain chain,
        decimal totalAmount,
        string currency,
        bool includeNegotiation = false,
        decimal depositRatio = 0.20m,
        DateTime? at = null)
    {
        ArgumentNullException.ThrowIfNull(chain);

        var stages = chain.EngineStages;
        if (!stages.Contains(DealStage.Paid) || totalAmount <= 0m)
            return PaymentPlanResult.Fail(
                PaymentPlanCodes.StagesMissing,
                "السلسلة لا تحمل مرحلة دفع بمبلغ موجب.");

        var ratio = Math.Clamp(depositRatio, 0.05m, 0.95m);
        var deposit = FinancialLedgerRules.RoundAmount(totalAmount * ratio);
        if (deposit <= 0m || deposit > totalAmount) deposit = totalAmount;
        var escrow = totalAmount - deposit;

        var release = stages.Contains(DealStage.Received)
            ? DealStage.Received
            : stages[^1];

        var planStages = new List<PaymentPlanStage>();
        if (includeNegotiation)
        {
            planStages.Add(new PaymentPlanStage
            {
                Key = "negotiation",
                Kind = PaymentPlanStageKinds.Negotiation,
                Amount = 0m
            });
        }

        planStages.Add(new PaymentPlanStage
        {
            Key = "deposit",
            Kind = PaymentPlanStageKinds.Deposit,
            Amount = deposit,
            DueState = DealStage.Paid.ToString()
        });

        if (escrow > 0m)
        {
            planStages.Add(new PaymentPlanStage
            {
                Key = "escrow",
                Kind = PaymentPlanStageKinds.Escrow,
                Amount = escrow,
                DueState = DealStage.Paid.ToString()
            });
        }

        planStages.Add(new PaymentPlanStage
        {
            Key = "settlement",
            Kind = PaymentPlanStageKinds.Settlement,
            Amount = totalAmount,
            DueState = release.ToString()
        });

        return PaymentPlans.Create(
            id, reference, currency, totalAmount,
            planStages, at ?? DateTime.UtcNow);
    }
}
