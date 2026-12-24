using ACommerce.Platform.Flows;
using Xunit;

namespace ACommerce.Platform.Tests;

public class PaymentPlanTests
{
    static readonly DateTime At = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    static PaymentPlanStage Stage(string key, string kind, decimal amount, string? due = null) => new()
    {
        Key = key,
        Kind = kind,
        Amount = amount,
        DueState = due
    };

    static List<PaymentPlanStage> BasicStages() => new()
    {
        Stage("deposit", PaymentPlanStageKinds.Deposit, 20m, "Paid"),
        Stage("escrow", PaymentPlanStageKinds.Escrow, 80m, "Paid"),
        Stage("settlement", PaymentPlanStageKinds.Settlement, 100m, "Reviewed")
    };

    static PaymentPlanResult Result(
        decimal total = 100m,
        IEnumerable<PaymentPlanStage>? stages = null,
        string currency = "SAR")
        => PaymentPlans.Create(
            "plan-1", "deal:1", currency, total,
            stages ?? BasicStages(), At);

    static FinancialLedger NewLedger() =>
        FinancialLedgerService.New("ledger:1", "deal:1");

    [Fact]
    public void Valid_plan_creates_with_active_status_and_planned_stages()
    {
        var result = Result();

        Assert.True(result.Ok);
        Assert.Empty(result.Violations);
        var plan = result.Plan!;
        Assert.Equal(PaymentPlanStatuses.Active, plan.Status);
        Assert.Equal("SAR", plan.Currency);
        Assert.Equal(100m, plan.TotalAmount);
        Assert.Equal(3, plan.Stages.Count);
        Assert.All(plan.Stages, s => Assert.Equal(PaymentPlanStageStatuses.Planned, s.Status));
        Assert.All(plan.Stages, s => Assert.Null(s.LedgerEntryId));
        Assert.False(PaymentPlans.IsFullyPosted(plan));
    }

    [Fact]
    public void Negotiation_stage_is_allowed_first_with_zero_amount()
    {
        var stages = new List<PaymentPlanStage>
        {
            Stage("negotiation", PaymentPlanStageKinds.Negotiation, 0m),
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m, "Paid"),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m, "Paid"),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m, "Received")
        };

        var result = Result(stages: stages);

        Assert.True(result.Ok);
        Assert.Equal(4, result.Plan!.Stages.Count);
    }

    [Fact]
    public void Plan_validation_refuses_bad_shapes()
    {
        Assert.Equal(PaymentPlanCodes.TotalInvalid, Result(total: 0m).RefusalCode);
        Assert.Equal(PaymentPlanCodes.CurrencyInvalid, Result(currency: "US").RefusalCode);
        Assert.Equal(PaymentPlanCodes.StagesMissing,
            Result(stages: Array.Empty<PaymentPlanStage>()).RefusalCode);

        Assert.Equal(PaymentPlanCodes.FundingMismatch, Result(stages: new[]
        {
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.SettlementMismatch, Result(stages: new[]
        {
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 90m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.StageKeyDuplicate, Result(stages: new[]
        {
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("deposit", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.StageKeyInvalid, Result(stages: new[]
        {
            Stage("Deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.StageKindUnknown, Result(stages: new[]
        {
            Stage("deposit", "barter", 20m),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.StageOrderInvalid, Result(stages: new[]
        {
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("negotiation", PaymentPlanStageKinds.Negotiation, 0m),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.StageAmountInvalid, Result(stages: new[]
        {
            Stage("negotiation", PaymentPlanStageKinds.Negotiation, 5m),
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);

        Assert.Equal(PaymentPlanCodes.StageDueStateInvalid, Result(stages: new[]
        {
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m, "bad due"),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).RefusalCode);
    }

    [Fact]
    public void Posting_funding_then_settlement_moves_ledger_to_settled()
    {
        var plan = Result().Plan!;
        var ledger = NewLedger();

        var deposit = PaymentPlans.RecordStage(plan, "deposit", ledger, At);
        Assert.True(deposit.Ok);
        Assert.Equal(LedgerEntryKinds.DepositHold, deposit.Entry!.Kind);
        Assert.Equal(20m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));
        Assert.Equal(-20m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));
        Assert.Equal(PaymentPlanStageStatuses.Posted, deposit.Stage!.Status);
        Assert.Equal(PaymentPlanStatuses.Active, plan.Status);
        Assert.False(PaymentPlans.IsFullyPosted(plan));

        var escrow = PaymentPlans.RecordStage(plan, "escrow", ledger, At.AddMinutes(1));
        Assert.True(escrow.Ok);
        Assert.Equal(LedgerEntryKinds.EscrowHold, escrow.Entry!.Kind);
        Assert.Equal(100m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));
        Assert.Equal(-100m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));

        var settlement = PaymentPlans.RecordStage(plan, "settlement", ledger, At.AddMinutes(2));
        Assert.True(settlement.Ok);
        Assert.Equal(LedgerEntryKinds.EscrowRelease, settlement.Entry!.Kind);
        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));
        Assert.Equal(100m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Seller, "SAR"));
        Assert.Equal(-100m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));
        Assert.Equal(PaymentPlanStatuses.Settled, plan.Status);
        Assert.True(PaymentPlans.IsFullyPosted(plan));
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public void Negotiation_posting_is_zero_entry_and_replay_is_idempotent()
    {
        var plan = Result(stages: new[]
        {
            Stage("negotiation", PaymentPlanStageKinds.Negotiation, 0m),
            Stage("deposit", PaymentPlanStageKinds.Deposit, 20m),
            Stage("escrow", PaymentPlanStageKinds.Escrow, 80m),
            Stage("settlement", PaymentPlanStageKinds.Settlement, 100m)
        }).Plan!;
        var ledger = NewLedger();

        var first = PaymentPlans.RecordStage(plan, "negotiation", ledger, At, "neg-key");
        Assert.True(first.Ok);
        Assert.False(first.Replayed);
        Assert.Equal(LedgerEntryKinds.Negotiation, first.Entry!.Kind);
        Assert.Equal(0m, first.Entry.Amount);
        Assert.Equal("buyer", first.Entry.FromAccount);
        Assert.Equal("seller", first.Entry.ToAccount);
        Assert.Equal(1, ledger.Entries.Count);
        Assert.Equal(PaymentPlanStatuses.Active, plan.Status);

        var replay = PaymentPlans.RecordStage(plan, "negotiation", ledger, At.AddMinutes(1), "neg-key");
        Assert.True(replay.Ok);
        Assert.True(replay.Replayed);
        Assert.Single(ledger.Entries);
        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));
    }

    [Fact]
    public void Replaying_a_posted_stage_does_not_append_a_second_entry()
    {
        var plan = Result().Plan!;
        var ledger = NewLedger();

        var first = PaymentPlans.RecordStage(plan, "deposit", ledger, At);
        var replay = PaymentPlans.RecordStage(plan, "deposit", ledger, At.AddMinutes(1));

        Assert.True(first.Ok);
        Assert.True(replay.Ok);
        Assert.True(replay.Replayed);
        Assert.Equal(first.Entry!.Id, replay.Entry!.Id);
        Assert.Single(ledger.Entries);
    }

    [Fact]
    public void Posting_refuses_unknown_cancelled_and_inactive_plans()
    {
        var plan = Result().Plan!;
        var ledger = NewLedger();

        var missing = PaymentPlans.RecordStage(plan, "ghost", ledger, At);
        Assert.False(missing.Ok);
        Assert.Equal(PaymentPlanCodes.StageNotFound, missing.RefusalCode);

        plan.Stages[0].Status = PaymentPlanStageStatuses.Cancelled;
        var cancelledStage = PaymentPlans.RecordStage(plan, plan.Stages[0].Key, ledger, At);
        Assert.False(cancelledStage.Ok);
        Assert.Equal(PaymentPlanCodes.StageCancelled, cancelledStage.RefusalCode);

        plan.Stages[0].Status = PaymentPlanStageStatuses.Planned;
        plan.Status = PaymentPlanStatuses.Cancelled;
        var cancelledPlan = PaymentPlans.RecordStage(plan, plan.Stages[0].Key, ledger, At);
        Assert.False(cancelledPlan.Ok);
        Assert.Equal(PaymentPlanCodes.PlanCancelled, cancelledPlan.RefusalCode);

        var noLedger = PaymentPlans.RecordStage(Result().Plan, "deposit", null, At);
        Assert.False(noLedger.Ok);
        Assert.Equal(PaymentPlanCodes.LedgerMissing, noLedger.RefusalCode);
    }

    [Fact]
    public void Ledger_idempotency_conflict_is_surfaced()
    {
        var plan = Result().Plan!;
        var ledger = NewLedger();
        FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            999m, "SAR", "other:ref", At, $"{plan.Id}:deposit");

        var posted = PaymentPlans.RecordStage(plan, "deposit", ledger, At);

        Assert.False(posted.Ok);
        Assert.Equal(LedgerCodes.IdempotencyConflict, posted.RefusalCode);
        Assert.Equal(PaymentPlanStageStatuses.Planned, plan.Stages[0].Status);
    }
}
