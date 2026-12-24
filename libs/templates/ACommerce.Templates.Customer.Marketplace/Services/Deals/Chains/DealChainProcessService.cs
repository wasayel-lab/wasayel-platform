using ACommerce.Platform.Flows;
using Marten;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public sealed class DealChainProcessService
{
    private readonly IDocumentStore _store;
    private readonly ILogger<DealChainProcessService> _log;

    public DealChainProcessService(
        IDocumentStore store,
        ILogger<DealChainProcessService>? log = null)
    {
        _store = store;
        _log = log ?? Microsoft.Extensions.Logging.Abstractions
            .NullLogger<DealChainProcessService>.Instance;
    }

    public async Task<DealChainProcessDocument?> GetAsync(
        string tenantSlug, Guid dealId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug) || dealId == Guid.Empty)
            return null;

        await using var q = _store.QuerySession(tenantSlug);
        return await q.LoadAsync<DealChainProcessDocument>(dealId, ct);
    }

    public async Task<DealChainProcessDocument?> StartForDealAsync(
        string tenantSlug,
        Deal deal,
        ResolvedDealChain chain,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug) || deal.Id == Guid.Empty)
            return null;

        await using var s = _store.LightweightSession(tenantSlug);
        var existing = await s.LoadAsync<DealChainProcessDocument>(deal.Id, ct);
        if (existing is not null) return existing;

        var at = deal.CreatedAt == default ? DateTime.UtcNow : deal.CreatedAt;
        var definition = DealChainFlow.Definition(chain);
        var started = FlowEngine.Start(
            definition,
            $"deal:{deal.Id:N}",
            at,
            subjectKey: deal.Id.ToString("D"));

        if (!started.Ok || started.Process is null)
        {
            _log.LogWarning(
                "Deal chain flow start refused for {DealId}: {Code} {Message}",
                deal.Id, started.RefusalCode, started.MessageAr);
            return null;
        }

        var ledger = FinancialLedgerService.New(
            $"ledger:{deal.Id:N}", $"deal:{deal.Id:D}");

        PaymentPlan? plan = null;
        if (chain.EngineStages.Contains(DealStage.Paid) && deal.AmountSar > 0m)
        {
            var currency = deal.Refs.TryGetValue(
                               DealsService.PaymentCurrencyRef, out var raw)
                           && FinancialLedgerRules.IsCurrency(raw)
                ? raw.Trim().ToUpperInvariant()
                : "SAR";

            var built = DealChainFlow.BuildPlan(
                $"plan:{deal.Id:N}",
                ledger.Reference,
                chain,
                deal.AmountSar,
                currency,
                at: at);

            if (built.Ok && built.Plan is not null)
            {
                plan = built.Plan;
            }
            else
            {
                _log.LogWarning(
                    "Deal chain payment plan refused for {DealId}: {Code} {Message}",
                    deal.Id, built.RefusalCode, built.MessageAr);
            }
        }

        var document = new DealChainProcessDocument
        {
            Id = deal.Id,
            TenantSlug = tenantSlug,
            DealId = deal.Id,
            ChainKey = chain.Pattern,
            Process = started.Process,
            Ledger = ledger,
            Plan = plan,
            CreatedAt = at,
            UpdatedAt = at
        };

        s.Store(document);
        await s.SaveChangesAsync(ct);
        return document;
    }

    public async Task<DealChainProcessDocument?> SyncAdvanceAsync(
        string tenantSlug,
        Deal deal,
        DealStage to,
        string actorKey,
        string? actorName = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug) || deal.Id == Guid.Empty)
            return null;

        await using var s = _store.LightweightSession(tenantSlug);
        var document = await s.LoadAsync<DealChainProcessDocument>(deal.Id, ct);
        if (document is null) return null;

        var stages = deal.ChainStages is { Count: > 0 }
            ? deal.ChainStages
            : DealPatternCatalog.For(deal.Pattern).StageOrder;

        var target = to.ToString();
        if (string.Equals(document.Process.State, target, StringComparison.Ordinal))
            return document;

        var definition = DealChainFlow.Definition(
            deal.Pattern, stages, deal.ChainStageActors);
        var at = DateTime.UtcNow;
        var advanced = FlowEngine.Advance(
            document.Process,
            definition,
            target,
            actorKey,
            at,
            note: actorName,
            idempotencyKey: $"{deal.Id:N}:{target}");

        if (!advanced.Ok || advanced.Process is null)
        {
            _log.LogWarning(
                "Deal chain flow advance refused for {DealId} -> {Stage}: {Code} {Message}",
                deal.Id, target, advanced.RefusalCode, advanced.MessageAr);
            return null;
        }

        document.Process = advanced.Process;
        document.UpdatedAt = at;

        if (document.Plan is not null)
        {
            if (to == DealStage.Paid)
            {
                foreach (var stage in document.Plan.Stages
                             .Where(stage => stage.Kind == PaymentPlanStageKinds.Deposit
                                             || stage.Kind == PaymentPlanStageKinds.Escrow)
                             .ToList())
                {
                    if (stage.Status != PaymentPlanStageStatuses.Planned) continue;
                    var posted = PaymentPlans.RecordStage(
                        document.Plan, stage.Key, document.Ledger, at);
                    if (!posted.Ok)
                        _log.LogWarning(
                            "Deal chain plan stage {StageKey} refused for {DealId}: {Code}",
                            stage.Key, deal.Id, posted.RefusalCode);
                }
            }

            var release = stages.Contains(DealStage.Received)
                ? DealStage.Received
                : stages[^1];
            if (to == release)
            {
                foreach (var stage in document.Plan.Stages
                             .Where(stage => stage.Kind == PaymentPlanStageKinds.Settlement)
                             .ToList())
                {
                    if (stage.Status != PaymentPlanStageStatuses.Planned) continue;
                    var posted = PaymentPlans.RecordStage(
                        document.Plan, stage.Key, document.Ledger, at);
                    if (!posted.Ok)
                        _log.LogWarning(
                            "Deal chain plan settlement refused for {DealId}: {Code}",
                            deal.Id, posted.RefusalCode);
                }
            }
        }

        s.Store(document);
        await s.SaveChangesAsync(ct);
        return document;
    }

    public async Task<PaymentPlanPostingResult> RecordPlanStageAsync(
        string tenantSlug,
        Guid dealId,
        string stageKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tenantSlug) || dealId == Guid.Empty)
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.PlanInvalid, "معرّف العملية غير صالح.");

        await using var s = _store.LightweightSession(tenantSlug);
        var document = await s.LoadAsync<DealChainProcessDocument>(dealId, ct);
        if (document?.Plan is null)
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.PlanInvalid, "لا توجد خطة دفع لهذه الصفقة.");

        var at = DateTime.UtcNow;
        var posted = PaymentPlans.RecordStage(
            document.Plan, stageKey, document.Ledger, at);
        if (!posted.Ok) return posted;

        document.UpdatedAt = at;
        s.Store(document);
        await s.SaveChangesAsync(ct);
        return posted;
    }
}
