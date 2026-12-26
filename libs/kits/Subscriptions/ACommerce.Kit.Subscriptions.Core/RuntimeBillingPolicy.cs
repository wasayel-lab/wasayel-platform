using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ACommerce.Kit.Subscriptions;

public static class RuntimeBillingStates
{
    public const string None = "none";
    public const string Active = "active";
    public const string Low = "low";
    public const string Stopped = "stopped";
}

public static class RuntimeLedgerKinds
{
    public const string OpeningCredit = "opening_credit";
    public const string TopUp = "topup";
    public const string Usage = "usage";
    public const string Reversal = "reversal";
}

/// <summary>
/// <para><b>فوترةُ تشغيلِ المَتجَرِ</b>: مَبلَغٌ شَهريٌّ أَدنى، وَعَدّادُ
/// وَحَداتٍ يُخصَمُ بِالاستِخدام، وَرَصيدٌ مُنفَصِلٌ عَن رَسمِ التَصميم.
/// المالُ كُلُّهُ بِوَحَداتٍ صَحيحَةٍ (سِنتات) لا بِـ<c>double</c>،
/// وَدَفتَرٌ مُلحَقٌ لا يُعدَّلُ وَلا يُمحى.</para>
/// </summary>
public static class RuntimeBillingPolicy
{
    public const string Currency = PlatformSubscriptionPricing.Currency;

    public const long StartingCreditCents = 1500;
    public const long MinimumMonthlyCents = 900;
    public const long LowBalanceThresholdCents = 300;
    public const long TopUpMinCents = 500;
    public const long TopUpMaxCents = 100_000;
    public const int RiyadhOffsetHours = 3;

    public static readonly IReadOnlyList<long> TopUpPresetsCents = [500, 1000, 2500, 5000, 10000];

    public const string SubscriptionOrderKind = "subscription";
    public const string TopUpOrderKind = "runtime_topup";

    public static bool IsTopUpKind(string? kind)
        => string.Equals(kind?.Trim(), TopUpOrderKind, StringComparison.OrdinalIgnoreCase);

    public static bool IsSubscriptionKind(string? kind)
        => !IsTopUpKind(kind);

    public static string PeriodKey(DateTime utc)
        => utc.ToUniversalTime().AddHours(RiyadhOffsetHours).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static long ToCentsCeiling(decimal usd)
    {
        if (usd <= 0m) return 0;
        var scaled = usd * 100m;
        var cents = decimal.Ceiling(scaled);
        return cents > long.MaxValue ? long.MaxValue : (long)cents;
    }

    public static bool TryUsdToCents(decimal usd, out long cents)
    {
        cents = 0;
        if (usd <= 0m) return false;
        var scaled = usd * 100m;
        if (scaled != decimal.Truncate(scaled)) return false;
        if (scaled > long.MaxValue) return false;
        cents = (long)scaled;
        return true;
    }

    public static bool TryTopUpCents(string? raw, out long cents)
    {
        cents = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!decimal.TryParse(raw.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var usd))
            return false;
        if (!TryUsdToCents(usd, out cents)) return false;
        return cents >= TopUpMinCents && cents <= TopUpMaxCents;
    }

    public static decimal FromCents(long cents)
        => cents <= 0 ? 0m : cents / 100m;

    public static string FormatUsd(long cents)
        => FromCents(cents).ToString("0.##", CultureInfo.InvariantCulture);

    public static long TargetChargeCents(long meteredCents)
        => Math.Max(MinimumMonthlyCents, Math.Max(0, meteredCents));

    public static long IncrementalChargeCents(long meteredCents, long alreadyChargedCents)
    {
        var target = TargetChargeCents(meteredCents);
        return Math.Max(0, target - Math.Max(0, alreadyChargedCents));
    }

    public static long AvailableChargeCents(RuntimeWallet wallet)
        => Math.Max(0, wallet.BalanceCents);

    public static bool IsStopped(RuntimeWallet? wallet)
        => wallet is not null && wallet.BalanceCents <= 0;

    public static bool IsLow(RuntimeWallet? wallet)
        => wallet is not null && wallet.BalanceCents > 0
           && wallet.BalanceCents <= Math.Max(1, wallet.LowBalanceThresholdCents);

    public static string StateOf(RuntimeWallet? wallet)
    {
        if (wallet is null) return RuntimeBillingStates.None;
        if (wallet.BalanceCents <= 0) return RuntimeBillingStates.Stopped;
        if (wallet.BalanceCents <= Math.Max(1, wallet.LowBalanceThresholdCents)) return RuntimeBillingStates.Low;
        return RuntimeBillingStates.Active;
    }

    public static string OpeningEntryId(string slug) => $"rt:{slug}:opening";

    public static string TopUpEntryId(string slug, string orderId) => $"rt:{slug}:topup:{orderId}";

    public static string ReversalEntryId(string slug, string orderId) => $"rt:{slug}:reversal:{orderId}";

    public static string ChargeEntryId(string slug, string periodKey, long alreadyChargedCents)
        => $"rt:{slug}:charge:{periodKey}:{alreadyChargedCents}";

    public static string EntryHash(
        string previousHash, string id, string slug, string kind, long deltaCents,
        long balanceAfterCents, string currency, string periodKey, string reference, DateTime at)
    {
        var material = string.Join("|",
            previousHash ?? "",
            id,
            slug,
            kind,
            deltaCents.ToString(CultureInfo.InvariantCulture),
            balanceAfterCents.ToString(CultureInfo.InvariantCulture),
            currency,
            periodKey,
            reference,
            at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(material));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

public sealed class RuntimeWallet
{
    public string Id { get; set; } = "";
    public string TenantSlug { get; set; } = "";
    public string Currency { get; set; } = RuntimeBillingPolicy.Currency;
    public long BalanceCents { get; set; }
    public long LowBalanceThresholdCents { get; set; } = RuntimeBillingPolicy.LowBalanceThresholdCents;
    public long MinimumMonthlyCents { get; set; } = RuntimeBillingPolicy.MinimumMonthlyCents;
    public long StartingCreditCents { get; set; } = RuntimeBillingPolicy.StartingCreditCents;
    public bool OpeningCreditApplied { get; set; }
    public DateTime? OpeningCreditAt { get; set; }
    public int TopUpSequence { get; set; }
    public Dictionary<string, long> PeriodChargedCents { get; set; } = new(StringComparer.Ordinal);
    public List<string> AppliedTopUpOrderIds { get; set; } = [];
    public List<string> ReversedTopUpOrderIds { get; set; } = [];
    public long TotalCreditedCents { get; set; }
    public long TotalDebitedCents { get; set; }
    public string? LastEntryId { get; set; }
    public string? LastHash { get; set; }
    /// <summary>آخِرُ حالَةِ رَصيدٍ أُشعِرَ بِها المالِكُ بِالبَريد — لِئَلّا يَتَكَرَّرَ التَنبيهُ كُلَّ دَورَة.</summary>
    public string? LastAlertState { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class RuntimeLedgerEntry
{
    public string Id { get; set; } = "";
    public string TenantSlug { get; set; } = "";
    public string Kind { get; set; } = "";
    public long DeltaCents { get; set; }
    public long BalanceAfterCents { get; set; }
    public string Currency { get; set; } = RuntimeBillingPolicy.Currency;
    public string PeriodKey { get; set; } = "";
    public string Reference { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public string Actor { get; set; } = "";
    public DateTime At { get; set; }
    public string PreviousHash { get; set; } = "";
    public string Hash { get; set; } = "";
}
