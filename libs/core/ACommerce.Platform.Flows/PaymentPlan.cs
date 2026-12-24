namespace ACommerce.Platform.Flows;

public static class PaymentPlanStageKinds
{
    public const string Negotiation = "negotiation";
    public const string Deposit = "deposit";
    public const string Escrow = "escrow";
    public const string Settlement = "settlement";

    public static readonly IReadOnlyList<string> All =
        new[] { Negotiation, Deposit, Escrow, Settlement };

    private static readonly HashSet<string> Set = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? kind) => kind is not null && Set.Contains(kind);
}

public static class PaymentPlanStatuses
{
    public const string Active = "active";
    public const string Settled = "settled";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All =
        new[] { Active, Settled, Cancelled };

    private static readonly HashSet<string> Set = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? status) => status is not null && Set.Contains(status);
}

public static class PaymentPlanStageStatuses
{
    public const string Planned = "planned";
    public const string Posted = "posted";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlyList<string> All =
        new[] { Planned, Posted, Cancelled };

    private static readonly HashSet<string> Set = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? status) => status is not null && Set.Contains(status);
}

public static class PaymentPlanCodes
{
    public const string PlanInvalid = "payment_plan_invalid";
    public const string PlanIdInvalid = "payment_plan_id_invalid";
    public const string ReferenceMissing = "payment_plan_reference_missing";
    public const string CurrencyInvalid = "payment_plan_currency_invalid";
    public const string TotalInvalid = "payment_plan_total_invalid";
    public const string StagesMissing = "payment_plan_stages_missing";
    public const string StageKeyInvalid = "payment_plan_stage_key_invalid";
    public const string StageKeyDuplicate = "payment_plan_stage_key_duplicate";
    public const string StageKindUnknown = "payment_plan_stage_kind_unknown";
    public const string StageAmountInvalid = "payment_plan_stage_amount_invalid";
    public const string StageOrderInvalid = "payment_plan_stage_order_invalid";
    public const string StageDueStateInvalid = "payment_plan_stage_due_state_invalid";
    public const string StageStatusInvalid = "payment_plan_stage_status_invalid";
    public const string FundingMismatch = "payment_plan_funding_mismatch";
    public const string SettlementMismatch = "payment_plan_settlement_mismatch";
    public const string StageNotFound = "payment_plan_stage_not_found";
    public const string StageCancelled = "payment_plan_stage_cancelled";
    public const string PlanCancelled = "payment_plan_cancelled";
    public const string PlanNotActive = "payment_plan_not_active";
    public const string LedgerMissing = "payment_plan_ledger_missing";
    public const string LedgerRefused = "payment_plan_ledger_refused";
}

public sealed record PaymentPlanViolation(string Code, string MessageAr);

public sealed class PaymentPlanStage
{
    public string Key { get; set; } = "";
    public string Kind { get; set; } = "";
    public decimal Amount { get; set; }
    public string? DueState { get; set; }
    public string Status { get; set; } = PaymentPlanStageStatuses.Planned;
    public string? LedgerEntryId { get; set; }
    public string? LedgerIdempotencyKey { get; set; }
    public DateTime? PostedAt { get; set; }

    public PaymentPlanStage Clone() => new()
    {
        Key = Key,
        Kind = Kind,
        Amount = Amount,
        DueState = DueState,
        Status = Status,
        LedgerEntryId = LedgerEntryId,
        LedgerIdempotencyKey = LedgerIdempotencyKey,
        PostedAt = PostedAt
    };
}

public sealed class PaymentPlan
{
    public string Id { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Currency { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = PaymentPlanStatuses.Active;
    public List<PaymentPlanStage> Stages { get; set; } = new();
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed record PaymentPlanResult(
    bool Ok,
    string? RefusalCode,
    PaymentPlan? Plan,
    IReadOnlyList<PaymentPlanViolation> Violations,
    string? MessageAr)
{
    public static PaymentPlanResult Fail(
        string code, string message,
        IReadOnlyList<PaymentPlanViolation>? violations = null) =>
        new(false, code, null, violations ?? Array.Empty<PaymentPlanViolation>(), message);

    public static PaymentPlanResult Success(PaymentPlan plan) =>
        new(true, null, plan, Array.Empty<PaymentPlanViolation>(), null);
}

public sealed record PaymentPlanPostingResult(
    bool Ok,
    string? RefusalCode,
    PaymentPlan? Plan,
    PaymentPlanStage? Stage,
    FinancialLedgerEntry? Entry,
    bool Replayed,
    string? MessageAr)
{
    public static PaymentPlanPostingResult Fail(
        string code, string message, PaymentPlan? plan = null) =>
        new(false, code, plan, null, null, false, message);

    public static PaymentPlanPostingResult Success(
        PaymentPlan plan,
        PaymentPlanStage stage,
        FinancialLedgerEntry? entry,
        bool replayed = false) =>
        new(true, null, plan, stage, entry, replayed, null);
}

public static class PaymentPlanValidator
{
    public static bool IsValid(PaymentPlan? plan) => Validate(plan).Count == 0;

    public static IReadOnlyList<PaymentPlanViolation> Validate(PaymentPlan? plan)
    {
        var violations = new List<PaymentPlanViolation>();
        if (plan is null)
        {
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.PlanInvalid, "خطة الدفع فارغة."));
            return violations;
        }

        if (string.IsNullOrWhiteSpace(plan.Id))
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.PlanIdInvalid, "معرّف خطة الدفع فارغ."));

        if (string.IsNullOrWhiteSpace(plan.Reference))
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.ReferenceMissing, "مرجع خطة الدفع فارغ."));

        var currency = (plan.Currency ?? "").Trim().ToUpperInvariant();
        if (!FinancialLedgerRules.IsCurrency(currency))
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.CurrencyInvalid, "عملة الخطة ليست رمزاً من ثلاثة أحرف."));

        if (plan.TotalAmount <= 0m || !FinancialLedgerRules.IsAmountScale(plan.TotalAmount))
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.TotalInvalid,
                "إجمالي الخطة يجب أن يكون أكبر من صفر وبمنزلتين عشريتين على الأكثر."));

        if (!PaymentPlanStatuses.IsKnown(plan.Status))
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.PlanInvalid, $"حالة الخطة «{plan.Status}» خارج المعجم المغلق."));

        var stages = plan.Stages ?? new List<PaymentPlanStage>();
        if (stages.Count == 0)
        {
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.StagesMissing, "الخطة بلا مراحل."));
            return violations;
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var negotiationCount = 0;
        decimal funding = 0m;
        decimal settlement = 0m;

        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            if (stage is null)
            {
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.PlanInvalid, "مرحلة فارغة داخل الخطة."));
                continue;
            }

            if (!IsStageKey(stage.Key))
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.StageKeyInvalid, $"مفتاح المرحلة «{stage.Key}» غير صالح."));
            else if (!keys.Add(stage.Key))
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.StageKeyDuplicate, $"مفتاح المرحلة «{stage.Key}» مكرّر."));

            if (!PaymentPlanStageKinds.IsKnown(stage.Kind))
            {
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.StageKindUnknown,
                    $"نوع المرحلة «{stage.Kind}» خارج المعجم المغلق."));
                continue;
            }

            if (!PaymentPlanStageStatuses.IsKnown(stage.Status))
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.StageStatusInvalid,
                    $"حالة المرحلة «{stage.Status}» خارج المعجم المغلق."));

            if (!string.IsNullOrWhiteSpace(stage.DueState) && !IsDueState(stage.DueState))
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.StageDueStateInvalid,
                    $"حالة الاستحقاق «{stage.DueState}» غير صالحة."));

            if (stage.Kind == PaymentPlanStageKinds.Negotiation)
            {
                negotiationCount++;
                if (i != 0)
                    violations.Add(new PaymentPlanViolation(
                        PaymentPlanCodes.StageOrderInvalid,
                        "مرحلة التفاوض يجب أن تكون أول مرحلة."));
                if (stage.Amount != 0m)
                    violations.Add(new PaymentPlanViolation(
                        PaymentPlanCodes.StageAmountInvalid,
                        "مرحلة التفاوض لا تحمل مبلغاً نقدياً."));
                continue;
            }

            if (stage.Amount <= 0m || !FinancialLedgerRules.IsAmountScale(stage.Amount))
                violations.Add(new PaymentPlanViolation(
                    PaymentPlanCodes.StageAmountInvalid,
                    $"مبلغ المرحلة «{stage.Key}» غير صالح."));

            if (stage.Kind == PaymentPlanStageKinds.Deposit || stage.Kind == PaymentPlanStageKinds.Escrow)
                funding += stage.Amount;
            else if (stage.Kind == PaymentPlanStageKinds.Settlement)
                settlement += stage.Amount;
        }

        if (negotiationCount > 1)
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.StageOrderInvalid,
                "لا يُسمح بأكثر من مرحلة تفاوض واحدة."));

        if (funding != plan.TotalAmount)
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.FundingMismatch,
                "مجموع مراحل التمويل يجب أن يساوي إجمالي الخطة."));

        if (settlement != plan.TotalAmount)
            violations.Add(new PaymentPlanViolation(
                PaymentPlanCodes.SettlementMismatch,
                "مجموع مراحل التسوية يجب أن يساوي إجمالي الخطة."));

        return violations;
    }

    private static bool IsStageKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 32) return false;
        var first = key[0];
        if (first < 'a' || first > 'z') return false;
        foreach (var c in key)
        {
            var ok = (c >= 'a' && c <= 'z')
                     || (c >= '0' && c <= '9')
                     || c == '_';
            if (!ok) return false;
        }
        return true;
    }

    private static bool IsDueState(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 64) return false;
        foreach (var c in value)
        {
            var ok = (c >= 'A' && c <= 'Z')
                     || (c >= 'a' && c <= 'z')
                     || (c >= '0' && c <= '9')
                     || c == '_' || c == '-' || c == '.';
            if (!ok) return false;
        }
        return true;
    }
}

public static class PaymentPlans
{
    public static PaymentPlanResult Create(
        string id,
        string reference,
        string currency,
        decimal totalAmount,
        IEnumerable<PaymentPlanStage>? stages,
        DateTime at)
    {
        var plan = new PaymentPlan
        {
            Id = (id ?? "").Trim(),
            Reference = (reference ?? "").Trim(),
            Currency = (currency ?? "").Trim().ToUpperInvariant(),
            TotalAmount = totalAmount,
            Status = PaymentPlanStatuses.Active,
            CreatedAt = at,
            UpdatedAt = at,
            Stages = (stages ?? Array.Empty<PaymentPlanStage>())
                .Select(s => s?.Clone() ?? new PaymentPlanStage())
                .ToList()
        };

        foreach (var stage in plan.Stages)
        {
            stage.Status = PaymentPlanStageStatuses.Planned;
            stage.LedgerEntryId = null;
            stage.LedgerIdempotencyKey = null;
            stage.PostedAt = null;
        }

        var violations = PaymentPlanValidator.Validate(plan);
        if (violations.Count > 0)
            return PaymentPlanResult.Fail(
                violations[0].Code,
                violations[0].MessageAr,
                violations);

        return PaymentPlanResult.Success(plan);
    }

    public static PaymentPlanPostingResult RecordStage(
        PaymentPlan? plan,
        string? stageKey,
        FinancialLedger? ledger,
        DateTime at,
        string? idempotencyKey = null)
    {
        if (plan is null)
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.PlanInvalid, "خطة الدفع فارغة.");

        if (ledger is null)
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.LedgerMissing, "دفتر القيود فارغ.", plan);

        var stage = plan.Stages?.FirstOrDefault(s =>
            string.Equals(s.Key, (stageKey ?? "").Trim(), StringComparison.Ordinal));
        if (stage is null)
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.StageNotFound,
                $"المرحلة «{stageKey}» غير موجودة في الخطة.", plan);

        if (string.Equals(stage.Status, PaymentPlanStageStatuses.Posted, StringComparison.Ordinal))
        {
            var existing = ledger.Entries.FirstOrDefault(e =>
                string.Equals(e.Id, stage.LedgerEntryId, StringComparison.Ordinal));
            return PaymentPlanPostingResult.Success(plan, stage, existing, replayed: true);
        }

        if (string.Equals(stage.Status, PaymentPlanStageStatuses.Cancelled, StringComparison.Ordinal))
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.StageCancelled,
                $"المرحلة «{stage.Key}» ملغاة.", plan);

        if (string.Equals(plan.Status, PaymentPlanStatuses.Cancelled, StringComparison.Ordinal))
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.PlanCancelled, "الخطة ملغاة.", plan);

        if (!string.Equals(plan.Status, PaymentPlanStatuses.Active, StringComparison.Ordinal))
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.PlanNotActive,
                $"الخطة في حالة «{plan.Status}» ولا تقبل ترحيلاً جديداً.", plan);

        var (kind, from, to, amount, memo) = stage.Kind switch
        {
            PaymentPlanStageKinds.Negotiation => (
                LedgerEntryKinds.Negotiation,
                LedgerAccounts.Buyer,
                LedgerAccounts.Seller,
                0m,
                $"{plan.Id}:{stage.Key}:agreed {plan.TotalAmount} {plan.Currency}"),
            PaymentPlanStageKinds.Deposit => (
                LedgerEntryKinds.DepositHold,
                LedgerAccounts.Buyer,
                LedgerAccounts.Escrow,
                stage.Amount,
                $"{plan.Id}:{stage.Key}"),
            PaymentPlanStageKinds.Escrow => (
                LedgerEntryKinds.EscrowHold,
                LedgerAccounts.Buyer,
                LedgerAccounts.Escrow,
                stage.Amount,
                $"{plan.Id}:{stage.Key}"),
            PaymentPlanStageKinds.Settlement => (
                LedgerEntryKinds.EscrowRelease,
                LedgerAccounts.Escrow,
                LedgerAccounts.Seller,
                stage.Amount,
                $"{plan.Id}:{stage.Key}"),
            _ => ("", "", "", 0m, "")
        };

        if (kind.Length == 0)
            return PaymentPlanPostingResult.Fail(
                PaymentPlanCodes.StageKindUnknown,
                $"نوع المرحلة «{stage.Kind}» خارج المعجم المغلق.", plan);

        var key = (idempotencyKey ?? "").Trim();
        if (key.Length == 0) key = $"{plan.Id}:{stage.Key}";

        var appended = FinancialLedgerService.AppendTransfer(
            ledger, kind, from, to, amount, plan.Currency, plan.Reference, at, key, memo);
        if (!appended.Ok || appended.Entry is null)
            return PaymentPlanPostingResult.Fail(
                string.IsNullOrWhiteSpace(appended.RefusalCode)
                    ? PaymentPlanCodes.LedgerRefused
                    : appended.RefusalCode,
                appended.MessageAr ?? "رفض الدفتر ترحيل المرحلة.", plan);

        stage.Status = PaymentPlanStageStatuses.Posted;
        stage.LedgerEntryId = appended.Entry.Id;
        stage.LedgerIdempotencyKey = key;
        stage.PostedAt = at;
        plan.UpdatedAt = at;

        if (plan.Stages.All(s =>
                string.Equals(s.Status, PaymentPlanStageStatuses.Posted, StringComparison.Ordinal)))
            plan.Status = PaymentPlanStatuses.Settled;

        return PaymentPlanPostingResult.Success(
            plan, stage, appended.Entry, replayed: appended.Replayed);
    }

    public static bool IsFullyPosted(PaymentPlan? plan) =>
        plan is not null
        && plan.Stages.Count > 0
        && plan.Stages.All(s =>
            string.Equals(s.Status, PaymentPlanStageStatuses.Posted, StringComparison.Ordinal));
}
