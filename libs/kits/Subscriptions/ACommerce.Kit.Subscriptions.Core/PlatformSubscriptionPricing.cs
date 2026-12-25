namespace ACommerce.Kit.Subscriptions;

/// <summary>
/// <para><b>سياسةُ سِعرِ اشتِراكِ المَنَصَّةِ المُعلَنَة</b> — قَرارُ المالِك:
/// 100 دولار شَهرِيّاً أَو 1000 دولار سَنَوِيّاً، وَخَصمُ 50٪ عَلى الشَهرِ
/// الأَوَّلِ (50 دولاراً بَدَلَ 100)، وَتَجرِبَةٌ مَجّانِيَّةٌ 3 أَيّامٍ عَلى
/// أَوَّلِ دُخولٍ بِلا اشتِراك.</para>
///
/// <para><b>ولا تُغيِّرُ هذِه الدالَّةُ كاتالوجَ الباقاتِ وَلا خُطَطَ
/// المُستَأجِرينَ المُخَزَّنَة</b>: هي مَصدَرُ الأَرقامِ المَعروضَةِ
/// وَالمُحتَسَبَةِ لِلعَرضِ وَالفَواتيرِ الداخِلِيَّة، وَلا تَكتُبُ
/// في قاعِدَةِ البَيانات.</para>
/// </summary>
public static class PlatformSubscriptionPricing
{
    public const string Currency = "USD";
    public const decimal MonthlyUsd = 100m;
    public const decimal AnnualUsd = 1000m;
    public const int FirstMonthDiscountPercent = 50;
    public const int TrialDays = 3;
    public const int MaxTrialApps = 2;
    public const int MaxTrialRoles = 2;

    /// <summary>قيمَةُ الخَصمِ عَلى أَوَّلِ فاتورَةٍ بِالدولار — نِصفُ الشَهرِيّ.</summary>
    public static decimal FirstInvoiceDiscountUsd => MonthlyUsd * FirstMonthDiscountPercent / 100m;

    /// <summary>أَوَّلُ فاتورَةٍ شَهرِيَّةٍ بَعدَ الخَصم: 50 دولاراً.</summary>
    public static decimal MonthlyFirstInvoiceUsd => MonthlyUsd - FirstInvoiceDiscountUsd;

    /// <summary>أَوَّلُ فاتورَةٍ سَنَوِيَّةٍ بَعدَ الخَصمِ نَفسِه: 950 دولاراً.</summary>
    public static decimal AnnualFirstInvoiceUsd => AnnualUsd - FirstInvoiceDiscountUsd;

    /// <summary>المَبلَغُ المُستَحَقُّ في أَوَّلِ فاتورَةٍ لِلنَمَطِ المُختار.</summary>
    public static decimal FirstInvoiceUsd(bool annual) => annual ? AnnualFirstInvoiceUsd : MonthlyFirstInvoiceUsd;

    /// <summary>المَبلَغُ المُتَجَدِّدُ بَعدَ الشَهرِ الأَوَّلِ (بِلا خَصمٍ).</summary>
    public static decimal RecurringUsd(bool annual) => annual ? AnnualUsd : MonthlyUsd;

    /// <summary>قيمَةُ الخَصمِ المُطَبَّقِ عَلى أَوَّلِ فاتورَةٍ لِلنَمَطِ المُختار.</summary>
    public static decimal FirstInvoiceDiscountFor(bool annual) => annual
        ? AnnualUsd - AnnualFirstInvoiceUsd
        : MonthlyUsd - MonthlyFirstInvoiceUsd;
}
