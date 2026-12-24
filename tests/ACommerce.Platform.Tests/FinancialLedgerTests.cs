using ACommerce.Platform.Flows;
using Xunit;

namespace ACommerce.Platform.Tests;

public class FinancialLedgerTests
{
    static readonly DateTime At = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Ledger_appends_transfers_and_computes_balances()
    {
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");

        var first = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            100m, "sar", "deal:1", At, "k1");

        Assert.True(first.Ok);
        Assert.Equal("entry-1", first.Entry!.Id);
        Assert.Equal(1, first.Entry.Sequence);
        Assert.Equal("SAR", first.Entry.Currency);
        Assert.Equal(2, ledger.NextSequence);
        Assert.Equal(-100m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));
        Assert.Equal(100m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));

        var second = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.EscrowRelease,
            LedgerAccounts.Escrow, LedgerAccounts.Seller,
            40m, "SAR", "deal:1", At.AddMinutes(1), "k2");

        Assert.True(second.Ok);
        Assert.Equal("entry-2", second.Entry!.Id);
        Assert.Equal(2, ledger.Entries.Count);
        Assert.Equal(60m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Escrow, "SAR"));
        Assert.Equal(40m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Seller, "SAR"));
        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Platform, "SAR"));
        Assert.Equal(2, FinancialLedgerService.ByReference(ledger, "deal:1").Count);
        Assert.Empty(FinancialLedgerService.ByReference(ledger, "deal:2"));
    }

    [Fact]
    public void Balance_is_kept_per_currency()
    {
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");
        FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            10m, "USD", "deal:1", At);

        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));
        Assert.Equal(-10m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "USD"));
    }

    [Fact]
    public void Idempotency_replays_identical_entry_and_refuses_conflict()
    {
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");
        var first = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            50m, "SAR", "deal:1", At, "key-1");

        Assert.True(first.Ok);
        Assert.False(first.Replayed);

        var replay = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            50m, "SAR", "deal:1", At.AddMinutes(1), "key-1");

        Assert.True(replay.Ok);
        Assert.True(replay.Replayed);
        Assert.Single(ledger.Entries);
        Assert.Equal(2, ledger.NextSequence);

        var conflict = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            60m, "SAR", "deal:1", At.AddMinutes(2), "key-1");

        Assert.False(conflict.Ok);
        Assert.Equal(LedgerCodes.IdempotencyConflict, conflict.RefusalCode);
        Assert.Single(ledger.Entries);
    }

    [Fact]
    public void Negotiation_entry_is_zero_amount_and_does_not_move_balance()
    {
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");

        var posted = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.Negotiation,
            LedgerAccounts.Buyer, LedgerAccounts.Seller,
            0m, "SAR", "deal:1", At, "neg-1", "agreed 250 SAR");

        Assert.True(posted.Ok);
        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Buyer, "SAR"));
        Assert.Equal(0m, FinancialLedgerService.BalanceOf(ledger, LedgerAccounts.Seller, "SAR"));

        var nonZero = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.Negotiation,
            LedgerAccounts.Buyer, LedgerAccounts.Seller,
            1m, "SAR", "deal:1", At, "neg-2");
        Assert.False(nonZero.Ok);
        Assert.Equal(LedgerCodes.AmountInvalid, nonZero.RefusalCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.234")]
    public void Invalid_amounts_are_refused(string raw)
    {
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");
        var amount = decimal.Parse(raw, System.Globalization.CultureInfo.InvariantCulture);

        var result = FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold,
            LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            amount, "SAR", "deal:1", At);

        Assert.False(result.Ok);
        Assert.Equal(LedgerCodes.AmountInvalid, result.RefusalCode);
    }

    [Fact]
    public void Invalid_vocabularies_and_identity_are_refused()
    {
        var ledger = FinancialLedgerService.New("ledger:1", "deal:1");

        Assert.Equal(LedgerCodes.KindUnknown, FinancialLedgerService.AppendTransfer(
            ledger, "magic", LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            10m, "SAR", "deal:1", At).RefusalCode);

        Assert.Equal(LedgerCodes.AccountUnknown, FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold, "bank", LedgerAccounts.Escrow,
            10m, "SAR", "deal:1", At).RefusalCode);

        Assert.Equal(LedgerCodes.AccountsIdentical, FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold, LedgerAccounts.Buyer, LedgerAccounts.Buyer,
            10m, "SAR", "deal:1", At).RefusalCode);

        Assert.Equal(LedgerCodes.CurrencyInvalid, FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold, LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            10m, "US", "deal:1", At).RefusalCode);

        Assert.Equal(LedgerCodes.ReferenceMissing, FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold, LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            10m, "SAR", " ", At).RefusalCode);

        Assert.Equal(LedgerCodes.MemoTooLong, FinancialLedgerService.AppendTransfer(
            ledger, LedgerEntryKinds.DepositHold, LedgerAccounts.Buyer, LedgerAccounts.Escrow,
            10m, "SAR", "deal:1", At, memo: new string('x', 501)).RefusalCode);

        Assert.Empty(ledger.Entries);
    }
}
