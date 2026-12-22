using System.Text.Json;
using System.Text.Json.Serialization;

namespace ACommerce.Kit.Subscriptions;

// ═══ باقَةُ المُستَأجِر نَفسِه — اشتِراكُ المَتجَرِ في **وَسايِل** ══════
//
// **ولا يُخلَط بِـ`TenantPlanDefinition`/`TenantPlanSet`/`TenantPlanService`**
// في نَفس المِلَفّ المُجاوِر: تِلكَ **باقاتٌ يُؤَلِّفُها المُستَأجِرُ
// لِمُستَخدِمي مَتجَرِه** ويَراها الزائِر على `/{slug}/plans`. وهذِه
// **عَلاقَةُ المَتجَرِ بِالمَنَصَّة**: مَن يَدفَع لِوَسايِل، ومَتى
// يَنتَهي، وماذا يَحدُث بَعدَ الانتِهاء. الطَرَفانِ لا يَلتَقِيان.
//
// **وقَرارُ المالِك الَّذي كَتَبَ هذا المِلَفّ (‏2026-08-23)، حَرفيّاً**:
// «لا تَسمَح لِلتاجِر بِاستِلام حَوالات» و«إمّا بَيعٌ بِلا رُسوم أَو
// تَكامُلُ بَوّابَةِ دَفعٍ خاصَّةٍ بِه لاحِقاً» و«يُمكِنُني البَدءُ
// بِقَبول المَدفوعات كَحَوالاتٍ بَنكِيَّة» — إلى **وَسايِل**. فَالإيرادُ
// يَنتَقِل مِن مُستَوى مُستَخدِمِ المَتجَر إلى مُستَوى المُستَأجِر،
// وتَعليماتُ التَحويلِ تَخُصُّ حِسابَ وَسايِل لا حِسابَ التاجِر.

/// <summary>حالَةُ الباقَة **كَما يَضبُطُها مُشرِفُ المَنَصَّة** — مَعجَمٌ
/// مُغلَقٌ بِقيمَتَين. وهي غَيرُ <see cref="TenantPlanState"/> المُشتَقَّةِ
/// مِن الوَقت: هذِه نِيَّةٌ مُخَزَّنَة، وتِلكَ واقِعٌ يُحسَب.</summary>
public static class PlatformPlanStatuses
{
    /// <summary>الباقَةُ سارِيَة — والانتِهاءُ يُحسَب مِن التَواريخ.</summary>
    public const string Active = "active";

    /// <summary>أَوقَفَها المُشرِفُ يَدَوِيّاً قَبلَ انتِهائِها.</summary>
    public const string Stopped = "stopped";

    public static readonly IReadOnlyList<string> All = new[] { Active, Stopped };

    public static bool Contains(string? status)
        => status is not null && All.Contains(status, StringComparer.Ordinal);
}

/// <summary>
/// <para><b>الحالَةُ المُشتَقَّةُ مِن الوَقت — لا تُخَزَّن أَبَداً.</b></para>
///
/// <para><b>ولِماذا مُشتَقَّةٌ لا مَحفوظَة</b>: حالَةٌ مَحفوظَةٌ تَحتاج
/// مَن يُقَلِّبُها عِندَ انتِهاء المُدَّة — أَي وَظيفَةً دَورِيَّة، وهي
/// الآلَةُ الَّتي إن تَوَقَّفَت بَقِيَ مَتجَرٌ مُنتَهٍ يَكتُب شَهراً بِلا
/// أَن يَشتَكِيَ شَيء. والاشتِقاقُ مِن <c>ExpiresAt</c> لا يَحتاج
/// آلَةً: كُلُّ طَلَبٍ يَحسُبُها مِن جَديد.</para>
/// </summary>
public enum TenantPlanState
{
    /// <summary><b>لا وَثيقَةَ باقَةٍ لِهذا المُستَأجِر</b> — وهي حالَةُ
    /// كُلّ مَتجَرٍ قائِمٍ اليَوم. <b>التَكافُؤُ الصِفريّ هو العَقد</b>:
    /// يَكتُب ويُعرَض كَما كانَ بِالضَبط، ولا يَمُرّ بِسَطر قَرارٍ
    /// واحِدٍ إضافيّ.</summary>
    None,

    /// <summary>سارِيَة — كُلُّ شَيءٍ مَفتوح.</summary>
    Active,

    /// <summary>انتَهَت، ونَحنُ داخِلَ مُهلَة السَماح: <b>قِراءَةٌ نَعَم،
    /// كِتابَةٌ لا</b>.</summary>
    Grace,

    /// <summary>انقَضَت المُهلَة (أَو أَوقَفَها المُشرِف): المَتجَرُ
    /// <b>يُخفى</b> — والواجِهَةُ تَرُدّ صَفحَةَ «مُعَلَّق».
    /// <b>ولا يُحذَف شَيء.</b></summary>
    Suspended
}

/// <summary>
/// <para><b>وَثيقَةُ باقَةِ المُستَأجِر</b> — على مُستَوى المَنَصَّة
/// (‏<c>SingleTenanted</c> كَوَثيقَة <c>Tenant</c> ولِنَفس السَبَب:
/// تُقرَأ <b>قَبلَ</b> أَن يُعرَف مُستَأجِر الطَلَب). ومُعَرِّفُها سلاجُ
/// المُستَأجِر، فَلا فَهرَسَةَ ثانِيَة ولا احتِمالُ وَثيقَتَين
/// لِمَتجَرٍ واحِد.</para>
/// </summary>
public sealed class TenantPlan
{
    /// <summary>سلاجُ المُستَأجِر — المِفتاحُ الأَوَّليّ.</summary>
    public string Id { get; set; } = "";

    /// <summary>سلاجُ الباقَة مِن كاتالوج المَنَصَّة
    /// (<see cref="PlatformPlanCatalog"/>).</summary>
    public string PlanId { get; set; } = "";

    /// <summary>مِن <see cref="PlatformPlanStatuses.All"/> حَصراً.</summary>
    public string Status { get; set; } = PlatformPlanStatuses.Active;

    public DateTime StartsAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    /// <summary>أَيّامُ السَماح بَعدَ <see cref="ExpiresAt"/>. قيمَةُ
    /// بَياناتٍ يُغَيِّرُها المُشرِف، وافتِراضُها مِن الكاتالوج لا مِن
    /// الكود.</summary>
    public int GraceDays { get; set; } = PlatformPlanCatalog.DefaultGraceDays;

    /// <summary><b>السِعرُ حَقلٌ يَملَؤُه المُشرِف</b> — لا رَقمَ سِعرٍ
    /// مَكتوبٌ في الكود ولا في الكاتالوج (القاعِدَة ١٦). صِفرٌ يَعني
    /// «لَم يُسَجَّل بَعد»، ولا يُغَيِّر شَيئاً في القَرار.</summary>
    public decimal Price { get; set; }

    /// <summary>مَن ضَبَطَها ومَتى — لِلتَدقيق لا لِلقَرار.</summary>
    public string SetBy { get; set; } = "";
    public DateTime SetAt { get; set; } = DateTime.UtcNow;

    /// <summary>مَفاتيحُ تَنبيهاتِ الانتِهاءِ الَّتي أُرسِلَت — مِفتاحٌ لِكُلِّ
    /// <see cref="ExpiresAt"/> فَلا تَتَكَرَّرُ الرِسالَةُ عَن نَفسِ الفَترَة.</summary>
    public List<string> ReminderKeys { get; set; } = new();

    // ═══ PayPal — ثَلاثَةُ حُقولٍ، ولا واحِدٌ مِنها يَدخُل القَرار ═════
    //
    // **والتَكافُؤُ الصِفريُّ يَبقى كَما هُوَ**: كُلُّها `null`
    // افتِراضاً، و<see cref="TenantPlanPolicy.Derive"/> لا تَقرَأ
    // مِنها حَرفاً. فَالحالَةُ ما زالَت مُشتَقَّةً مِن
    // `Status` والتَواريخِ وَحدَها — وPayPal **يُحَرِّكُ تاريخاً**،
    // ولا يُضيف مَصدَرَ حَقيقَةٍ ثانِياً.

    /// <summary>مُعَرِّفُ الاشتِراكِ في PayPal — يُملَأُ مِن أَوَّلِ
    /// رِسالَةٍ مُوَثَّقَة، ولِلتَدقيقِ ولِإلغاءٍ يَدَوِيٍّ مِن
    /// اللَوحَة.
    /// <para><b>‏(‏2026-11-05، الموجَة ١٢ G4 · E-1) والرِسالَةُ المُوَثَّقَةُ وَحدَها تَكتُبُه</b>: كانَ إنشاءُ رابِطِ مُوافَقَةٍ يَكتُبُ فَوقَه
    /// اشتِراكاً لَم يُوافَق عَلَيه بَعد، فَيَضيعُ المَرجِعُ الوَحيدُ لِاشتِراكٍ يَخصِم. ومَعَ <see cref="RenewalCancelledAt"/> الفارِغِ هُوَ
    /// «اشتِراكٌ قائِم» (<see cref="TenantPlanPolicy.HoldsLiveSubscription"/>) يُمسِكُ تَغييرَ التَرتيبِ ويَرُدُّ رَسائِلَ غَيرِه.</para></summary>
    public string? PayPalSubscriptionId { get; set; }

    /// <summary>رابِطُ المُوافَقَةِ كَما أَعادَتهُ PayPal عِندَ
    /// الإنشاء — يَنسَخُه المُشرِفُ ويُرسِلُه، ويَراهُ رائِدُ
    /// الأَعمالِ في الاستوديو. <b>يُخَزَّن لِأَنّ الطَرَفَينِ
    /// يَحتاجانِه</b>، ولَو بَقِيَ في صَفحَةِ نَتيجَةٍ واحِدَةٍ
    /// لَضاعَ بِتَحديثِ الصَفحَة.</summary>
    public string? PayPalApproveUrl { get; set; }

    /// <summary>
    /// <para><b>خُطَّةُ PayPal الَّتي صُنِعَ مِنها <see cref="PayPalApproveUrl"/></b> (‏2026-11-05، الموجَة ١٢ G4 · E-6) — يَكتُبُه
    /// <c>SaveApproveLink</c> بِما حَلَّه <see cref="PlatformPlanPayPalBinding.Resolve"/> لَحظَتَها. والرِباطُ مِفتاحُه سلاجُ الباقَة، فَخُطَّةٌ
    /// تُنشَأُ مِن صَفحَةِ أَيِّ مَتجَرٍ تُعيدُ تَسعيرَ كُلِّ مَتجَرٍ عَلى الباقَة: الرابِطُ يُحمَلُ ما دامَ هذا المُعَرِّفُ هُوَ ما يُحَلُّ اليَوم، ويُسقَطُ
    /// عِندَ إنشاءِ خُطَّةٍ غَيرِه. و<c>null</c> لِرابِطٍ كُتِبَ قَبلَه.</para>
    /// </summary>
    public string? PayPalApprovePlanId { get; set; }

    /// <summary>
    /// <para>مَتى وَصَلَت رِسالَةُ إلغاءٍ أَو تَعليقٍ مِن PayPal.</para>
    ///
    /// <para><b>ولا تُطفِئ مَتجَراً</b>: الحالَةُ تَبقى مُشتَقَّةً مِن
    /// الوَقت، فَمَن دَفَعَ مُدَّتَه يَأخُذُها كامِلَةً ثُمَّ يَنتَهي
    /// كَأَيّ مُنتَهٍ. وهذا الحَقلُ <b>عَلامَةُ عَرضٍ وتَدقيق</b> —
    /// «لَن يُجَدَّد تِلقائِيّاً» — لا مِفتاحُ إغلاق. وإطفاءُ مَتجَرٍ
    /// دَفَعَ ثَمَنَ شَهرِه لِأَنَّه أَلغى التَجديدَ في يَومِه الثاني
    /// مُصادَرَةٌ لا سِياسَة.</para>
    ///
    /// <para><b>‏(‏2026-11-05، مُراجَعَةُ G4 الجَولَة ٢ · G4R2-1) ومَعَ مُعَرِّفٍ مَحفوظٍ هِيَ إلغاءُ PayPal لَه</b> — يَقرَؤُها
    /// <see cref="TenantPlanPolicy.HoldsLiveSubscription"/> — فَلا يَمحوها إلّا اشتِراكٌ يُجَدِّد (<c>PayPalBillingPolicy.RenewsSubscription</c>): مالٌ مِن طَلَبٍ
    /// مَرَّةً أَو مِن Paddle أَو دَفعَةٌ مُتَأَخِّرَةٌ لِلمُلغى لا يُعيدُ تَجديداً تِلقائِيّاً.</para>
    /// </summary>
    public DateTime? RenewalCancelledAt { get; set; }

    /// <summary>
    /// <para><b>مَتى عَلَّقَت PayPal الاشتِراكَ المَحفوظ — ولِماذا تَوَقَّفَ التَجديدُ إن كانَ تَعليقاً لا إلغاءً</b> (‏2026-11-05، مُراجَعَةُ G4 الجَولَة ١ · G4R1-2).
    /// يَكتُبُه <c>BILLING.SUBSCRIPTION.SUSPENDED</c> مَعَ <see cref="RenewalCancelledAt"/> ما دامَ الاشتِراكُ قائِماً، ويَمحوهُ الإلغاءُ والتَمديد.
    /// <b>‏(‏2026-11-05، G4R2-1) والتَمديدُ تَمديدُ اشتِراكٍ يُجَدِّد</b> (<c>PayPalBillingPolicy.RenewsSubscription</c>) لا طَلَبُ دَفعٍ ولا مُعامَلَةُ Paddle،
    /// والإلغاءُ إلغاءُ PayPal لا Paddle.</para>
    ///
    /// <para><b>ولِماذا حَقلٌ</b>: المُعَلَّقُ يُعيدُه التاجِرُ مِن لَوحَةِ PayPal فَيُخصَمُ المُتَأَخِّرُ بِسِعرِ خُطَّتِه (<c>auto_bill_outstanding</c>)، فَهُوَ
    /// <b>قائِمٌ</b> يُمسِكُ التَرتيبَ (<see cref="TenantPlanPolicy.HoldsLiveSubscription"/>) — وكانَ يُكتَبُ كَالإلغاءِ فَيَنفَكُّ الإمساك. و<c>null</c> لِما سِواه.</para>
    /// </summary>
    public DateTime? PayPalSuspendedAt { get; set; }
}

// ═══ مَرَّة-واحِدَة لِرِسائِل PayPal ═════════════════════════════════

/// <summary>
/// <para><b>سِجِلُّ الأَحداثِ المُطَبَّقَة</b> — مُعَرِّفُه
/// <c>event_id</c> مِن PayPal. والتَفَرُّدُ مِن <b>مِفتاحِ الوَثيقَةِ
/// نَفسِه</b> لا مِن فَحصِ وُجودٍ في التَطبيق: إدراجٌ ثانٍ يَرتَدُّ مِن
/// Postgres. نَفسُ حُجَّةِ <c>ApiIdempotencyRecord</c> حَرفاً.</para>
///
/// <para><b>وهُوَ يُدرَج في نَفسِ جَلسَةِ التَمديدِ ونَفسِ
/// الإيداع</b> — أَي <b>مُعامَلَةٌ واحِدَة</b>. وهذا هُوَ الشَكلُ
/// الَّذي وَصَفَته وَثيقَةُ سَطحِ الـAPI وتَعَذَّرَ عَلَيها هُناك
/// (‏<c>DealsService</c> تَفتَح جَلسَتَها بِنَفسِها فَلَزِمَت
/// مُعامَلَتان). وهُنا لا مانِع: القَرارُ دالَّةٌ نَقِيَّةٌ والأَثَرُ
/// خِدمَةٌ تَأخُذ الجَلسَة — <b>فَإمّا يُمَدَّدُ ويُسَجَّلُ المِفتاحُ
/// مَعاً، أَو لا يَقَعُ شَيء</b>، ولا نافِذَةَ <c>in_progress</c>
/// أَصلاً.</para>
///
/// <para><b>و<c>SingleTenanted</c></b> كَـ<see cref="TenantPlan"/>
/// ولِنَفس السَبَب: يُقرَأُ ويُكتَب في نُقطَةٍ **بِلا مُستَأجِرٍ
/// مَحلول** (‏`api` مَحجوزَةٌ في وَسيطِ المُستَأجِر).</para>
/// </summary>
public sealed class PayPalWebhookRecord
{
    /// <summary><c>event_id</c> — المِفتاحُ الأَوَّليّ.</summary>
    public string Id { get; set; } = "";

    public string EventType { get; set; } = "";

    /// <summary>سلاجُ المُستَأجِرِ مِن <c>custom_id</c>.</summary>
    public string TenantSlug { get; set; } = "";

    /// <summary>ما فُعِل — اسمُ عُضوِ
    /// <c>PayPalBillingAction</c>. نَصٌّ لا تَعداد: الوَثيقَةُ تَعيش
    /// أَطوَلَ مِن أَسماءِ أَعضاءِ تَعدادٍ في كود.</summary>
    public string Action { get; set; } = "";

    /// <summary>تاريخُ الانتِهاءِ بَعدَ التَطبيق — فَيُقرَأُ مِن
    /// السِجِلِّ ماذا فَعَلَت الرِسالَةُ فِعلاً، لا ماذا كانَ
    /// يُفتَرَض.</summary>
    public DateTime AppliedExpiresAt { get; set; }

    public DateTime At { get; set; } = DateTime.UtcNow;
}

/// <summary>خَرقٌ واحِدٌ في ضَبط باقَةِ مُستَأجِر. نَفسُ شَكل
/// <c>PlanDefinitionViolation</c> — القالِبُ المَرجِعيّ (القاعِدَة ٤).</summary>
public sealed record TenantPlanViolation(string Code, string MessageAr);

/// <summary>
/// <para><b>قَرارُ باقَةِ المُستَأجِر — دَوالُّ نَقِيَّة.</b> لا Marten،
/// ولا HTTP، ولا <c>DateTime.UtcNow</c>: الوَقتُ يُمَرَّر. فَتُنادى مِن
/// اختِبارٍ بِلا قاعِدَةِ بَيانات، وهذا شَرطُ أَن يُبرهَنَ
/// الإغلاقُ أَصلاً.</para>
/// </summary>
public static class TenantPlanPolicy
{
    // ─── رُموزُ الخَرق ────────────────────────────────────────────────

    public const string PlanUnknown   = "tenant_plan_unknown";
    public const string StatusUnknown = "tenant_plan_status_unknown";
    public const string PeriodInvalid = "tenant_plan_period_invalid";
    public const string GraceNegative = "tenant_plan_grace_negative";
    public const string PriceNegative = "tenant_plan_price_negative";

    /// <summary><b>اشتِراكُ PayPal قائِمٌ والحِفظُ يُغَيِّرُ التَرتيب</b> (‏2026-11-05، الموجَة ١٢ G4 · E-1) — يَرُدُّه
    /// <see cref="ValidateChange"/>، ونُقطَةُ رابِطِ المُوافَقَةِ تَرُدُّ بِه طَلَبَ رابِطٍ جَديد.</summary>
    public const string PayPalSubscriptionLive = "tenant_plan_paypal_subscription_live";

    /// <summary>سَقفٌ مُعلَنٌ لِمُهلَة السَماح — ثَلاثَةُ أَشهُر. ما
    /// فَوقَه خَطَأُ إدخالٍ لا سِياسَة.</summary>
    public const int MaxGraceDays = 90;

    // ─── البَوّابَة ──────────────────────────────────────────────────

    /// <summary>القائِمَةُ الفارِغَةُ تَعني ضَبطاً صالِحاً.</summary>
    public static IReadOnlyList<TenantPlanViolation> Validate(TenantPlan plan)
    {
        var v = new List<TenantPlanViolation>();

        if (!PlatformPlanCatalog.Contains(plan.PlanId))
            v.Add(new(PlanUnknown,
                $"الباقَة «{plan.PlanId}» خارِج كاتالوج المَنَصَّة. " +
                $"المُتاح: {string.Join("، ", PlatformPlanCatalog.Slugs)}."));

        if (!PlatformPlanStatuses.Contains(plan.Status))
            v.Add(new(StatusUnknown,
                $"الحالَة «{plan.Status}» خارِج المَعجَم: " +
                $"{string.Join("، ", PlatformPlanStatuses.All)}."));

        if (plan.ExpiresAt <= plan.StartsAt)
            v.Add(new(PeriodInvalid,
                "تاريخُ الانتِهاء لا يَتَجاوَز تاريخَ البَدء — باقَةٌ " +
                "تَنتَهي قَبلَ أَن تَبدَأ."));

        if (plan.GraceDays < 0 || plan.GraceDays > MaxGraceDays)
            v.Add(new(GraceNegative,
                $"أَيّامُ السَماح {plan.GraceDays} خارِجَ المَدى 0..{MaxGraceDays}."));

        if (plan.Price < 0m)
            v.Add(new(PriceNegative, $"السِعر سالِب: {plan.Price}."));

        return v;
    }

    public static bool IsValid(TenantPlan plan) => Validate(plan).Count == 0;

    // ─── اشتِراكُ PayPal القائِم يُمسِكُ التَرتيب ───────────────────────

    /// <summary>
    /// <para><b>أَعَلى الباقَةِ اشتِراكُ PayPal قائِم؟</b> مُعَرِّفٌ مَحفوظٌ — ولا تَكتُبُه إلّا رِسالَةٌ مُوَثَّقَة — ولا رِسالَةَ إلغاءٍ
    /// أَو تَعليقٍ بَعدَه (<see cref="TenantPlan.RenewalCancelledAt"/> فارِغ). (‏2026-11-05، الموجَة ١٢ G4 · E-1)</para>
    ///
    /// <para><b>ولِماذا يُمسِكُ</b>: الاشتِراكُ يَخصِمُ سِعرَ خُطَّتِه عِندَ PayPal ويُمَدِّدُ الباقَةَ بِطولِ مُدَّتِها المَحفوظَة، فَتَغييرُ الباقَةِ
    /// أَو السِعرِ أَو التاريخَينِ مِن هُنا لا يَبلُغُه — يَبقى يَخصِمُ القَديمَ ويُمَدِّدُ الجَديد، ورابِطٌ ثانٍ يُخصَمُ مَعَه. والتَصميمُ
    /// المَكتوبُ أَن يُلغِيَه المُشرِفُ مِن لَوحَةِ PayPal (لا نِداءَ إلغاءٍ لَم يُثبَت)، فَإن وَصَلَت رِسالَةُ إلغائِه انفَكَّ الإمساك.</para>
    ///
    /// <para><b>‏(‏2026-11-05، مُراجَعَةُ G4 الجَولَة ١ · G4R1-2؛ تَوصيفُه <c>7dce2aa</c>) والمُعَلَّقُ قائِمٌ</b>: تَعليقٌ (<see cref="TenantPlan.PayPalSuspendedAt"/>)
    /// يَبقى يُمسِك، لِأَنّ إعادَةَ تَفعيلِه مِن لَوحَةِ PayPal تَخصِمُ المُتَأَخِّرَ بِسِعرِ خُطَّتِه وتُمَدِّدُ الباقَةَ بِطولِ مُدَّتِها — وكانَ يَفُكُّه كَالإلغاءِ فَيَعودُ
    /// E-1 مِن طَريقِه. فَالإلغاءُ وَحدَه يَفُكّ.</para>
    ///
    /// <para><b>‏(‏2026-11-05، مُراجَعَةُ G4 الجَولَة ٢ · G4R2-1؛ تَوصيفُه <c>d356a3f</c>) والإمساكُ لِلمَحفوظِ وَحدَه</b>: العَلامَتانِ لا يَمحوهُما إلّا اشتِراكٌ
    /// يُجَدِّد (<c>PayPalBillingPolicy.RenewsSubscription</c>: رِسالَةُ اشتِراكٍ غَيرِ المَحفوظ، أَو المَحفوظُ ما دامَ قائِماً)، ولا يَكتُبُهُما عَلى قائِمٍ إيقافٌ
    /// لا يُسَمّي اشتِراكاً (إلغاءُ Paddle). وكانَ كُلُّ تَمديدٍ — طَلَبُ دَفعٍ مَرَّةً، مُعامَلَةُ Paddle، دَفعَةُ المُلغى المُتَأَخِّرَة — يَمحوهُما فَيَعودُ قائِماً
    /// اشتِراكٌ أَلغَته PayPal ولا تَعودُ رِسالَةُ إلغائِه. <b>ولا حَقلَ ثالِثٌ لِلإلغاء</b>: هذِه القِراءَةُ هِيَ ما كَتَبَته كُلُّ وَثيقَةٍ حَتّى اليَومِ وما يُثَبِّتُه
    /// <c>TenantPlanSetCharacterizationTests</c>، وحَقلٌ جَديدٌ فارِغٌ عَلَيها كُلِّها.</para>
    /// </summary>
    public static bool HoldsLiveSubscription(TenantPlan? plan)
        => plan is not null
           && !string.IsNullOrWhiteSpace(plan.PayPalSubscriptionId)
           && (plan.RenewalCancelledAt is null || plan.PayPalSuspendedAt is not null);

    /// <summary>
    /// <para><b>أَيُقبَلُ الانتِقالُ مِن المَحفوظِ إلى المُعَيَّن؟</b> القائِمَةُ الفارِغَةُ تَعني نَعَم، وخَرقُها الوَحيدُ
    /// <see cref="PayPalSubscriptionLive"/>: اشتِراكٌ قائِمٌ (<see cref="HoldsLiveSubscription"/>) والباقَةُ أَو السِعرُ أَو أَحَدُ التاريخَينِ
    /// يَتَغَيَّر. وما سِواها (أَيّامُ السَماح، وإعادَةُ مَوقوفَةٍ إلى السَرَيان) لا يَمَسُّ ما يَخصِمُه PayPal فَيُقبَل. (‏2026-11-05، E-1)</para>
    ///
    /// <para><b>‏(‏2026-11-05، مُراجَعَةُ G4 الجَولَة ١ · G4R1-1؛ تَوصيفُه <c>3a9a358</c>) والتاريخانِ يُقارَنانِ يَوماً بِيَوم</b> (<see cref="FormDay"/>) — بِالدِقَّةِ
    /// الَّتي تَحمِلُها الاستِمارَة: كانا يُقارَنانِ لَحظَةً بِلَحظَة، وتَمديدُ PayPal يَكتُبُ <c>next_billing_time</c> بِساعَتِه (10:00Z) والاستِمارَةُ تُعيدُه آخِرَ
    /// اليَومِ بِتَوقيتِ المَنَصَّة، فَكانَ حِفظُ أَيّامِ السَماحِ وَحدَها يُرَدُّ ما دامَ الاشتِراك.</para>
    /// </summary>
    public static IReadOnlyList<TenantPlanViolation> ValidateChange(TenantPlan? stored, TenantPlan next)
    {
        if (!HoldsLiveSubscription(stored)) return Array.Empty<TenantPlanViolation>();

        var changes = !string.Equals(stored!.PlanId, next.PlanId, StringComparison.Ordinal)
                      || stored.Price != next.Price
                      || FormDay(stored.StartsAt) != FormDay(next.StartsAt)
                      || FormDay(stored.ExpiresAt) != FormDay(next.ExpiresAt);

        return changes
            ? new[] { new TenantPlanViolation(PayPalSubscriptionLive,
                $"اشتِراكُ PayPal «{stored.PayPalSubscriptionId}» قائِمٌ عَلى هذِه الباقَة — لا تَتَغَيَّرُ الباقَةُ ولا السِعرُ ولا التاريخانِ " +
                "حَتّى يُلغى مِن لَوحَةِ PayPal وتَصِلَ رِسالَةُ إلغائِه.") }
            : Array.Empty<TenantPlanViolation>();
    }

    /// <summary><b>اليَومُ الَّذي تَحمِلُه استِمارَةُ المُشرِفِ لِلَحظَةٍ مَحفوظَة</b> (‏2026-11-05، G4R1-1) — ما تَرسُمُه <c>TenantPlanAdmin.razor</c>
    /// بِـ<c>ToString("yyyy-MM-dd")</c> حَرفاً، وما يُعيدُه <see cref="ReadSetting"/> آخِرَ ذلكَ اليَومِ بِتَوقيتِ المَنَصَّة (وتاريخُه UTC هُوَ اليَومُ نَفسُه).
    /// قارِئاه <see cref="ValidateChange"/> و<see cref="KeepStoredInstant"/>.</summary>
    public static DateOnly FormDay(DateTime at) => DateOnly.FromDateTime(at);

    /// <summary>
    /// <para><b>لَحظَةٌ تُرسِلُها الاستِمارَةُ عَلى يَومِ المَحفوظِ هِيَ المَحفوظَة</b> (‏2026-11-05، G4R1-1): اليَومُ نَفسُه (<see cref="FormDay"/>) ⇐
    /// <paramref name="stored"/> بِساعَتِه، وما سِواه ⇐ <paramref name="posted"/>. فَحِفظٌ لا يَمَسُّ التاريخَ لا يَنقُلُ مَوعِدَ PayPal إلى آخِرِ اليَوم.</para>
    ///
    /// <para><b>وقارِئُها <c>TenantPlanAdminService.SetAsync</c> وَحدَه، وما دامَ اشتِراكٌ قائِماً فَقَط</b> (<see cref="HoldsLiveSubscription"/>): الاشتِراكُ
    /// هُوَ مالِكُ اللَحظَةِ يَومَئِذٍ. وبِلا اشتِراكٍ قائِمٍ يَبقى الحِفظُ كَما كانَ يَكتُبُ قِراءَةَ الاستِمارَةِ (آخِرَ اليَوم، د51) — فَلا يَتَغَيَّرُ حَرفٌ لِباقَةٍ
    /// يَضبُطُها المُشرِفُ وَحدَه.</para>
    /// </summary>
    public static DateTime KeepStoredInstant(DateTime stored, DateTime posted)
        => FormDay(stored) == FormDay(posted) ? stored : posted;

    // ─── الاشتِقاق ───────────────────────────────────────────────────

    /// <summary>
    /// <para><b>الحالَةُ الفِعلِيَّةُ الآن.</b> و<c>null</c> يُعطي
    /// <see cref="TenantPlanState.None"/> — أَي المَتجَرَ القائِمَ بِلا
    /// باقَةٍ مَضبوطَة: لا يَتَغَيَّر لَه شَيء.</para>
    ///
    /// <para><b>وتَرتيبُ الفُروع مَقصود</b>: الإيقافُ اليَدَوِيُّ يَسبِق
    /// حِسابَ التَواريخ، فَإيقافُ باقَةٍ سارِيَةٍ يَقَع مِن لَحظَتِه ولا
    /// يَنتَظِر انتِهاءَها.</para>
    /// </summary>
    public static TenantPlanState Derive(TenantPlan? plan, DateTime now)
    {
        if (plan is null) return TenantPlanState.None;
        if (plan.Status == PlatformPlanStatuses.Stopped) return TenantPlanState.Suspended;
        if (now <= plan.ExpiresAt) return TenantPlanState.Active;
        return now <= plan.ExpiresAt.AddDays(Math.Max(plan.GraceDays, 0))
            ? TenantPlanState.Grace
            : TenantPlanState.Suspended;
    }

    /// <summary>أَتُقبَلُ الكِتابَةُ في المَتجَر؟ <b>السَماحُ يَمنَع
    /// الكِتابَةَ ويُبقي القِراءَة</b> — وهذا هو الفَرقُ الوَحيدُ بَينَه
    /// وبَينَ السَرَيان.</summary>
    public static bool AllowsWrite(TenantPlanState state)
        => state is TenantPlanState.None or TenantPlanState.Active;

    /// <summary>أَيُعرَضُ المَتجَرُ لِلزائِر؟ يَبقى مَعروضاً في السَماح
    /// (لِيَرى الزائِرُ ما فيه ويَرى صاحِبُه لافِتَةَ التَجديد)،
    /// ويُخفى بَعدَه.</summary>
    public static bool IsVisible(TenantPlanState state)
        => state is not TenantPlanState.Suspended;

    /// <summary>آخِرُ يَومٍ يُقبَلُ فيه التَجديدُ قَبلَ الإخفاء —
    /// لِلعَرض في لافِتَة الاستوديو.</summary>
    public static DateTime? HiddenAt(TenantPlan? plan)
        => plan is null ? null : plan.ExpiresAt.AddDays(Math.Max(plan.GraceDays, 0));

    /// <summary>
    /// <para><b>السِعرُ الَّذي يُعرَضُ لِرائِدِ الأَعمالِ في الاستوديو — <see cref="TenantPlan.Price"/> حينَ سَجَّلَه المُشرِف</b>
    /// (فَوقَ الصِفر)، و<c>null</c> لِما سِواه: لا باقَة، أَو صِفرٌ («لَم يُسَجَّل بَعد» بِنَصِّ الحَقل)، أَو سالِبٌ لا يَعبُرُ مُصادِقَه
    /// أَصلاً. فَلا رَقمَ يُختَرَعُ ولا «0 ر.س» يُطبَعُ لِسِعرٍ لَم يُقَل (القاعِدَة ١٦).</para>
    ///
    /// <para><b>ولِماذا هُنا</b> (‏2026-10-25، تَدقيقُ الإطلاق brief-P2-1): البَندُ ٤ مِن مُوافَقَةِ الاستوديو يَقولُ إنّ اشتِراكَ المَتجَرِ
    /// «يُعرَضُ لَكَ في الاستوديو قَبلَ أَيِّ دَفع»، والسِعرُ كانَ لا تَقرَؤُه إلّا صَفحَةُ المُشرِف. قارِئاه لافِتَةُ التَجديدِ وسَطرُ السارِيَةِ في
    /// <c>StudioHome</c> — قَرارٌ واحِدٌ بِجِوارِ <see cref="HiddenAt"/> الَّذي كُتِبَ لِلافِتَةِ نَفسِها.</para>
    /// </summary>
    public static decimal? ShownPrice(TenantPlan? plan)
        => plan is { Price: > 0m } ? plan.Price : null;

    // ─── قِراءَةُ ما يَكتُبُه المُشرِف ────────────────────────────────

    /// <summary>
    /// <para><b>حُقولُ النَموذَج مَقروءَةً — دالَّةٌ نَقِيَّة لا تَعرِف
    /// HTTP.</b> تَأخُذ سَلاسِلَ وتُعطي قِيَماً بِأَنواعِها؛ والنُقطَةُ
    /// تُمَرِّر ما قَرَأَتهُ مِن النَموذَج. فَلا مُهايِئَ HTTP في
    /// مُجَلَّد الخِدمَة (وذاكَ شَرطٌ مَفروضٌ بِفاحِص)، ولا تَحليلَ
    /// تَواريخَ في جِسمِ نُقطَة.</para>
    ///
    /// <para><b>والسُقوطُ عِندَ كُلّ حَقلٍ مَقصود</b>: تاريخُ بَدءٍ
    /// غائِبٌ = اليَوم، وانتِهاءٌ غائِبٌ = <b>لا شَيء</b> فَيُرَدُّ
    /// بِـ<see cref="PeriodInvalid"/> — لا «سَنَةٌ افتِراضِيَّة»
    /// تُخترَع. ومُهلَةٌ غائِبَةٌ = افتِراضُ الكاتالوج.</para>
    /// </summary>
    public static (string PlanId, DateTime StartsAt, DateTime ExpiresAt, int GraceDays, decimal Price)
        ReadSetting(string? planId, string? startsAt, string? expiresAt,
                    string? graceDays, string? price, DateTime now)
    {
        // **اليَومُ بِلا ساعَةٍ آخِرُ ذلكَ اليَومِ بِتَوقيتِ المَنَصَّة** (‏2026-10-29، قَرارُ المالِك د51؛ ‏ADR-039 §مُلحَق د51) — وكانَ
        // مُنتَصَفَ لَيلِه UTC (الثالِثَةَ فَجراً بِتَوقيتِ الرِياض)، فَمِن تِلكَ الدَقيقَةِ يَدخُلُ المَتجَرُ السَماح. **والدالَّةُ نَفسُها
        // لِلحَقلَين** لا لِلانتِهاءِ وَحدَه: البَدءُ لا يَقرَؤُه `Derive` أَصلاً، وإنَّما يُقرَأُ في طولِ المُدَّةِ (`ExpiresAt − StartsAt`)
        // الَّذي يُضيفُه تَمديدُ PayPal حينَ لا تُعطي مَوعِداً — فَبَقِيَ أَيّاماً كامِلَةً كَما كان، وبَقِيَت ساعَةُ النِهايَةِ ثابِتَةً عَبرَ
        // التَجديد، وبَقِيَ اليَومانِ اللَّذانِ تَطبَعُهُما صَفحَةُ المُشرِفِ (‏UTC) هُما المَكتوبان (`TenantPlanExpiryDayTests`).
        // ولَحظَةٌ كُتِبَت بِساعَتِها (‏ISO بِـT) تُقرَأُ كَما كُتِبَت، كَما كانَت.
        var today = DateOnly.FromDateTime(ACommerce.Kit.Culture.CultureTime.InZone(now));
        var starts = ReadDay(startsAt) ?? ACommerce.Kit.Culture.CultureTime.EndOfDayUtc(today);
        var expires = ReadDay(expiresAt) ?? DateTime.MinValue;

        var grace = int.TryParse(graceDays, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var g)
            ? g : PlatformPlanCatalog.DefaultGraceDays;

        var amount = decimal.TryParse(price, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 0m;

        return ((planId ?? "").Trim(), starts, expires, grace, amount);
    }

    /// <summary>حَقلُ تاريخٍ مِن الاستِمارَة: <c>yyyy-MM-dd</c> وَحدَه ← آخِرُ ذلكَ اليَومِ بِتَوقيتِ المَنَصَّة
    /// (<see cref="ACommerce.Kit.Culture.CultureTime.EndOfDayUtc"/>)؛ وما سِواه يُقرَأُ لَحظَةً بِـ<c>AssumeUniversal</c> كَما كان؛
    /// وما لا يُقرَأُ <c>null</c>.</summary>
    private static DateTime? ReadDay(string? field)
    {
        var text = field?.Trim();
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var day))
            return ACommerce.Kit.Culture.CultureTime.EndOfDayUtc(day);

        return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal
            | System.Globalization.DateTimeStyles.AdjustToUniversal, out var at)
            ? at : null;
    }
}

// ═══ تَنبيهُ انتِهاءِ الباقَة — قَرارٌ نَقِيّ بِلا وَقتٍ ولا قاعِدَة ════

/// <summary>
/// <para><b>مَتى يَستَحِقُّ المُستَأجِرُ تَنبيهَ بَريدٍ واحِداً عِندَ انتِهاءِ باقَتِه</b> —
/// بَعدَ <see cref="TenantPlan.ExpiresAt"/> وَقَبلَ <see cref="TenantPlanPolicy.HiddenAt"/> (خِلالَ مُهلَةِ السَماح)،
/// والباقَةُ <c>active</c> غَيرُ مَوقوفَةٍ يَدَوِيّاً. والمِفتاحُ مَبنيٌّ عَلى
/// <see cref="TenantPlan.ExpiresAt"/> نَفسِه فَتَمديدُ الفَترَةِ يَفتَحُ تَنبيهاً جَديداً
/// عِندَ انتِهائِها الجَديد، ولا تَتَكَرَّرُ الرِسالَةُ لِنَفسِ الانتِهاء.</para>
/// </summary>
public static class PlanReminderPolicy
{
    public const string KeyPrefix = "expiry-";

    public static string KeyFor(TenantPlan plan)
        => KeyPrefix + plan.ExpiresAt.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsDue(TenantPlan? plan, DateTime nowUtc)
    {
        if (plan is null) return false;
        if (!string.Equals(plan.Status, PlatformPlanStatuses.Active, StringComparison.Ordinal)) return false;
        if (plan.ExpiresAt == default || plan.ExpiresAt <= plan.StartsAt) return false;
        if (nowUtc < plan.ExpiresAt) return false;
        var hiddenAt = TenantPlanPolicy.HiddenAt(plan);
        if (hiddenAt is null || nowUtc > hiddenAt.Value) return false;
        var keys = plan.ReminderKeys ?? new();
        return !keys.Contains(KeyFor(plan), StringComparer.Ordinal);
    }

    public static void MarkSent(TenantPlan plan)
    {
        plan.ReminderKeys ??= new();
        var key = KeyFor(plan);
        if (!plan.ReminderKeys.Contains(key, StringComparer.Ordinal))
            plan.ReminderKeys.Add(key);
        if (plan.ReminderKeys.Count > 12)
            plan.ReminderKeys.RemoveRange(0, plan.ReminderKeys.Count - 12);
    }
}

// ═══ كاتالوجُ باقات المَنَصَّة — بَياناتٌ لا أَرقامٌ في كود ═══════════

/// <summary>تَعريفُ باقَةِ مَنَصَّةٍ واحِدَة، مَقروءٌ مِن مِلَفّ JSON
/// على نَمَط <c>*.role.json</c>. <b>ولا سِعرَ فيه</b>: السِعرُ حَقلٌ
/// يَملَؤُه المُشرِفُ لِكُلّ مُستَأجِر، ورَقمٌ يُكتَب هُنا اليَومَ
/// اختِراعُ بَياناتِ مُنتَج (القاعِدَة ١٦).</summary>
/// <param name="PayPalPlanId">
/// <para><b>مُعَرِّفُ خُطَّةِ PayPal — اختِياريٌّ، وبِه وَحدَه يُعرَض
/// رابِطُ الدَفع.</b> غائِبٌ (‏<c>null</c>) ⇒ لا بِطاقَةَ PayPal في
/// <c>/admin</c> ولا في الاستوديو — <b>لا زِرَّ يَقول «قَريباً»</b>
/// (القاعِدَة ١٢).</para>
///
/// <para><b>ولِماذا هُنا لا في وَثيقَةِ المُستَأجِر</b>: الخُطَّةُ
/// خَصيصَةُ <b>الباقَة</b> لا خَصيصَةُ مَتجَر — كُلُّ مَن يَشتَري
/// «الباقَةَ الفُلانِيَّةَ» يَشتَري نَفسَ خُطَّةِ PayPal. ووَضعُه
/// عَلى المُستَأجِرِ كانَ سَيُنتِج نُسخَةً لِكُلّ مَتجَرٍ تَنجَرِف.</para>
///
/// <para><b>ويَبقى فارِغاً اليَوم</b>: يَملَؤُه المالِكُ يَومَ
/// يُنشِئ خُطَّتَه في PayPal بِسِعرِها — ولا سِعرَ يُكتَب هُنا ولا
/// يُخمَّن (القاعِدَة ١٦). <c>docs/DEPLOY.md</c> §٢·ج يَقولُ كَيف.</para>
/// </param>
public sealed record PlatformPlanDefinition(
    string Slug,
    string LabelAr,
    string DescriptionAr,
    int    DefaultGraceDays,
    [property: JsonPropertyName("paypalPlanId")] string? PayPalPlanId = null);

/// <summary>
/// <para><b>كاتالوجُ باقات المَنَصَّة — مَعجَمٌ مُغلَقٌ مَصدَرُه
/// مِلَفّاتٌ مُضَمَّنَة.</b> يُقرَأ مِن `Definitions/plans.index.json`
/// وما يُشير إلَيه، ويُصادَق عِندَ التَحميل: مِلَفٌّ فاسِدٌ **يُفشِل
/// الإقلاع** بِرِسالَةٍ تُسَمّي الباقَةَ والسَبَب، ولا يَمُرّ صامِتاً.</para>
///
/// <para><b>ولِماذا مِلَفٌّ لا ثابِتٌ في C#</b>: الباقَةُ الثانِيَةُ
/// قادِمَةٌ حينَ يَقرِّرُ المالِكُ سِعرَها وشُروطَها، وإضافَتُها يَجِب
/// أَلّا تَكونَ إصداراً. نَفسُ حُجَّة <c>*.role.json</c> حَرفاً.</para>
/// </summary>
public static class PlatformPlanCatalog
{
    /// <summary>مُهلَةُ السَماحِ الافتِراضِيَّة حينَ لا يَقولُ الكاتالوج
    /// غَيرَها — <b>أَربَعَةَ عَشَرَ يَوماً</b>، قَرارُ صَباحٍ مَكتوبٌ لا
    /// رَقمٌ مُخترَع، ويُغَيِّرُه المُشرِفُ لِكُلّ مُستَأجِر.</summary>
    public const int DefaultGraceDays = 14;

    private const string IndexResourceSuffix = ".Definitions.plans.index.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy         = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive  = false,
        // مِفتاحٌ مَجهولٌ في مِلَفّ تَعريف = خَطَأٌ صَريحٌ لا تَجاهُلٌ صامِت.
        UnmappedMemberHandling       = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling          = JsonCommentHandling.Disallow,
        AllowTrailingCommas          = false,
    };

    private sealed record PlansIndex
    {
        public IReadOnlyList<string> Plans { get; init; } = [];
    }

    /// <summary><b>الكاتالوجُ مُحَمَّلاً كَسولاً</b> — أَوَّلُ لَمسَةٍ
    /// تَقرَؤُه، ومِلَفٌّ فاسِدٌ يُفشِل الإقلاعَ بِرِسالَتِه لا يَمُرّ
    /// صامِتاً. نَفسُ شَكل <c>ThemeCatalog</c>.</summary>
    private static readonly Lazy<IReadOnlyList<PlatformPlanDefinition>> _all =
        new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlyList<PlatformPlanDefinition> All => _all.Value;

    public static IReadOnlyList<string> Slugs => All.Select(p => p.Slug).ToArray();

    public static bool Contains(string? slug)
        => slug is not null && All.Any(p => string.Equals(p.Slug, slug, StringComparison.Ordinal));

    public static PlatformPlanDefinition? Find(string? slug)
        => slug is null ? null : All.FirstOrDefault(p => p.Slug == slug);

    /// <summary>قِراءَةُ تَعريفٍ مِن نَصّ — بِنَفس <see cref="Options"/>
    /// الَّتي يَقرَأ بِها <see cref="LoadEmbedded"/>، فَما يَصِحّ هُنا
    /// يَصِحّ هُناك بِالبِناء لا بِالمُصادَفَة.</summary>
    public static PlatformPlanDefinition ParseDefinition(string json)
        => JsonSerializer.Deserialize<PlatformPlanDefinition>(json, Options)
           ?? throw new InvalidOperationException("نَصُّ تَعريفِ باقَةِ المَنَصَّة أَعطى null.");

    /// <summary>يُحَمِّلُ التَعريفاتِ بِتَرتيب المِلَفّ الفِهرِس. يَرمي
    /// عِندَ أَيّ نَقصٍ أَو خَرق — <b>فَكاتالوجٌ فاسِدٌ يُفشِل الإقلاعَ
    /// بِاسمِه</b>، ولا يُكتَشَف مِن سِجِلٍّ لَيلاً.</summary>
    public static IReadOnlyList<PlatformPlanDefinition> LoadEmbedded()
    {
        var asm = typeof(PlatformPlanCatalog).Assembly;
        var index = Read<PlansIndex>(asm, IndexResourceSuffix);

        if (index.Plans.Count == 0)
            throw new InvalidOperationException(
                "plans.index.json فارِغ — كاتالوجُ المَنَصَّة بِلا باقَةٍ واحِدَة.");

        var list = new List<PlatformPlanDefinition>(index.Plans.Count);
        foreach (var slug in index.Plans)
        {
            var d = Read<PlatformPlanDefinition>(asm, $".Definitions.{slug}.plan.json");

            if (!string.Equals(d.Slug, slug, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"تَعريفُ الباقَة «{slug}» يُعلِن slug مُختَلِفاً: «{d.Slug}».");
            if (string.IsNullOrWhiteSpace(d.LabelAr))
                throw new InvalidOperationException(
                    $"تَعريفُ الباقَة «{slug}» بِلا تَسمِيَةٍ عَرَبِيَّة.");
            if (d.DefaultGraceDays < 0 || d.DefaultGraceDays > TenantPlanPolicy.MaxGraceDays)
                throw new InvalidOperationException(
                    $"تَعريفُ الباقَة «{slug}»: أَيّامُ السَماح {d.DefaultGraceDays} " +
                    $"خارِجَ المَدى 0..{TenantPlanPolicy.MaxGraceDays}.");

            list.Add(d);
        }
        return list;
    }

    private static T Read<T>(System.Reflection.Assembly asm, string resourceSuffix)
    {
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(resourceSuffix, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"مَورِدُ التَعريف «{resourceSuffix}» غَير مَضمونٍ في {asm.GetName().Name}.");

        using var stream = asm.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"تَعَذَّرَ فَتحُ المَورِد «{name}».");

        return JsonSerializer.Deserialize<T>(stream, Options)
            ?? throw new InvalidOperationException($"المَورِد «{name}» أَعطى null.");
    }
}
