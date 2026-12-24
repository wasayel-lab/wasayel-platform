namespace ACommerce.Platform.Flows;

public static class LedgerEntryKinds
{
    public const string Negotiation = "negotiation_terms";
    public const string DepositHold = "deposit_hold";
    public const string EscrowHold = "escrow_hold";
    public const string EscrowRelease = "escrow_release";
    public const string PaymentCapture = "payment_capture";
    public const string Refund = "refund";
    public const string Fee = "fee";
    public const string Adjustment = "adjustment";

    public static readonly IReadOnlyList<string> All =
        new[]
        {
            Negotiation, DepositHold, EscrowHold, EscrowRelease,
            PaymentCapture, Refund, Fee, Adjustment
        };

    private static readonly HashSet<string> Set = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? kind) => kind is not null && Set.Contains(kind);
}

public static class LedgerAccounts
{
    public const string Buyer = "buyer";
    public const string Seller = "seller";
    public const string Platform = "platform";
    public const string Escrow = "escrow";

    public static readonly IReadOnlyList<string> All =
        new[] { Buyer, Seller, Platform, Escrow };

    private static readonly HashSet<string> Set = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? account) => account is not null && Set.Contains(account);
}

public static class LedgerCodes
{
    public const string LedgerInvalid = "ledger_invalid";
    public const string EntryInvalid = "ledger_entry_invalid";
    public const string KindUnknown = "ledger_kind_unknown";
    public const string AccountUnknown = "ledger_account_unknown";
    public const string AccountsIdentical = "ledger_accounts_identical";
    public const string AmountInvalid = "ledger_amount_invalid";
    public const string CurrencyInvalid = "ledger_currency_invalid";
    public const string ReferenceMissing = "ledger_reference_missing";
    public const string IdempotencyKeyInvalid = "ledger_idempotency_key_invalid";
    public const string IdempotencyConflict = "ledger_idempotency_conflict";
    public const string MemoTooLong = "ledger_memo_too_long";
}

public sealed class FinancialLedgerEntry
{
    public string Id { get; set; } = "";
    public int Sequence { get; set; }
    public DateTime At { get; set; }
    public string Kind { get; set; } = "";
    public string FromAccount { get; set; } = "";
    public string ToAccount { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Reference { get; set; } = "";
    public string? IdempotencyKey { get; set; }
    public string? Memo { get; set; }
}

public sealed class FinancialLedger
{
    public string Id { get; set; } = "";
    public string Reference { get; set; } = "";
    public int NextSequence { get; set; } = 1;
    public List<FinancialLedgerEntry> Entries { get; set; } = new();
}

public sealed record LedgerResult(
    bool Ok,
    string? RefusalCode,
    FinancialLedger? Ledger,
    FinancialLedgerEntry? Entry,
    bool Replayed,
    string? MessageAr)
{
    public static LedgerResult Fail(string code, string message) =>
        new(false, code, null, null, false, message);

    public static LedgerResult Success(
        FinancialLedger ledger,
        FinancialLedgerEntry entry,
        bool replayed = false) =>
        new(true, null, ledger, entry, replayed, null);
}

public static class FinancialLedgerRules
{
    public static bool IsCurrency(string? currency)
    {
        var value = (currency ?? "").Trim().ToUpperInvariant();
        if (value.Length != 3) return false;
        foreach (var c in value)
            if (c < 'A' || c > 'Z') return false;
        return true;
    }

    public static decimal RoundAmount(decimal amount) =>
        decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static bool IsAmountScale(decimal amount) =>
        decimal.Round(amount, 2) == amount;
}

public static class FinancialLedgerService
{
    public static FinancialLedger New(string id, string reference)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Ledger id is required.", nameof(id));
        return new FinancialLedger
        {
            Id = id.Trim(),
            Reference = (reference ?? "").Trim(),
            NextSequence = 1,
            Entries = new List<FinancialLedgerEntry>()
        };
    }

    public static LedgerResult AppendTransfer(
        FinancialLedger ledger,
        string kind,
        string fromAccount,
        string toAccount,
        decimal amount,
        string currency,
        string reference,
        DateTime at,
        string? idempotencyKey = null,
        string? memo = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        if (ledger.Entries is null)
            return LedgerResult.Fail(
                LedgerCodes.LedgerInvalid,
                "دفتر القيود بلا قائمة قيود.");

        if (string.IsNullOrWhiteSpace(ledger.Id))
            return LedgerResult.Fail(
                LedgerCodes.LedgerInvalid,
                "معرّف الدفتر فارغ.");

        if (!LedgerEntryKinds.IsKnown(kind))
            return LedgerResult.Fail(
                LedgerCodes.KindUnknown,
                $"نوع القيد «{kind}» خارج المعجم المغلق.");

        if (!LedgerAccounts.IsKnown(fromAccount))
            return LedgerResult.Fail(
                LedgerCodes.AccountUnknown,
                $"الحساب المدين «{fromAccount}» خارج المعجم المغلق.");

        if (!LedgerAccounts.IsKnown(toAccount))
            return LedgerResult.Fail(
                LedgerCodes.AccountUnknown,
                $"الحساب الدائن «{toAccount}» خارج المعجم المغلق.");

        if (string.Equals(fromAccount, toAccount, StringComparison.Ordinal))
            return LedgerResult.Fail(
                LedgerCodes.AccountsIdentical,
                "لا يُسجَّل قيد بين الحساب نفسه.");

        var normalizedCurrency = (currency ?? "").Trim().ToUpperInvariant();
        if (!FinancialLedgerRules.IsCurrency(normalizedCurrency))
            return LedgerResult.Fail(
                LedgerCodes.CurrencyInvalid,
                $"العملة «{currency}» ليست رمزاً من ثلاثة أحرف.");

        var isNegotiation = string.Equals(kind, LedgerEntryKinds.Negotiation, StringComparison.Ordinal);
        if (isNegotiation)
        {
            if (amount != 0m)
                return LedgerResult.Fail(
                    LedgerCodes.AmountInvalid,
                    "قيد التفاوض لا يحمل مبلغاً نقدياً.");
        }
        else if (amount <= 0m || !FinancialLedgerRules.IsAmountScale(amount))
        {
            return LedgerResult.Fail(
                LedgerCodes.AmountInvalid,
                "المبلغ يجب أن يكون أكبر من صفر وبمنزلتين عشريتين على الأكثر.");
        }

        var normalizedReference = (reference ?? "").Trim();
        if (normalizedReference.Length == 0)
            return LedgerResult.Fail(
                LedgerCodes.ReferenceMissing,
                "مرجع القيد فارغ.");

        var normalizedKey = (idempotencyKey ?? "").Trim();
        if (normalizedKey.Length > 128)
            return LedgerResult.Fail(
                LedgerCodes.IdempotencyKeyInvalid,
                "مفتاح التكرار يتجاوز ١٢٨ محرفاً.");

        var normalizedMemo = (memo ?? "").Trim();
        if (normalizedMemo.Length > 500)
            return LedgerResult.Fail(
                LedgerCodes.MemoTooLong,
                "ملاحظة القيد تتجاوز ٥٠٠ محرف.");

        if (normalizedKey.Length > 0)
        {
            var prior = ledger.Entries.FirstOrDefault(e =>
                string.Equals(e.IdempotencyKey, normalizedKey, StringComparison.Ordinal));
            if (prior is not null)
            {
                var same = string.Equals(prior.Kind, kind, StringComparison.Ordinal)
                    && string.Equals(prior.FromAccount, fromAccount, StringComparison.Ordinal)
                    && string.Equals(prior.ToAccount, toAccount, StringComparison.Ordinal)
                    && prior.Amount == amount
                    && string.Equals(prior.Currency, normalizedCurrency, StringComparison.Ordinal)
                    && string.Equals(prior.Reference, normalizedReference, StringComparison.Ordinal);
                return same
                    ? LedgerResult.Success(ledger, prior, replayed: true)
                    : LedgerResult.Fail(
                        LedgerCodes.IdempotencyConflict,
                        $"مفتاح التكرار «{normalizedKey}» سبق أن سُجِّل بقيد مختلف.");
            }
        }

        var next = ledger.NextSequence > 0
            ? ledger.NextSequence
            : ledger.Entries.Count == 0
                ? 1
                : ledger.Entries.Max(e => e.Sequence) + 1;

        var entry = new FinancialLedgerEntry
        {
            Id = $"entry-{next}",
            Sequence = next,
            At = at,
            Kind = kind,
            FromAccount = fromAccount,
            ToAccount = toAccount,
            Amount = amount,
            Currency = normalizedCurrency,
            Reference = normalizedReference,
            IdempotencyKey = normalizedKey.Length > 0 ? normalizedKey : null,
            Memo = normalizedMemo.Length > 0 ? normalizedMemo : null
        };

        ledger.Entries.Add(entry);
        ledger.NextSequence = next + 1;
        return LedgerResult.Success(ledger, entry);
    }

    public static decimal BalanceOf(
        FinancialLedger ledger, string account, string currency)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var normalizedCurrency = (currency ?? "").Trim().ToUpperInvariant();
        decimal balance = 0m;

        foreach (var entry in ledger.Entries)
        {
            if (!string.Equals(entry.Currency, normalizedCurrency, StringComparison.Ordinal))
                continue;

            if (string.Equals(entry.ToAccount, account, StringComparison.Ordinal))
                balance += entry.Amount;
            if (string.Equals(entry.FromAccount, account, StringComparison.Ordinal))
                balance -= entry.Amount;
        }

        return balance;
    }

    public static IReadOnlyList<FinancialLedgerEntry> ByReference(
        FinancialLedger ledger, string reference)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var target = (reference ?? "").Trim();
        return ledger.Entries
            .Where(e => string.Equals(e.Reference, target, StringComparison.Ordinal))
            .OrderBy(e => e.Sequence)
            .ToArray();
    }
}
