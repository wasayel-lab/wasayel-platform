using System.Globalization;

namespace ACommerce.Kit.Subscriptions;

/// <summary>
/// <para><b>قَرارُ تَسعيرٍ مَنشورٌ لِوَحدَةٍ واحِدَةٍ مِن يَومٍ واحِد</b> — صَفٌّ لا يُعَدَّلُ ولا يُحذَف، والتَبديلُ نَشرٌ بِيَومٍ لاحِق.</para>
/// <para><b>والسِعرُ لا يُدخَلُ خاماً بَعدَ اليَوم</b> (‏2026-12-16): المُشرِفُ يُدخِلُ <see cref="UnitCost"/> — تَكلِفَةَ الوَحدَةِ المُقَدَّرَةَ
/// عَلى الاستِضافَة — و<see cref="MarginPercent"/> نِسبَةَ الرِبحِ فَوقَها، و<see cref="UnitPrice"/> حاصِلُهُما
/// (<see cref="OperatingRatePolicy.PriceOf"/>) مَحسوباً عِندَ النَشرِ ومَخزوناً مَعَهُما: فَالحِسابُ لاحِقاً لا يَضرِبُ ولا يُقَرِّب،
/// ومُراجِعُ الفاتورَةِ يَرى مِن أَينَ جاءَ السِعرُ لا السِعرَ وَحدَه.</para>
/// <para><b>و<see cref="Free"/> تَعطيلُ تَسعيرِ الوَحدَة</b> — قَرارٌ صَريحٌ بِأَنَّها مَجّانِيَّةٌ مِن يَومِه (سِعرُها صِفر)، وهو غَيرُ
/// «لا سِعرَ مَنشوراً» الَّذي يَبقى غَيرَ مُسَعَّرٍ ولا يُحسَبُ صِفراً. وصُفوفٌ قَديمَةٌ نُشِرَت قَبلَ هذا الحَقلِ تُقرَأُ
/// <c>Free = false</c> بِسِعرِها المَخزونِ كَما نُشِر — فَلا يُحَوِّلُ حَقلٌ جَديدٌ تاريخاً مَنشوراً إلى مَجّانِيَّة.</para>
/// </summary>
public sealed record OperatingRate(
    Guid Id, string Unit, decimal UnitPrice, string EffectiveFrom,
    DateTime PublishedAtUtc, Guid PublishedBy,
    decimal UnitCost = 0m, decimal MarginPercent = 0m, bool Free = false);

public static class OperatingRatePolicy
{
    // A quantity is a bigint; even its maximum must fit when multiplied by a rate.
    public static readonly decimal MaxUnitPrice = decimal.Floor(decimal.MaxValue / long.MaxValue);

    /// <summary>سَقفُ نِسبَةِ الرِبح — ما فَوقَه غَلَطُ إدخالٍ لا قَرارُ تَسعير. ووَحدَةٌ تَكلِفَتُها الحَدِّيَّةُ لا تُذكَرُ وسِعرُها قَرارُ
    /// قيمَةٍ (مِفتاحُ واجِهَةٍ مَثَلاً) تُكتَبُ تَكلِفَتُها هِيَ السِعرَ المَقصودَ ونِسبَتُها صِفراً — لا بِنِسبَةٍ خُرافِيَّة.</summary>
    public const decimal MaxMarginPercent = 10_000m;

    /// <summary>عَدَدُ المَنازِلِ المَحفوظَةِ في السِعرِ المَحسوب — اثنَتا عَشرَةَ لِأَنّ وَحدَةَ الرَفعِ بايتٌ واحِد: تَخزينُ جيجابايتٍ شَهراً
    /// بِأَقَلَّ مِن عُشرِ ريال يَجعَلُ البايتَ في حُدودِ 10⁻¹¹ ريال، وثَمانِ مَنازِلَ تُدَوِّرُه صِفراً — فَيَصيرُ الرَفعُ مَجّانِيّاً بِالتَقريبِ لا بِالقَرار.</summary>
    public const int PriceScale = 12;

    /// <summary>السِعرُ مِن التَكلِفَةِ والنِسبَة، مُقَرَّباً نُزولاً إلى <see cref="PriceScale"/> — التَقريبُ نُزولاً لِصالِحِ المَتجَر.</summary>
    public static decimal PriceOf(decimal cost, decimal marginPercent)
        => decimal.Round(cost * (1m + marginPercent / 100m), PriceScale, MidpointRounding.ToZero);

    /// <summary>
    /// <para>يُصادِقُ قَرارَ نَشرٍ قَبلَ كِتابَتِه: الوَحدَةُ مَعروفَة، والتَكلِفَةُ والنِسبَةُ ضِمنَ حَدَّيهِما (أَو مُهمَلَتانِ إن كانَ
    /// القَرارُ تَعطيلاً)، والسِعرُ المَحسوبُ تَحتَ السَقف، واليَومُ صالِحٌ غَيرُ ماضٍ ولَم يُنشَر لِلوَحدَةِ نَفسِها.</para>
    /// </summary>
    public static string? Validate(
        bool knownUnit, string unit, decimal? cost, decimal? marginPercent, bool free, string effectiveFrom,
        DateOnly today, IReadOnlyList<OperatingRate> history)
    {
        if (!knownUnit) return "unit_unknown";
        if (!free)
        {
            if (cost is null or < 0 || cost > MaxUnitPrice) return "cost_invalid";
            if (marginPercent is null or < 0 || marginPercent > MaxMarginPercent) return "margin_invalid";
            if (PriceOf(cost.Value, marginPercent.Value) > MaxUnitPrice) return "price_invalid";
        }
        if (!DateOnly.TryParseExact(effectiveFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day)) return "date_invalid";
        if (day < today) return "date_past";
        if (history.Any(r => r.Unit == unit && r.EffectiveFrom == effectiveFrom))
            return "date_published";
        return null;
    }

    public static OperatingRate? At(IReadOnlyList<OperatingRate> history, string unit, string day)
        => history.Where(r => r.Unit == unit && string.CompareOrdinal(r.EffectiveFrom, day) <= 0)
            .OrderByDescending(r => r.EffectiveFrom, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>القَرارُ السارِي اليَومَ لِوَحدَة — ما يَقرَؤُه المُشرِفُ في الصَفحَةِ لا ما يُحسَبُ بِه يَومٌ ماض.</summary>
    public static OperatingRate? Current(IReadOnlyList<OperatingRate> history, string unit, DateOnly today)
        => At(history, unit, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}
