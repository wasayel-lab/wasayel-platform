using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.I18n;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

/// <summary>
/// <para>حُدود الباقَة لِمُدَّة ٣٠ يَوم. <b>وكُلُّ حَدٍّ مُنتَهٍ — لا
/// <c>int.MaxValue</c> بَعدَ اليَوم.</b></para>
///
/// <para><b>العِلَّةُ المَقيسَة (‏2026-08-30)</b>: كانَت <c>scale</c>
/// تَحمِل <c>int.MaxValue</c> في الحُدودِ الثَلاثَة، فَشَرطُ البَوّابَةِ
/// <c>u.AnalysesUsed &gt;= l.AnalysesPerMonth</c> <b>لا يَصدُق أَبَداً</b>
/// — أَي بَوّابَةٌ مَكتوبَةٌ لا تُغلَق. وكُلُّ تَحليلٍ نِداءُ نَموذَجِ
/// لُغَةٍ على <b>مِفتاحِ المالِك</b>: فَالحَدُّ اللانِهائيُّ لَيسَ
/// كَرَماً في باقَةٍ بَل <b>فاتورَةً مَفتوحَةً على حِسابِه</b>. وقَد
/// اجتَمَعَ ذلك مَعَ تَرقِيَةٍ ذاتِيَّةٍ بِلا دَفعٍ في
/// <c>/studio/billing/select</c>، فَصارَ أَيُّ زائِرٍ يَملِك سَقفاً
/// لا نِهائِيّاً على مِفتاحٍ لَيسَ لَه.</para>
///
/// <para><b>سُحِبَ <c>AllowCustomPattern</c></b> (كانَ <c>false</c> في
/// spark و lite، و<c>true</c> في growth و scale). كانَ يُعرَض ميزَةً
/// مَدفوعَة في صَفحَة الباقات وفي نافِذَة التَرقِيَة، و<b>لَم يَفحَصه
/// مَوضِع واحِد</b> — سَبع إصاباتٍ كُلُّها تَعريف أَو عَرض.</para>
///
/// <para>ولَم يُفرَض لِأَنّ المَسار الَّذي يَحرُسُه <b>غَير مَوجود</b>:
/// نَمَط التَطبيق تَستَنبِطُه قَواعِد
/// <see cref="PatternMatcher"/> مِن إجابات الاكتِشاف، ويُخَزَّن في
/// <c>IncubatorSession.SuggestedPattern</c>، ويَقرَؤُه
/// <c>/studio/s/{id}/build</c> مُباشَرَةً — واستِمارَة البِناء تُرسِل
/// الاسم والسلاج واللَون والشِعار والمَدينَة **ولا تُرسِل نَمَطاً**.
/// فَلا اختِيار لِلمُستَخدِم ولا تَعديل بَعد الإنشاء. حِراسَة مَعدومٍ
/// شَرطٌ لا يَكذِب أَبَداً — وذلك أَسوَأ مِن غِيابِه، لِأَنَّه يُوهِم
/// أَنّ المَنع قائِم.</para>
///
/// <para>القاعِدَة المُطَبَّقَة: تُباع الميزَة حينَ توجَد. فَحينَ يُبنى
/// اختِيار النَمَط، يَعود الحَقل ويَعود سَطراه في
/// <c>StudioBilling.razor</c> و<c>UpgradePrompt.razor</c> — ومَعَهُما
/// فَحصٌ حَقيقيّ عِندَ البِناء.</para>
/// </summary>
public sealed record TierLimits(
    string Tier, string LabelAr, int MonthlyPriceSar,
    int AnalysesPerMonth, int RefinesPerMonth, int StoresMax,
    bool AllowExport);

public static class TierCatalog
{
    /// <summary>
    /// <para><b>حُدودُ الدَرَجَةِ المَجّانِيَّةِ <u>قَبلَ</u> الرَفعِ
    /// المُؤَقَّت</b> — مَحفوظَةٌ بَياناتٍ لا تَعليقاً، فَالعَودَةُ يَومَ
    /// يَستَقِرُّ التَسعيرُ سَطرٌ واحِدٌ لا أَثَرٌ يُعادُ
    /// اكتِشافُه.</para>
    ///
    /// <para><b>ولِماذا سِجِلٌّ كامِلٌ لا ثَلاثَةُ أَعداد</b>: الرَفعُ
    /// مَسَّ أَربَعَةَ حُقولٍ لا ثَلاثَة (‏<c>AllowExport</c> مِنها)،
    /// وسِجِلٌّ واحِدٌ يَحمِلُها كُلَّها يَمنَعُ أَن يُعادَ ثَلاثَةٌ
    /// ويُنسى رابِع.</para>
    /// </summary>
    public static readonly TierLimits FreeTierBeforeRaise =
        new("spark", "Spark", 99, AnalysesPerMonth: 1, RefinesPerMonth: 3,
            StoresMax: 1, AllowExport: false);

    /// <summary>
    /// <para><b>أَمَرفوعَةٌ الدَرَجَةُ المَجّانِيَّةُ رَفعاً
    /// مُؤَقَّتاً؟</b> — عَلامَةٌ يَقرَؤُها الاختِبار، فَالرَفعُ
    /// حالَةٌ مُعلَنَةٌ لا انجِرافٌ صامِت.</para>
    ///
    /// <para><b>قَرارُ المالِكِ يَومَ ‏2026-08-30</b>: تُرفَعُ الحُدودُ
    /// <b>حَتّى يَستَقِرَّ التَسعير</b> — ولا يُفتَرَضُ سِعرٌ ولا
    /// يُبنى بَيعٌ ذاتيّ. فَهذِه العَلامَةُ تَعودُ <c>false</c> وتَعودُ
    /// مَعَها <see cref="FreeTierBeforeRaise"/> يَومَ يُكتَبُ
    /// السِعر.</para>
    /// </summary>
    public const bool FreeTierTemporarilyRaised = true;

    public static readonly IReadOnlyDictionary<string, TierLimits> All = new Dictionary<string, TierLimits>
    {
        // ═══ رَفعٌ **مُؤَقَّت** — حَتّى يَستَقِرَّ التَسعير ═══════════
        //
        // **الحالَةُ الَّتي رُفِعَت** (‏`FreeTierBeforeRaise`): ‏1 تَحليل
        // · 3 تَحسينات · مَتجَرٌ واحِد · بِلا تَصديرِ دِراسَة. وهي
        // **حالَةُ كُلِّ مُستَأجِرٍ في المُستَودَعِ كُلِّه** لا حالَةَ
        // مَن اختارَ المَجّانِيَّة: `StudioUser.Tier` افتِراضُها
        // `"spark"`، وكاتِبُها الوَحيدُ خَلفَ رَفضٍ لا يُعبَر. أَي
        // أَنّ هذِه الأَرقامَ لَم تَكُن سِياسَةَ باقَةٍ بَل **سَقفَ
        // المُنتَجِ كُلِّه**.
        //
        // **والأَرقامُ الجَديدَةُ مَنقولَةٌ لا مَنحوتَة** (القاعِدَة ١٦):
        // هي بِحَرفِها أَرقامُ `scale` أَدناه — تَكليفُ المالِكِ يَومَ
        // ‏2026-08-30 (‏40 · 200 · 40). فَلا رَقمَ يُخترَعُ هُنا، ويَبقى
        // السَقفُ **مُنتَهِياً** فَتُغلَقُ البَوّابَةُ في وَجهِ حَلقَةٍ
        // آلِيَّةٍ تُنفِقُ مِفتاحَ نَموذَجِ لُغَةِ المالِك — وهي بِعَينِها
        // الكَلفَةُ الَّتي أَغلَقَتها المَوجَةُ السابِقَة.
        //
        // **وما لَم يُمَسّ**: السِعرُ ‏99 كَما هُوَ — الرَفعُ حُدودٌ لا
        // تَسعير، ونَصُّ المالِكِ صَريح: لا يُفتَرَضُ سِعر. وحارِسُ
        // `RefusePrice` بِحَرفِه، فَلا دَرَجَةَ بِسِعرٍ تُمنَحُ ذاتِيّاً.
        //
        // **والعَودَة** سَطران: `FreeTierTemporarilyRaised = false` وهذا
        // السَطرُ يُعادُ مِن `FreeTierBeforeRaise`.
        ["spark"]  = new("spark",  "Spark",   99,  AnalysesPerMonth: 40, RefinesPerMonth: 200,
                         StoresMax: 40, AllowExport: true),
        ["lite"]   = new("lite",   "Lite",    199, AnalysesPerMonth: 3, RefinesPerMonth: 10,
                         StoresMax: 3, AllowExport: true),
        ["growth"] = new("growth", "Growth",  399, AnalysesPerMonth: 10, RefinesPerMonth: 50,
                         StoresMax: 10, AllowExport: true),
        // ‏`scale` — أَرقامٌ **مُنتَهِيَة**، مَصدَرُها تَكليفُ المالِكِ
        // يَومَ ‏2026-08-30 (‏40 تَحليلاً · 200 تَحسيناً · 40 مَتجَراً)
        // لا اجتِهادُ الكود (القاعِدَة ١٦). وهي أَربَعَةُ أَضعافِ
        // `growth` في التَحاليلِ والمَتاجِر — فَالسَقفُ يَبقى بَعيداً
        // عَن مُستَخدِمٍ حَقيقيّ، وقَريباً بِما يَكفي لِيُغلِقَ البابَ
        // في وَجهِ حَلقَةٍ آلِيَّة.
        ["scale"]  = new("scale",  "Scale",   999, AnalysesPerMonth: 40,
                         RefinesPerMonth: 200, StoresMax: 40,
                         AllowExport: true),
    };

    public static TierLimits For(string tier)
        => All.TryGetValue(tier, out var t) ? t : All["spark"];

    /// <summary>
    /// <para><b>أَتَفوقُ <paramref name="candidate"/> على
    /// <paramref name="current"/> فِعلاً؟</b> — لا أَغلى ثَمَناً، بَل
    /// <b>أَوسَعُ حَدّاً</b>: لا تَنقُصُ في أَيِّ حَدٍّ، وتَزيدُ في
    /// واحِدٍ عَلى الأَقَلّ.</para>
    ///
    /// <para><b>ولِماذا دالَّةٌ نَقِيَّةٌ هُنا لا تَرتيبٌ مَكتوبٌ في
    /// الشاشَة</b> (القاعِدَة ٢): التَرتيبُ الثابِتُ
    /// (<c>spark → lite → growth → scale</c>) كانَ صَحيحاً ما دامَتِ
    /// الأَسعارُ والحُدودُ تَصعَدُ مَعاً. ويَومَ رُفِعَتِ
    /// المَجّانِيَّةُ إلى سَقفِ <c>scale</c> انفَصَلَ الأَمران —
    /// فَصارَ التَرتيبُ الثابِتُ يَعرِضُ <b>تَنازُلاً بِثَمَن</b>. دالَّةٌ
    /// تُحسَبُ مِنَ الأَرقامِ نَفسِها تَبقى صَحيحَةً على
    /// <b>طَرَفَي</b> العَلَم، فَلا تَحتاجُ أَن تُذكَرَ يَومَ
    /// يُقلَب.</para>
    /// </summary>
    public static bool Exceeds(TierLimits candidate, TierLimits current)
        => candidate.AnalysesPerMonth >= current.AnalysesPerMonth
        && candidate.RefinesPerMonth  >= current.RefinesPerMonth
        && candidate.StoresMax        >= current.StoresMax
        && (candidate.AllowExport || !current.AllowExport)
        && (candidate.AnalysesPerMonth > current.AnalysesPerMonth
         || candidate.RefinesPerMonth  > current.RefinesPerMonth
         || candidate.StoresMax        > current.StoresMax
         || (candidate.AllowExport && !current.AllowExport));

    /// <summary>
    /// <para><b>الدَرَجَةُ الَّتي تُعرَضُ تَرقِيَةً لِمَن هُوَ على
    /// <paramref name="currentTier"/></b> — أَرخَصُ دَرَجَةٍ
    /// <see cref="Exceeds">تَفوقُه فِعلاً</see>، أَو <c>null</c> إن لَم
    /// توجَد.</para>
    ///
    /// <para><b>العِلَّةُ المَقيسَة (‏2026-08-30)</b>: كانَت
    /// <c>UpgradePrompt.razor</c> تَحمِلُ سُلَّماً ثابِتاً
    /// (<c>"spark" =&gt; lite</c>). وبَعدَ رَفعِ المَجّانِيَّةِ إلى
    /// ‏40 تَحليلاً · 200 تَحسيناً · 40 مَتجَراً، صارَتِ اللافِتَةُ
    /// تَعرِضُ على مَن بَلَغَ حَدَّه: <b>«تَرقِيَة إلى Lite — ‏199
    /// ر.س / شهر»</b> مُقابِلَ <b>3 تَحاليل</b> وهُوَ يَملِك ‏40 —
    /// أَي أَن يَدفَعَ لِيَنزِل إلى ثُلثِ عُشرِ ما عِندَه. ويَبلُغُها
    /// أَنشَطُ المُستَخدِمينَ بِالنَقر: <c>/studio</c> و صَفحَةُ أَيِّ
    /// دِراسَة، بِأَيِّ <c>?upgrade=</c>.</para>
    ///
    /// <para><b>وحينَ لا توجَد دَرَجَةٌ أَوسَع</b> — وهي حالُ
    /// المَجّانِيَّةِ المَرفوعَةِ اليَوم — تُرَدُّ <c>null</c>،
    /// فَتَقولُ اللافِتَةُ «بَلَغتَ حَدَّك» <b>بِلا زِرِّ بَيع</b>.
    /// وذلك هُوَ الصِدق: لا شَيءَ يُباعُ لِمَن يَملِكُ السَقف.</para>
    /// </summary>
    public static TierLimits? NextAbove(string currentTier)
    {
        var current = For(currentTier);
        return All.Values
            .Where(t => !string.Equals(t.Tier, current.Tier, StringComparison.Ordinal))
            .Where(t => Exceeds(t, current))
            .OrderBy(t => t.MonthlyPriceSar)
            .FirstOrDefault();
    }
}

/// <summary>
/// <para><b>هَل تُمنَح هذِه الدَرَجَةُ ذاتِيّاً؟ — تَفويضٌ إلى
/// <see cref="ACommerce.Kit.Subscriptions.PlanPurchasePolicy"/>، لا
/// قَرارٌ جَديد.</b></para>
///
/// <para><b>العِلَّةُ المَقيسَة (‏2026-08-30)</b>:
/// <c>POST /studio/billing/select</c> كانَ يُنادي مُزَوِّدَ الدَفعِ
/// (وجَوابُه في المُحاكي «نَجَحَ» دائِماً) ثُمَّ يَكتُب
/// <c>u.Tier = tier</c> ويَحفَظ. فَأَيُّ مُستَخدِمِ استوديو يَرفَع
/// نَفسَه إلى <c>scale</c> (‏999 ريالاً) <b>بِنَقرَةٍ واحِدَةٍ وبِلا
/// دَفع</b>. وهذا بِحَرفِه العَطَبُ الَّذي وَثَّقَته ‏ADR-002 §١ في
/// <c>POST /{slug}/plans/{planId}/subscribe</c> — «يُحَمِّلُ الباقَةَ
/// <b>ويَتَجاهَل <c>Price</c></b>» — وعولِجَ هُناكَ يَومَ ‏2026-08-23
/// بِـ‏ADR-003. <b>وهذِه النُقطَةُ هي المَوضِعُ الوَحيدُ الَّذي لَم
/// يَبلُغه العِلاج.</b></para>
///
/// <para><b>ولا مَعجَمَ خَرقٍ جَديداً</b> (القاعِدَة ٨): نَفسُ
/// <c>PlanPurchasePolicy.PaidUnavailable</c> الَّذي تَقرَؤُه
/// <c>Plans.razor</c> ويُقاسُ في
/// <c>PlanMoneyPathCharacterizationTests</c>.</para>
/// </summary>
public static class StudioTierPurchase
{
    /// <summary>
    /// <para><b>أَيوجَد مَسارُ دَفعٍ <u>ذاتيٌّ</u> لِدَرَجَةِ
    /// الاستوديو؟ — لا، ويُقالُ لِماذا بِالقياسِ لا بِالرَأي.</b></para>
    ///
    /// <list type="number">
    ///   <item>مَسارُ Paddle/PayPal القائِمُ يَنتَهي إلى
    ///   <c>TenantPlan.ExpiresAt</c> بِسلاجِ مُستَأجِر
    ///   (<c>PayPalBillingService.Apply</c>) — و<c>StudioUser</c>
    ///   وَثيقَةٌ أُخرى في إيجارٍ آخَر <b>بِلا حَقلِ انتِهاءٍ
    ///   إطلاقاً</b>. فَرَبطُها يَعني <b>باعِثَ تَمديدٍ ثانِياً</b>،
    ///   وهُوَ ما تَمنَعُه ‏ADR-009 §٢-ب بِاسمِه.</item>
    ///
    ///   <item>إنشاءُ المُعامَلَةِ عِندَ Paddle مَحروسٌ بِـ
    ///   <c>PlatformAdminGuard</c> بِالتَصميم — لا نُقطَةَ ذاتِيَّةَ
    ///   الخِدمَةِ أَصلاً.</item>
    ///
    ///   <item>و<b>مُدَّةُ اشتِراكِ الدَرَجَة</b> غَيرُ مَوجودَةٍ في
    ///   أَيّ وَثيقَة — و<c>PeriodDays = 30</c> فَترَةُ حِصَّةٍ لا
    ///   فَترَةُ اشتِراك. فَاختِراعُها خَرقٌ لِلقاعِدَة ١٦.</item>
    /// </list>
    ///
    /// <para><b>ولِماذا ثابِتٌ لا مِفتاحُ تَهيئَة</b>: مِفتاحٌ يُقلَبُ
    /// إلى <c>true</c> لا يَفتَح شَيئاً — لا مَسارَ خَلفَه — فَيَصير
    /// <b>زِرّاً يَقول «قَريباً»</b> بِثَوبِ إعداد. يَتَبَدَّل هذا
    /// الثابِتُ يَومَ يوجَد المَسار، ومَعَه يُحمَرُّ اختِبارُه.</para>
    /// </summary>
    public const bool SelfServiceCheckoutExists = false;

    /// <summary>رَمزُ الخَرق، أَو <c>null</c> إن جازَ المَنحُ ذاتِيّاً.
    /// و<c>tier</c> خارِجَ الكاتالوج يُرَدُّ بِـ
    /// <c>PlanPurchasePolicy.PlanNotFound</c>.</summary>
    public static string? Refuse(string? tier)
        => ACommerce.Kit.Subscriptions.PlanPurchasePolicy.RefusePrice(
            tier is not null && TierCatalog.All.TryGetValue(tier, out var t)
                ? t.MonthlyPriceSar
                : (decimal?)null,
            SelfServiceCheckoutExists);

    /// <summary>أَتُرسَمُ لَها نَقرَةُ اختِيار؟ — <b>الشاشَةُ
    /// والنُقطَةُ يَقرَآنِ الدالَّةَ نَفسَها</b>، فَلا تَعرِض الشاشَةُ
    /// ما تَرُدُّه النُقطَة.</summary>
    public static bool IsSelfGrantable(string tier) => Refuse(tier) is null;
}

/// <summary>
/// <para><b>سَبَبُ دَعوَةِ التَرقِيَة — مَعجَمٌ مُغلَقٌ بِتَعريفٍ
/// واحِد.</b> أَربَعَةٌ لا خامِس، وهي بِعَينِها قيَمُ <c>?upgrade=</c>
/// في العُنوان.</para>
///
/// <para><b>ولِماذا صارَت ثَوابِتَ</b> (‏2026-08-30): كانَت مَكتوبَةً
/// <b>حَرفِيّاً في ثَمانِيَةِ مَواضِع</b> — أَربَعٍ تَكتُبُها في
/// العُنوان وثَلاثٍ تُطابِقُها في <c>UpgradePrompt.razor</c>. ومَعجَمٌ
/// مُغلَقٌ بِلا تَعريفٍ واحِدٍ يَنجَرِف: خَطَأُ إملاءٍ في طَرَفٍ يَجعَل
/// الرِسالَةَ <b>تَصمُت</b> — أَي رَفضاً واقِعاً وشاشَةً لا تَقول
/// شَيئاً، وهُوَ بِعَينِه «الرَفضُ المُبتلَع».</para>
///
/// <para><b>وانجِرافٌ وُجِدَ عِندَ العَدّ ويُقالُ ولا يُبتلَع</b>:
/// نُقطَةُ التَصديرِ كانَت تَرُدُّ بِـ<c>?upgrade=refine</c> —
/// فَتَقولُ الشاشَةُ «بَلَغتَ حَدَّ التَحسينات» لِمَن لَم يَبلُغه،
/// و<b>سَطرٌ يَكذِب أَسوَأُ مِن سَطرٍ غائِب</b>. صارَ لَها
/// <see cref="Export"/> بِنَصِّها.</para>
/// </summary>
public static class StudioUpgradeReason
{
    /// <summary>بَلَغَ حَدَّ التَحاليلِ الشَهريّ.</summary>
    public const string Analyses = "analyze";

    /// <summary>بَلَغَ حَدَّ التَحسينات.</summary>
    public const string Refines = "refine";

    /// <summary>بَلَغَ حَدَّ التَطبيقاتِ المَبنِيَّة.</summary>
    public const string Stores = "build";

    /// <summary>ميزَةُ التَصديرِ لَيسَت في باقَتِه — <b>حَجبُ ميزَةٍ
    /// لا خَرقُ حِصَّة</b>، ولِذلك رَمزٌ رابِعٌ لا إعادَةُ استِعمالِ
    /// ثالِث.</summary>
    public const string Export = "export";

    /// <summary>رُموزُ خَرقِ الحِصَّةِ وَحدَها — ما تُصدِرُه
    /// <see cref="StudioTierService.GateCheck"/>.</summary>
    public static readonly IReadOnlyList<string> QuotaCodes =
        new[] { Analyses, Refines, Stores };

    public static readonly IReadOnlyList<string> All =
        new[] { Analyses, Refines, Stores, Export };

    /// <summary>
    /// <para><b>الأَسبابُ المُتَقاعِدَة — لا تُرسَمُ لافِتَتُها</b> (‏2026-11-07، مُراجَعَةُ C1 · W13-1·F1 — ADR-049 §٧). لا بَوّابَةَ تَكتُبُها بَعدَ أَن خَرَجَ
    /// التَحليلُ مِن الرِحلَةِ (·٥) وصارَ تَصديرُ الدِراسَةِ القَديمَةِ بِلا شَرطِ باقَة (·٧)، فَلا تُبلَغُ إلّا بِرابِطٍ قَديمٍ أَو مَصنوع — وكانَت تَقولُ
    /// «بَلَغتَ حَدّ تَحاليل هذا الشَّهر» لِمَن لا تَحليلَ لَه، و«تَصديرُ الدِراسَةِ غَيرُ مَشمولٍ في باقَتِك» وهُوَ مَشمول.</para>
    /// <para><b>وتَبقى رُموزُها ونُصوصُها</b> يَتيمَةً مُثَبَّتَةً في <c>TierOrphanFieldsTests</c> حَتّى ADR التَسعير (W13-2) — يُعادُ فيه تَشكيلُ الدَرَجاتِ مَرَّةً واحِدَة.</para>
    /// </summary>
    public static readonly IReadOnlyList<string> Retired =
        new[] { Analyses, Refines, Export };

    /// <summary>أَتُرسَمُ لافِتَةٌ لِهذا السَبَب؟ — الغائِبُ والفارِغُ والمُتَقاعِدُ لا. والسُؤالُ الوَحيدُ الَّذي يَسأَلُه <c>UpgradePrompt</c> قَبلَ أَن يَرسُم.</summary>
    public static bool Drawn(string? reason)
        => !string.IsNullOrEmpty(reason) && !Retired.Contains(reason, StringComparer.Ordinal);
}

/// <summary>
/// <para><b>الخُطوَةُ التالِيَةُ بَعدَ الحَدّ — جُملَةٌ ثانِيَةٌ مُتاحَةٌ فِعلاً لا «تَرقِيَةٌ» لا تُباع</b> (‏2026-10-29، قَرارُ المالِك د15 (+د46) «ب»).
/// خُطوَتانِ لا ثالِثَة: <b>مَوعِدُ تَجَدُّدِ الحِصَّة</b> لِلتَحاليلِ والتَحسيناتِ الشَهرِيَّتَين (بِدايَةُ الفَترَةِ + <see cref="StudioTierService.PeriodDays"/>)،
/// و<b>قَناةُ التَواصُلِ لِرَفعِ الحَدّ</b> لِكُلِّ حَدٍّ — ولا تُرسَمُ ما دامَ بَريدُ التَواصُلِ نائِباً (الآلِيَّةُ نَفسُها في <c>PlatformPricing.razor</c>
/// و<c>PlatformContact.razor</c>: <see cref="LocaleCatalog.IsPlaceholder"/>) — فَلا بابَ ميِّت (القاعِدَة ١٢).</para>
/// <para><b>ومُستَهلِكاها</b>: لافِتَةُ الحَدِّ (<c>UpgradePrompt.razor</c>) ورَدُّ وَكيلِ الاستوديو عِندَ حَدِّ التَطبيقات (<c>AgentToolExecutor.CreateTenantAsync</c>)
/// — شَرطُ «البَريدُ مَملوء» واحِدٌ لَهُما، فَلا نُسخَتانِ تَنجَرِفان (القاعِدَة ٨).</para>
/// </summary>
public static class StudioLimitNextStep
{
    public const string RenewsOnKey = "upgrade.next.renews_on";
    public const string ContactKey = "upgrade.next.contact";
    public const string ContactEmailKey = "platform.doc.contact_email";

    /// <summary>مَتى تَتَجَدَّدُ الحِصَّة — <c>null</c> إن انقَضَت الفَترَةُ فِعلاً: الاستِعمالُ التالي يُجَدِّدُها (<see cref="StudioTierService.ApplyPeriodRollover"/>)،
    /// فَتاريخٌ في الماضي جُملَةٌ تَكذِب.</summary>
    public static DateTime? RenewsAt(DateTime periodStart, DateTime nowUtc)
        => StudioTierService.PeriodElapsed(periodStart, nowUtc) ? null : periodStart.AddDays(StudioTierService.PeriodDays);

    /// <summary>جُملَةُ التَواصُلِ لِرَفعِ الحَدّ بِنَصِّ <paramref name="text"/> — أَو <c>null</c> ما دامَ بَريدُ التَواصُلِ نائِباً.</summary>
    public static string? Contact(Func<string, string> text)
    {
        var email = text(ContactEmailKey);
        return LocaleCatalog.IsPlaceholder(email) ? null : string.Format(text(ContactKey), email);
    }
}

/// <summary>
/// خِدمَة الـ tier gates — تَفحَص الحُدود قَبل العَمَلِيّات وتَكتُب الـ
/// counters. كُلّ ٣٠ يَوم تُعاد الفَترَة تِلقائيّاً.
/// </summary>
public sealed class StudioTierService
{
    private readonly IDocumentStore _store;
    public StudioTierService(IDocumentStore store) => _store = store;

    public async Task<StudioUser?> GetUserAsync(Guid userId, CancellationToken ct = default)
    {
        await using var qs = _store.QuerySession(StudioAuth.Tenant);
        return await qs.LoadAsync<StudioUser>(userId, ct);
    }

    /// <summary>طول فَترَة الحِصَّة بِالأَيّام.</summary>
    public const int PeriodDays = 30;

    /// <summary><b>قاعِدَة انقِضاء الفَترَة، نَقِيَّة</b> — بِلا قاعِدَة
    /// بَيانات ولا ساعَة ضِمنِيَّة، لِتُختَبَر وَحدَها. الشَرط
    /// <c>&gt;=</c> لا <c>&gt;</c>: هو سُلوك اليَوم حَرفاً.</summary>
    public static bool PeriodElapsed(DateTime periodStart, DateTime nowUtc)
        => (nowUtc - periodStart).TotalDays >= PeriodDays;

    /// <summary>
    /// <para><b>يُطَبِّق دَوَران الفَترَة على نُسخَة في الذاكِرَة</b> —
    /// نَفس الحِساب الَّذي كانَ يُكتَب، بِلا كِتابَة. يُعيد
    /// <c>true</c> إن دارَت الفَترَة فِعلاً.</para>
    /// </summary>
    public static bool ApplyPeriodRollover(StudioUser user, DateTime nowUtc)
    {
        if (!PeriodElapsed(user.PeriodStart, nowUtc)) return false;
        user.PeriodStart  = nowUtc;
        user.AnalysesUsed = 0;
        user.RefinesUsed  = 0;
        return true;
    }

    /// <summary>
    /// <para><b>قِراءَة نَقِيَّة</b> — لا تَمَسّ قاعِدَة البَيانات
    /// بِكِتابَة. تُفتَح بِـ<c>QuerySession</c> فَلا تَملِك أَن تَكتُب
    /// أَصلاً (المَنع بُنيَويّ لا اتِّفاقيّ)، ويُطَبَّق دَوَران الفَترَة
    /// على النُسخَة المُعادَة وَحدَها — فَالمَعروض هو <b>الحالَة
    /// الفِعلِيَّة</b> كَما كانَ تَماماً.</para>
    ///
    /// <para><b>ولِماذا انفَصَلَت</b>: كانَت تُسَمّى
    /// <c>LoadWithLimitsAsync</c> وتَحوي <c>Store</c> و
    /// <c>SaveChangesAsync</c>. فَنِداءُ عَرضٍ في
    /// <c>StudioShell.razor</c> — وهو غِلاف كُلّ صَفَحات الاستوديو —
    /// كانَ يَكتُب في قاعِدَة البَيانات <b>عِندَ كُلّ رَسم</b>. اِسمٌ
    /// يَقول «حَمِّل» وفِعلٌ يَكتُب: أَسوَأ ما في العَطَب أَنّ
    /// المُنادي لا يُمكِنُه أَن يَعلَم.</para>
    /// </summary>
    public async Task<(StudioUser User, TierLimits Limits)> ReadWithLimitsAsync(
        Guid userId, CancellationToken ct = default)
    {
        await using var qs = _store.QuerySession(StudioAuth.Tenant);
        var user = await qs.LoadAsync<StudioUser>(userId, ct)
                   ?? throw new InvalidOperationException("user not found");
        // نُسخَة مُنفَصِلَة عَن أَيّ تَتَبُّع — التَعديل هُنا عَرضٌ لا حِفظ.
        ApplyPeriodRollover(user, DateTime.UtcNow);
        var limits = TierCatalog.For(StudioPlayEntitlement.EffectiveTier(user, DateTime.UtcNow));
        await using var gs = _store.QuerySession();
        var limit = await StudioTrialPolicy.EffectiveStoreLimitAsync(
            gs, user, limits.StoresMax, DateTime.UtcNow, ct);
        if (limit != limits.StoresMax) limits = limits with { StoresMax = limit };
        return (user, limits);
    }

    /// <summary>
    /// <para>نَتيجَةُ البَوّابَة. <b>و<see cref="BreachCode"/> رَمزٌ مِن
    /// <see cref="StudioUpgradeReason"/> لا جُملَةٌ عَرَبِيَّة</b>.</para>
    ///
    /// <para><b>ولِماذا تَبَدَّلَ الحَقل</b> (‏2026-08-30): كانَ
    /// <c>Reason</c> جُملَةً مَكتوبَةً في الكودِ ولَه <b>صِفرُ
    /// مُستَهلِك</b> — المُنادونَ الثَلاثَةُ يَقرَؤونَ <c>Allowed</c>
    /// وَحدَها ثُمَّ يُعيدونَ التَوجيهَ بِنَصٍّ <b>حَرفيٍّ</b>
    /// (<c>?upgrade=analyze</c>) تُطابِقُه <c>UpgradePrompt</c> بِنَصٍّ
    /// حَرفيٍّ آخَر. فَكانَ لَدَينا مَعجَمٌ مُغلَقٌ بِلا تَعريفٍ
    /// واحِد — يَنجَرِف بِخَطَأِ إملاءٍ فَتَصمُت الرِسالَة، وجُملَةٌ
    /// عَرَبِيَّةٌ في C# لا يَراها أَحَد.</para>
    /// </summary>
    public sealed record GateCheck(bool Allowed, int Used, int Limit, string? BreachCode, bool PaymentPending = false);

    public async Task<GateCheck> CheckAnalyzeAsync(Guid uid, CancellationToken ct = default)
    {
        var (u, l) = await ReadWithLimitsAsync(uid, ct);
        return u.AnalysesUsed >= l.AnalysesPerMonth
            ? new(false, u.AnalysesUsed, l.AnalysesPerMonth, StudioUpgradeReason.Analyses)
            : new(true,  u.AnalysesUsed, l.AnalysesPerMonth, null);
    }

    public async Task<GateCheck> CheckRefineAsync(Guid uid, CancellationToken ct = default)
    {
        var (u, l) = await ReadWithLimitsAsync(uid, ct);
        return u.RefinesUsed >= l.RefinesPerMonth
            ? new(false, u.RefinesUsed, l.RefinesPerMonth, StudioUpgradeReason.Refines)
            : new(true,  u.RefinesUsed, l.RefinesPerMonth, null);
    }

    public async Task<GateCheck> CheckBuildAsync(Guid uid, CancellationToken ct = default)
    {
        var (u, l) = await ReadWithLimitsAsync(uid, ct);
        await using var gs = _store.QuerySession();
        if (await StudioTrialPolicy.HasPendingPaymentAsync(gs, u, ct))
            return new(false, u.StoresBuilt, l.StoresMax, null, PaymentPending: true);
        return u.StoresBuilt >= l.StoresMax
            ? new(false, u.StoresBuilt, l.StoresMax, StudioUpgradeReason.Stores)
            : new(true,  u.StoresBuilt, l.StoresMax, null);
    }

    public async Task<bool> HasPendingPaymentAsync(Guid ownerId, CancellationToken ct = default)
    {
        await using var qs = _store.QuerySession(StudioAuth.Tenant);
        var user = await qs.LoadAsync<StudioUser>(ownerId, ct);
        if (user is null) return false;
        await using var gs = _store.QuerySession();
        return await StudioTrialPolicy.HasPendingPaymentAsync(gs, user, ct);
    }

    public async Task<GateCheck> CheckAgentMessageAsync(Guid uid, CancellationToken ct = default)
    {
        await using var qs = _store.QuerySession(StudioAuth.Tenant);
        var user = await qs.LoadAsync<StudioUser>(uid, ct);
        if (user is null) return new(true, 0, AgentBudgetCatalog.Spark.MessagesPerDay, null);
        AgentBudgetPolicy.ApplyWindowRollover(user, DateTime.UtcNow);
        var limits = AgentBudgetCatalog.For(StudioPlayEntitlement.EffectiveTier(user, DateTime.UtcNow));
        var refused = AgentBudgetPolicy.Refusal(user, limits, AgentBudgetMeter.Messages);
        return refused is null
            ? new(true,
                AgentBudgetPolicy.Used(user, AgentBudgetMeter.Messages, "day"),
                limits.MessagesPerDay, null)
            : new(false, refused.Used, refused.Limit, "agent_messages");
    }

    public async Task<AgentBudgetLimits> AgentLimitsAsync(Guid uid, CancellationToken ct = default)
    {
        await using var qs = _store.QuerySession(StudioAuth.Tenant);
        var user = await qs.LoadAsync<StudioUser>(uid, ct);
        return AgentBudgetCatalog.For(StudioPlayEntitlement.EffectiveTier(user, DateTime.UtcNow));
    }

    public Task<AgentBudgetReservation> ReserveAgentAsync(Guid uid, AgentBudgetMeter meter, CancellationToken ct = default)
        => ReserveAgentAsync(uid, [meter], ct);

    /// <summary>
    /// <para><b>حَجزٌ ذَرِّيّ لِرَسائِلِ/أَعمالِ/تَعديلاتِ الوَكيل</b> — القِراءَةُ
    /// وَدَورانُ النَوافِذِ وَفَحصُ الحُدودِ الثَلاثَةِ وَزِيادَةُ العَدّاداتِ في
    /// وَحدَةِ عَمَلٍ واحِدَة. وَإِن غابَت وَثيقَةُ <see cref="StudioUser"/>
    /// (مُستَدعٍ قَديمٌ بِلا حِساب) يُجابُ بِـ<c>Metered=false</c> بِلا كِتابَة.</para>
    /// </summary>
    public async Task<AgentBudgetReservation> ReserveAgentAsync(
        Guid uid, IReadOnlyList<AgentBudgetMeter> meters, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        AgentBudgetReservation? result = null;
        await ACommerce.Kit.Auth.Server.AccountWrites.UpdateAsync<StudioUser>(_store, StudioAuth.Tenant, uid, u =>
        {
            AgentBudgetPolicy.ApplyWindowRollover(u, now);
            var limits = AgentBudgetCatalog.For(StudioPlayEntitlement.EffectiveTier(u, now));
            var refused = AgentBudgetPolicy.TrySpend(u, limits, meters);
            if (refused is not null)
            {
                result = new AgentBudgetReservation(
                    false, true, limits, refused,
                    AgentBudgetPolicy.Used(u, refused.Meter, "day"),
                    AgentBudgetCatalog.LimitFor(limits, refused.Meter, "day"));
                return false;
            }
            var first = meters.Count > 0 ? meters[0] : AgentBudgetMeter.Messages;
            result = new AgentBudgetReservation(
                true, true, limits, null,
                AgentBudgetPolicy.Used(u, first, "day"),
                AgentBudgetCatalog.LimitFor(limits, first, "day"));
            return true;
        }, ct);

        if (result is not null) return result;
        var fallback = AgentBudgetCatalog.Spark;
        return new(true, false, fallback, null, 0, fallback.MessagesPerDay);
    }

    public Task RecordAnalysisAsync(Guid uid, CancellationToken ct = default)
        => Bump(uid, u => u.AnalysesUsed++, ct);

    public Task RecordRefineAsync(Guid uid, CancellationToken ct = default)
        => Bump(uid, u => u.RefinesUsed++, ct);

    /// <summary>جَوابُ وِلادَةِ مَتجَرٍ عَلى حِصَّةِ صاحِبِه — مُعجَمٌ مُغلَق: وُلِدَ وعُدَّ، أَو بَلَغَ السَقفَ فَلا كِتابَة، أَو سَبَقَه إلى المُعَرِّفِ كاتِبٌ فَلا كِتابَة.</summary>
    public enum StoreBirthOutcome { Born, QuotaReached, SlugTaken, WorkBudgetReached, PaymentPending }

    /// <summary>الجَوابُ وما رَآه سُؤالُ الحِصَّةِ في الحِفظِ نَفسِه (<see cref="GateCheck.Used"/> و<see cref="GateCheck.Limit"/>) — فَنَصُّ الحَدِّ يَقولُ ما قيسَ لا ما ظُنّ.</summary>
    public sealed record StoreBirth(StoreBirthOutcome Outcome, GateCheck Gate, AgentBudgetRefusal? Budget = null);

    /// <summary>
    /// <para><b>يُدرِجُ المَتجَرَ ويَعُدُّه عَلى صاحِبِه في حِفظٍ واحِد — بَعدَ أَن يُعيدَ سُؤالَ الحِصَّةِ عَلى القِراءَةِ نَفسِها</b> (‏2026-11-07، مُراجَعَةُ عَدَساتِ
    /// C1 · W13-1·SEC-C1-1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه؛ تَوصيفُه <c>e58732f</c>).</para>
    ///
    /// <para><b>العِلَّةُ المَقيسَة</b>: كانَ <c>RecordStoreBuiltAsync(uid)</c> حِفظاً ثانِياً بَعدَ حِفظِ المَتجَر، وبَينَهُما وبَينَ سُؤالِ <see cref="CheckBuildAsync"/>
    /// لا قُفل. فَسِتّونَ طَلَباً مُتَزامِناً بِمُعَرِّفاتٍ مُختَلِفَةٍ مِن صاحِبٍ عَدّادُه 0 كَتَبَت 60 مَتجَراً والعَدّادُ 14، و46 جَواباً 500
    /// (<c>ConcurrencyException</c> بَعدَ أَن كُتِبَ المَتجَر)؛ وصاحِبٌ عَدّادُه 39 أَرسَلَ سِتّاً فَصارَت مَتاجِرُه 45 عَلى سَقفِ 40. العَدّادُ يَتَخَلَّفُ عَن
    /// المَتاجِرِ فَلا سَقفَ لِلدَفَعات — وهي «الحَلقَةُ الآلِيَّةُ» الَّتي وُضِعَ السَقفُ لِيُغلِقَها.</para>
    ///
    /// <para><b>والآن وَحدَةُ عَمَلٍ واحِدَة</b>: جَلسَةٌ عَلى <see cref="StudioAuth.Tenant"/> تَقرَأُ <c>StudioUser</c> (بِتَزامُنٍ تَفاؤُلِيّ)، وتُديرُ الفَترَة، وتَسأَلُ
    /// السَقفَ، وتَزيدُ العَدّاد، وتُدرِجُ المَتجَرَ بِـ<paramref name="insertStore"/> — و<c>Tenant</c> وَحيدُ الإيجار (لا <c>tenant_id</c> في جَدوَلِه) فَيَركَبُ
    /// المُعامَلَةَ نَفسَها — ثُمَّ حِفظٌ واحِد. فَإمّا الكِتابَتانِ مَعاً وإمّا لا شَيء. وتَعارُضُ <c>StudioUser</c> يُعيدُ القِراءَةَ والسُؤال: كُلُّ تَعارُضٍ مِن
    /// وِلادَةٍ أُخرى رَفَعَ العَدّادَ واحِداً، فَبَعدَ <c>StoresMax</c> مِنها عَلى الأَكثَرِ يُجيبُ السُؤالُ «بَلَغَ السَقف» — والإعادَةُ مَحدودَةٌ بِذلك وبِمُحاوَلاتِ
    /// كاتِبٍ واحِدٍ (<see cref="ACommerce.Kit.Auth.Server.AccountWrites.Attempts"/>) لِلكُتّابِ الآخَرين (الدُخولُ واختِيارُ الباقَة)، ثُمَّ يَرمي كَما في كُلِّ كاتِب.
    /// والتَصادُمُ عَلى المُعَرِّف (<c>DocumentAlreadyExistsException</c>) لا يُكتَبُ مَعَه شَيءٌ ويُجابُ <see cref="StoreBirthOutcome.SlugTaken"/>.</para>
    ///
    /// <para><b>والعَدُّ ما زالَ كِتابَةً واحِدَة</b> (<see cref="CountStore"/> — ‏<c>AgentStoreLimitRefusalTests</c> يَعُدُّ كُتّابَ <c>StoresBuilt</c>).</para>
    /// </summary>
    public async Task<StoreBirth> RecordStoreBuiltAsync(Guid ownerId, Action<IDocumentSession> insertStore, CancellationToken ct = default, bool countAgentWork = false)
    {
        for (var conflicts = 0; ; conflicts++)
        {
            await using var s = _store.LightweightSession(StudioAuth.Tenant);
            var user = await s.LoadAsync<StudioUser>(ownerId, ct) ?? throw new InvalidOperationException("user not found");
            ApplyPeriodRollover(user, DateTime.UtcNow);
            AgentBudgetPolicy.ApplyWindowRollover(user, DateTime.UtcNow);
            await using var gs = _store.QuerySession();
            var limit = await StudioTrialPolicy.EffectiveStoreLimitAsync(gs, user, TierCatalog.For(StudioPlayEntitlement.EffectiveTier(user, DateTime.UtcNow)).StoresMax, DateTime.UtcNow, ct);
            if (await StudioTrialPolicy.HasPendingPaymentAsync(gs, user, ct))
                return new(StoreBirthOutcome.PaymentPending, new(false, user.StoresBuilt, limit, null, PaymentPending: true));
            if (user.StoresBuilt >= limit)
                return new(StoreBirthOutcome.QuotaReached, new(false, user.StoresBuilt, limit, StudioUpgradeReason.Stores));

            if (countAgentWork)
            {
                var refused = AgentBudgetPolicy.TrySpend(user, AgentBudgetCatalog.For(StudioPlayEntitlement.EffectiveTier(user, DateTime.UtcNow)), [AgentBudgetMeter.Works]);
                if (refused is not null)
                    return new(StoreBirthOutcome.WorkBudgetReached, new(false, 0, 0, null), refused);
            }

            CountStore(user);
            s.Store(user);
            insertStore(s);
            try
            {
                await s.SaveChangesAsync(ct);
                return new(StoreBirthOutcome.Born, new(true, user.StoresBuilt, limit, null));
            }
            // ‏Marten يَجمَعُ خَرقَي الحِفظِ الواحِدِ في `AggregateException` — نَقرَتانِ بِمُعَرِّفٍ واحِدٍ تَخسَرُ ثانِيَتُهُما الإصدارَ والمُعَرِّفَ مَعاً: فَيُعادُ
            // أَوَّلاً (قِراءَةٌ جَديدَةٌ لا تَتَعارَض)، ثُمَّ يُجابُ التَصادُمُ وَحدَه بِلا عَدّ.
            catch (Exception ex) when (Holds<JasperFx.ConcurrencyException>(ex) && conflicts < limit + ACommerce.Kit.Auth.Server.AccountWrites.Attempts) { }
            catch (Exception ex) when (Holds<JasperFx.DocumentAlreadyExistsException>(ex))
            {
                return new(StoreBirthOutcome.SlugTaken, new(true, user.StoresBuilt - 1, limit, null));
            }
        }
    }

    private static bool Holds<T>(Exception ex) where T : Exception
        => ex is T || (ex is AggregateException all && all.Flatten().InnerExceptions.Any(e => e is T));

    public async Task PrepareTrialTenantAsync(Guid ownerId, Tenant tenant, CancellationToken ct = default)
    {
        tenant.Roles = Services.TenantConfig.TenantAdminRolePolicy.Include(tenant.Roles);
        if (Services.TenantConfig.TenantAdminRolePolicy.NonAdminCount(tenant.Roles) <= StudioTrialPolicy.MaxRoles) return;
        await using var s = _store.LightweightSession(StudioAuth.Tenant);
        var user = await s.LoadAsync<StudioUser>(ownerId, ct);
        var now = DateTime.UtcNow;
        if (StudioPlayEntitlement.HasActivePlay(user, now)) return;
        if (!StudioTrialPolicy.InTrial(user, now)) return;
        if (!string.IsNullOrWhiteSpace(user!.TrialTenantSlug))
        {
            var plan = await s.LoadAsync<TenantPlan>(user.TrialTenantSlug, ct);
            if (StudioTrialPolicy.PlanReplacesTrial(user, plan, now)) return;
        }
        tenant.Roles = Services.TenantConfig.TenantAdminRolePolicy.Include(tenant.Roles, StudioTrialPolicy.MaxRoles);
    }

    public async Task<bool> IsCreationBlockedAsync(Guid ownerId, CancellationToken ct = default)
    {
        var (_, limits) = await ReadWithLimitsAsync(ownerId, ct);
        return limits.StoresMax <= 0;
    }

    public async Task EnsureTrialPlanAsync(Guid ownerId, string slug, CancellationToken ct = default)
    {
        await using var s = _store.LightweightSession(StudioAuth.Tenant);
        var user = await s.LoadAsync<StudioUser>(ownerId, ct);
        if (!StudioTrialPolicy.HasTrial(user) || !StudioTrialPolicy.InTrial(user, DateTime.UtcNow)) return;
        var tenant = await s.LoadAsync<Tenant>(slug, ct);
        if (tenant is null || tenant.OwnerUserId != ownerId) return;

        var existing = await s.LoadAsync<TenantPlan>(slug, ct);
        if (existing is not null)
        {
            if (existing.Status == PlatformPlanStatuses.Stopped
                || StudioTrialPolicy.PlanReplacesTrial(user, existing, DateTime.UtcNow)) return;
            if (string.IsNullOrEmpty(user.TrialTenantSlug))
            {
                user.TrialTenantSlug = slug;
                s.Store(user);
                try { await s.SaveChangesAsync(ct); }
                catch (Exception ex) when (Holds<JasperFx.ConcurrencyException>(ex)) { }
            }
            return;
        }

        // الفَترَةُ تَشمَلُ كُلَّ تَطبيقٍ يَفتَحُه صاحِبُها خِلالَها — الأَوَّلُ يُثبِّتُ التَجرِبَة،
        // والثاني يَأخُذُ خُطَّةَ الفَترَةِ نَفسَها ما دامَت لَم تَنقَضِ ولَم تُستَبدَل بِخُطَّةٍ مَدفوعَة.
        if (!string.IsNullOrWhiteSpace(user!.TrialTenantSlug)
            && !string.Equals(user.TrialTenantSlug, slug, StringComparison.Ordinal))
        {
            var anchor = await s.LoadAsync<TenantPlan>(user.TrialTenantSlug, ct);
            if (anchor is not null
                && (anchor.Status == PlatformPlanStatuses.Stopped
                    || StudioTrialPolicy.PlanReplacesTrial(user, anchor, DateTime.UtcNow))) return;
        }

        var plan = StudioTrialPolicy.TrialPlanFor(slug, user, DateTime.UtcNow);
        if (!TenantPlanPolicy.IsValid(plan)) return;
        s.Store(plan);
        if (string.IsNullOrEmpty(user.TrialTenantSlug)) user.TrialTenantSlug = slug;
        s.Store(user);
        try { await s.SaveChangesAsync(ct); }
        catch (Exception ex) when (Holds<JasperFx.ConcurrencyException>(ex)
            || Holds<JasperFx.DocumentAlreadyExistsException>(ex)) { }
    }

    /// <summary>كِتابَةُ العَدّادِ الوَحيدَة.</summary>
    private static readonly Action<StudioUser> CountStore = u => u.StoresBuilt++;

    // ═══ قياسُ استِهلاكِ نَماذِجِ اللُغَة ═════════════════════════════
    //
    // **ولِماذا هُنا لا في خِدمَةٍ جَديدَة** (القاعِدَة ٨: لا أُنبوبَ
    // رابِع): هذِه هي الخِدمَةُ الَّتي تَعرِفُ إيجارَ الاستوديو
    // وتَملِكُ عَدّاداتِ `StudioUser`، والسُؤالُ الَّذي يُجابُ بِهذا
    // السَطرِ («كَم أَنفَقَ هذا المُستَخدِم؟») هو سُؤالُ العَدّادِ
    // نَفسِه بِوَحدَةٍ أَدَقّ. خِدمَةٌ ثانِيَةٌ تَفتَحُ جَلسَةً ثانِيَةً
    // على نَفسِ الإيجارِ لِنَفسِ السُؤالِ تَجريدٌ بِلا مُستَهلِكٍ
    // يُميِّزُه.

    /// <summary>
    /// <para><b>يَكتُبُ سَطرَ نِداءٍ واحِد — والفَشَلُ في الكِتابَةِ لا
    /// يَكسِرُ المَسار.</b></para>
    ///
    /// <para><b>ولِماذا يُبتلَعُ الاستِثناءُ هُنا وحدَه</b>: القياسُ
    /// <b>مُراقِبٌ لا حارِس</b>. البَوّابَةُ (<see cref="CheckAnalyzeAsync"/>)
    /// تَرفَعُ ما يَقَعُ لِأَنّ عُبورَها بِلا عَدٍّ ثُغرَة؛ وهذا
    /// السَطرُ يَصِفُ نِداءً <b>وَقَعَ فِعلاً</b> — فَتَعَذُّرُ وَصفِه
    /// يَنقُصُ تَقريراً، ورَفعُه يَقتُلُ تَحليلاً اكتَمَل. ومُستَخدِمٌ
    /// يَخسَرُ دِراسَتَه لِأَنّ صَفَّ قياسٍ لَم يُكتَب عَطَبٌ أَسوَأُ
    /// مِنَ العَطَبِ الَّذي جاءَ القياسُ يَكشِفُه.</para>
    ///
    /// <para><b>ولا يَصمُتُ</b>: يُطبَعُ التَحذيرُ بِنَفسِ صيغَةِ
    /// <c>TenantThemeService</c>/<c>TenantProviderService</c> — ابتِلاعٌ
    /// مَسموعٌ لا ابتِلاعٌ صامِت.</para>
    /// </summary>
    public async Task RecordModelCallAsync(
        Metering.ModelCallRecord line, CancellationToken ct = default)
    {
        try
        {
            await using var s = _store.LightweightSession(StudioAuth.Tenant);
            s.Store(line);
            await s.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"[metering] تَعَذَّرَ تَسجيلُ سَطرِ استِهلاكِ نَموذَجِ لُغَة "
              + $"(‏{line.Provider}/{line.Model}/{line.Operation}): {ex.Message}");
        }
    }

    /// <summary>
    /// <para><b>القِراءَةُ التَجميعِيَّة</b> — نَقِيَّةُ الأَثَر:
    /// <c>QuerySession</c> فَلا تَملِكُ أَن تَكتُبَ أَصلاً (‏نَفسُ
    /// حُجَّةِ <see cref="ReadWithLimitsAsync"/>).</para>
    ///
    /// <para><paramref name="userId"/> <c>null</c> = كُلُّ
    /// المُستَخدِمين — أَي فاتورَةُ المالِكِ الكامِلَةُ مِن
    /// <paramref name="sinceUtc"/>.</para>
    ///
    /// <para><b>و<paramref name="sinceUtc"/> يُطَبَّعُ بِنَفسِ وَحدَةِ
    /// الكِتابَة</b> (<see cref="Metering.ModelCallRecord.Instant"/>):
    /// عَمودُ <c>AtUtc</c> عِندَ Postgres هو
    /// <c>timestamp without time zone</c>، وNpgsql يَرفُضُ وَسيطاً
    /// بِـ<c>Kind=Utc</c> عَلَيه بِـ<c>ArgumentException</c> — أَي أَنّ
    /// هذِه الدالَّةَ كانَت تَرمي لِكُلِّ مُستَدعٍ طَبيعيّ (‏والاسمُ
    /// <c>sinceUtc</c> يَدعو إلى ذلكَ بِعَينِه) بَينَما الكِتابَةُ
    /// تَعمَل. مُبرهَنٌ حَيّاً في
    /// <c>LiveModelUsageMeteringProofTests</c>.</para>
    /// </summary>
    public async Task<Metering.ModelCallTotals> ReadModelUsageAsync(
        Guid? userId, DateTime sinceUtc, CancellationToken ct = default)
    {
        var since = Metering.ModelCallRecord.Instant(sinceUtc);
        await using var qs = _store.QuerySession(StudioAuth.Tenant);
        IQueryable<Metering.ModelCallRecord> q = qs.Query<Metering.ModelCallRecord>()
            .Where(r => r.AtUtc >= since);
        if (userId is Guid u) q = q.Where(r => r.UserId == u);
        return Metering.ModelCallTotals.Of(await q.ToListAsync(ct));
    }

    /// <summary>
    /// <para><b>الكِتابَة الصَريحَة</b> — ونُقطَة المَعنى الَّتي تَقَع
    /// عِندَها: استِهلاك الحِصَّة فِعلاً. هُنا وَحدَه يُثَبَّت دَوَران
    /// الفَترَة في قاعِدَة البَيانات، لا عِندَ كُلّ رَسم.</para>
    ///
    /// <para>والتَرتيب مَقصود: يَدور أَوَّلاً ثُمَّ يَزيد — وإلّا
    /// زادَ عَدّاداً مِن فَترَةٍ مُنقَضِيَة. والدَوَران والزِيادَة في
    /// <b>حِفظٍ واحِد</b>، فَلا تَقَع إحداهُما دونَ الأُخرى.</para>
    /// </summary>
    /// <remarks>‏(‏2026-10-30، الموجَة ١٢ F1 البَند ١٠ — G-docs-2؛ تَوصيفُه <c>96fcaf2</c>) <b>بِالكِتابَةِ الواحِدَةِ الَّتي تُعادُ مَرَّة</b>
    /// (<c>AccountWrites.UpdateAsync</c>، القاعِدَة ٨): <c>StudioUser</c> بِتَزامُنٍ تَفاؤُلِيٍّ مُنذُ <c>8e02e67</c>، وكانَ هذا الحِفظُ تَحميلاً وحِفظاً بِلا إعادَة —
    /// فَكاتِبٌ مُوازٍ (دُخولُ جِهازٍ ثانٍ يَكتُبُ <c>LastLoginAt</c>، أَو اختِيارُ الباقَة، أَو تَبويبٌ ثانٍ، أَو «اخرج من كل الأجهزة») يُرَدُّ حِفظُه بِـ<c>ConcurrencyException</c>
    /// فَيَصيرُ التَحليلُ والاستِئنافُ ‏500 والفِكرَةُ «قيدَ التَحليل» حَتّى <c>StaleAfter</c>، والبِناءُ مَتجَراً بِلا عَدّ. والآن يُعادُ التَغييرُ نَفسُه — الدَوَرانُ
    /// والزِيادَة — مَرَّةً عَلى قِراءَةٍ جَديدَة، فَيَبقى ما كَتَبَه الآخَرُ وتُعَدُّ الزِيادَةُ مَرَّةً واحِدَة؛ وتَعارُضانِ مُتَتالِيانِ يَرمِيانِ كَما في كُلِّ كاتِب.</remarks>
    private async Task Bump(Guid uid, Action<StudioUser> mutate, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await ACommerce.Kit.Auth.Server.AccountWrites.UpdateAsync<StudioUser>(_store, StudioAuth.Tenant, uid, u =>
        {
            ApplyPeriodRollover(u, now);
            mutate(u);
            return true;
        }, ct);
    }
}
