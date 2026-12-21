namespace ACommerce.Kit.Subscriptions;

/// <summary>
/// <para><b>دَليلُ التَسعيرِ المَرجِعِيّ — تَرتيبٌ ومَوقِفٌ وتَقديرُ تَكلِفَة، ولا سِعرَ فيه</b> (‏2026-12-16).</para>
/// <para><b>ولِماذا لَيسَ هذا «تَسعيراً في الكود»</b>: لا شَيءَ هُنا يُحسَبُ بِه مَبلَغٌ ولا يُقرَأُ في فاتورَة.
/// الحِسابُ لا يَعرِفُ هذا المِلَفَّ أَصلاً (<c>OperatingPricingService</c> لا يَذكُرُه، ويَحرُسُه صَفٌّ في الاختِبارات)،
/// والسِعرُ الَّذي يُحسَبُ بِه هُوَ القَرارُ المَنشورُ في <see cref="PlatformSettings.OperatingRates"/> وَحدَه.
/// هذا الدَليلُ يَملَأُ الاستِمارَةَ بِتَقديرٍ ويَقترِحُ مَوقِفاً — والمُشرِفُ يُغَيِّرُ ما شاءَ قَبلَ النَشر.</para>
/// <para><b>ولِماذا هُنا لا في مُعجَمِ العَدّ</b> (القاعِدَة ١٦): مُعجَمُ الوَحَداتِ لا يَحمِلُ سِعراً ولا كُلفَةً ولا رَمزَ عُملَة،
/// ومِفتاحٌ مَجهولٌ فيه يَرمي. فَجانِبُ التَسعيرِ يَسكُنُ جانِبَ التَسعير.</para>
/// </summary>
public sealed record OperatingUnitAdvice(
    string Unit, string Audience, int Rank, bool Priced,
    decimal EstimatedCostSar, decimal SuggestedMarginPercent, string Basis);

/// <summary><b>مَن يَستَهلِكُ الوَحدَة</b> — ومِحوَرُ الأَولَوِيَّة: ما يَستَهلِكُه المَتجَرُ وزُوّارُه يُسَعَّرُ قَبلَ ما يَستَهلِكُه
/// مُشرِفُ المَنصَّةِ وهُوَ يُديرُها (الأَخيرُ تَكلِفَةُ تَشغيلِنا نَحنُ، لا سِلعَةٌ تُباع).</summary>
public static class OperatingUnitAudiences
{
    public const string StoreCustomer = "store_customer";
    public const string PlatformAdmin = "platform_admin";
    public static readonly IReadOnlyList<string> All = [StoreCustomer, PlatformAdmin];
}

/// <summary><b>أَساسُ التَقدير</b> — مِن أَينَ جاءَ الرَقَم، فَيُراجَعُ ويُحَدَّثُ بِفاتورَةِ الاستِضافَةِ لا بِالظَنّ.</summary>
public static class OperatingCostBases
{
    /// <summary>كِتابَةُ وَثيقَةٍ أَو حَدَثٍ في Postgres المُدارَة — حِصَّةُ القاعِدَةِ والحَوسَبَةِ مَقسومَةً عَلى الكِتابات.</summary>
    public const string Write = "write";
    /// <summary>نِداءٌ صادِرٌ إلى مُزَوِّدٍ بِلا رَسمٍ مِنه — حَوسَبَتُنا والصادِرُ وَحدَهُما.</summary>
    public const string Call = "call";
    /// <summary>رَسمُ المُزَوِّدِ نَفسُه يَمُرُّ كَما هُوَ (رِسالَةٌ قَصيرَة، بَريد، نَموذَج) — والنِسبَةُ تُغَطّي الفَشَلَ والصَرف.</summary>
    public const string Provider = "provider";
    /// <summary>بايتٌ مَرفوعٌ مُخَزَّنٌ شَهراً عَلى تَخزينٍ كائِنِيٍّ بِصادِرٍ مَجّانِيّ.</summary>
    public const string Bytes = "bytes";
    /// <summary>يَومُ حُضورِ مَتجَرٍ — الأَرضِيَّةُ الثابِتَةُ (آلاتٌ وخُطَّةُ قاعِدَةٍ وعُنوان) مَقسومَةً عَلى أَيّامِ المَتاجِر.</summary>
    public const string StoreDay = "store_day";
    /// <summary>صَفُّ حُضورٍ إضافِيٌّ في اليَوم — كِتابَةٌ واحِدَةٌ زائِدَة، وتَكلِفَتُه الحَدِّيَّةُ لا تُذكَر: سِعرُه إن سُعِّرَ قَرارُ قيمَة.</summary>
    public const string PresenceRow = "presence_row";
}

/// <summary>
/// <para><b>الوَحَداتُ الخَمسُ والأَربَعونَ مُرَتَّبَةً بِالشُيوع</b>: ما يَتَكَرَّرُ في المَتجَرِ النَشِطِ أَوَّلاً، ووَحَداتُ إدارَةِ
/// المَنصَّةِ آخِراً. ولِكُلِّ وَحدَةٍ مَوقِفٌ بِأَفضَلِ المُمارَسات:</para>
/// <list type="bullet">
/// <item><b>يُسَعَّر</b>: ما لَه تَكلِفَةٌ حَدِّيَّةٌ حَقيقِيَّةٌ تَنمو بِالاستِخدام (رِسالَة، بَريد، بايت، نِداءُ نَموذَج)، أَو ما هُوَ
/// مِقياسُ القيمَةِ نَفسُه (حُضورُ المَتجَرِ في اليَوم، صَفقَة، إعلان).</item>
/// <item><b>يَبقى مَجّانِيّاً</b>: ما يُقاسُ بِه النُمُوُّ والتَفاعُل (انضِمامُ عُضو، رِسالَةُ مُحادَثَة، تَقييم، عَرض) — عَدّادُه
/// يُخيفُ الاستِخدامَ الَّذي نُريدُه؛ و<b>تَذكِرَةُ الدَعم</b> خاصَّةً: مَن يَدفَعُ لِيَشتَكيَ لا يَشتَكي؛ وخُطواتُ الرَبطِ
/// والإعدادِ لِمَرَّةٍ واحِدَة؛ وكُلُّ ما يَجري في جانِبِ المَنصَّةِ لا في المَتجَر.</item>
/// </list>
/// <para>والأَرقامُ تَقديرٌ عَلى استِضافَةٍ بِطِرازِ Fly.io (‏2026-12-16): عُنقودُ أَساسٍ بِآلَتَي تَطبيقٍ وخُطَّةِ Postgres مُدارَةٍ
/// وحَجمٍ وعُنوانٍ ثابِت ≈ ‏467 ريالاً شَهرِيّاً، مَقسومَةً عَلى ‏5000 مَتجَرٍ حَيٍّ و3 مَلايينِ كِتابَةٍ و300 أَلفِ نِداءٍ صادِرٍ
/// و300 جيجابايتٍ مَرفوعَةٍ شَهرِيّاً؛ ورُسومُ المُزَوِّدينَ مِن قَوائِمِهِم المُعلَنَةِ بِصَرفٍ ثابِتٍ 3.75 ريالاً لِلدولار.
/// <b>وهذِه تَقادير تُراجَع</b>: أَرخَصُ ما تَكونُ الكِتابَةُ عِندَ امتِلاءِ العُنقود، وأَغلى ما تَكونُ عِندَ قِلَّةِ المَتاجِر.</para>
/// </summary>
public static class OperatingUnitGuide
{
    const decimal Write = 0.00012m;        // ‏≈ 0.0000328 دولار لِلكِتابَة
    const decimal Call = 0.00016m;         // ‏≈ 0.0000413 دولار لِلنِداءِ الصادِر
    const decimal Sms = 0.731m;            // ‏Twilio إلى +966: 0.1949 دولار لِلمَقطَع
    const decimal Email = 0.0045m;         // ‏Brevo عِندَ شَريحَةِ ‏100 أَلف: 0.00121 دولار لِلرِسالَة
    const decimal Byte_ = 0.00000000007m;  // ‏R2: ‏0.0185 دولار لِلجيجابايت شَهراً
    const decimal StoreDay = 0.0027m;      // ‏الأَرضِيَّةُ الثابِتَةُ ÷ ‏150 أَلفَ يَومِ مَتجَر
    const decimal Model = 0.19m;           // ‏نِداءٌ بِطِرازِ ‏15 أَلفَ رَمزٍ داخِلاً و2000 خارِجاً

    const decimal PassThrough = 25m;       // ‏نِسبَةُ ما يَمُرُّ مِن المُزَوِّد: فَشَلٌ وإعادَةٌ وفَرقُ صَرف
    const decimal Infrastructure = 300m;   // ‏نِسبَةُ ما نُشَغِّلُه نَحنُ: هامِشٌ إجمالِيٌّ ‏75٪ وهُوَ عُرفُ البَرمَجِيّاتِ خِدمَةً

    /// <summary>مُرَتَّبَةٌ بِالشُيوع: <see cref="OperatingUnitAdvice.Rank"/> فَريدٌ، والواحِدُ أَشيَعُها.</summary>
    public static readonly IReadOnlyList<OperatingUnitAdvice> All =
    [
        // ─── ما يَستَهلِكُه المَتجَرُ وزُوّارُه ───────────────────────────────
        new("presence.store",                   OperatingUnitAudiences.StoreCustomer,  1, true,  StoreDay, Infrastructure, OperatingCostBases.StoreDay),
        new("chat.message",                     OperatingUnitAudiences.StoreCustomer,  2, false, Write,    0m,             OperatingCostBases.Write),
        new("member.join",                      OperatingUnitAudiences.StoreCustomer,  3, false, Write,    0m,             OperatingCostBases.Write),
        new("listing.create",                   OperatingUnitAudiences.StoreCustomer,  4, true,  Write,    Infrastructure, OperatingCostBases.Write),
        new("deal.create",                      OperatingUnitAudiences.StoreCustomer,  5, true,  Write,    Infrastructure, OperatingCostBases.Write),
        new("file.upload",                      OperatingUnitAudiences.StoreCustomer,  6, true,  Byte_,    Infrastructure, OperatingCostBases.Bytes),
        new("otp.sms.send",                     OperatingUnitAudiences.StoreCustomer,  7, true,  Sms,      PassThrough,    OperatingCostBases.Provider),
        new("otp.email.send",                   OperatingUnitAudiences.StoreCustomer,  8, true,  Email,    PassThrough,    OperatingCostBases.Provider),
        new("push.send",                        OperatingUnitAudiences.StoreCustomer,  9, false, Call,     0m,             OperatingCostBases.Call),
        new("offer.submit",                     OperatingUnitAudiences.StoreCustomer, 10, false, Write,    0m,             OperatingCostBases.Write),
        new("review.create",                    OperatingUnitAudiences.StoreCustomer, 11, false, Write,    0m,             OperatingCostBases.Write),
        new("payment.gateway.invoice.create",   OperatingUnitAudiences.StoreCustomer, 12, true,  Call,     Infrastructure, OperatingCostBases.Call),
        new("payment.gateway.invoice.fetch",    OperatingUnitAudiences.StoreCustomer, 13, false, Call,     0m,             OperatingCostBases.Call),
        new("notice.email.send",                OperatingUnitAudiences.StoreCustomer, 14, true,  Email,    PassThrough,    OperatingCostBases.Provider),
        new("notice.sms.send",                  OperatingUnitAudiences.StoreCustomer, 15, true,  Sms,      PassThrough,    OperatingCostBases.Provider),
        new("ticket.open",                      OperatingUnitAudiences.StoreCustomer, 16, false, Write,    0m,             OperatingCostBases.Write),
        new("member_plan.subscribe",            OperatingUnitAudiences.StoreCustomer, 17, true,  Write,    Infrastructure, OperatingCostBases.Write),
        new("delivery.order.create",            OperatingUnitAudiences.StoreCustomer, 18, true,  Call,     Infrastructure, OperatingCostBases.Call),
        new("delivery.order.status",            OperatingUnitAudiences.StoreCustomer, 19, false, Call,     0m,             OperatingCostBases.Call),
        new("identity.nafath.start",            OperatingUnitAudiences.StoreCustomer, 20, true,  Call,     PassThrough,    OperatingCostBases.Provider),
        new("payment.gateway.invoice.cancel",   OperatingUnitAudiences.StoreCustomer, 21, false, Call,     0m,             OperatingCostBases.Call),
        new("payment.gateway.webhook.create",   OperatingUnitAudiences.StoreCustomer, 22, false, Call,     0m,             OperatingCostBases.Call),
        new("delivery.webhook.register",        OperatingUnitAudiences.StoreCustomer, 23, false, Call,     0m,             OperatingCostBases.Call),
        new("delivery.vendor.register",         OperatingUnitAudiences.StoreCustomer, 24, false, Call,     0m,             OperatingCostBases.Call),
        new("billing.paddle.transaction.create",OperatingUnitAudiences.StoreCustomer, 25, false, Call,     0m,             OperatingCostBases.Call),
        new("billing.paypal.link.create",       OperatingUnitAudiences.StoreCustomer, 26, false, Call,     0m,             OperatingCostBases.Call),
        new("billing.paypal.order.create",      OperatingUnitAudiences.StoreCustomer, 27, false, Call,     0m,             OperatingCostBases.Call),
        new("billing.paypal.order.capture",     OperatingUnitAudiences.StoreCustomer, 28, false, Call,     0m,             OperatingCostBases.Call),
        new("presence.api_key",                 OperatingUnitAudiences.StoreCustomer, 29, true,  Write,    Infrastructure, OperatingCostBases.PresenceRow),
        new("presence.provider_binding",        OperatingUnitAudiences.StoreCustomer, 30, true,  Write,    Infrastructure, OperatingCostBases.PresenceRow),
        new("presence.vendor_binding",          OperatingUnitAudiences.StoreCustomer, 31, false, Write,    0m,             OperatingCostBases.PresenceRow),
        new("presence.member_plan",             OperatingUnitAudiences.StoreCustomer, 32, false, Write,    0m,             OperatingCostBases.PresenceRow),
        new("presence.authored_role",           OperatingUnitAudiences.StoreCustomer, 33, false, Write,    0m,             OperatingCostBases.PresenceRow),
        new("presence.authored_theme",          OperatingUnitAudiences.StoreCustomer, 34, false, Write,    0m,             OperatingCostBases.PresenceRow),
        new("presence.role",                    OperatingUnitAudiences.StoreCustomer, 35, false, Write,    0m,             OperatingCostBases.PresenceRow),
        new("presence.auth_channel",            OperatingUnitAudiences.StoreCustomer, 36, false, Write,    0m,             OperatingCostBases.PresenceRow),
        new("domain.cloudflare.custom_hostname.create", OperatingUnitAudiences.StoreCustomer, 37, false, Call, 0m,           OperatingCostBases.Call),
        new("domain.cloudflare.custom_hostname.get",    OperatingUnitAudiences.StoreCustomer, 38, false, Call, 0m,           OperatingCostBases.Call),
        new("domain.cloudflare.custom_hostname.delete", OperatingUnitAudiences.StoreCustomer, 39, false, Call, 0m,           OperatingCostBases.Call),
        new("domain.cloudflare.fallback_origin.set",    OperatingUnitAudiences.StoreCustomer, 40, false, Call, 0m,           OperatingCostBases.Call),

        // ─── ما يَستَهلِكُه جانِبُ المَنصَّةِ نَفسُه — لا يُسَعَّرُ عَلى مَتجَر ───
        new("store.create",                     OperatingUnitAudiences.PlatformAdmin, 41, false, Write,    0m,             OperatingCostBases.Write),
        new("studio.account.create",            OperatingUnitAudiences.PlatformAdmin, 42, false, Write,    0m,             OperatingCostBases.Write),
        new("model.call",                       OperatingUnitAudiences.PlatformAdmin, 43, false, Model,    0m,             OperatingCostBases.Provider),
        new("billing.paypal.plan.create",       OperatingUnitAudiences.PlatformAdmin, 44, false, Call,     0m,             OperatingCostBases.Call),
        new("billing.paypal.webhook.verify",    OperatingUnitAudiences.PlatformAdmin, 45, false, Call,     0m,             OperatingCostBases.Call),
    ];

    public static OperatingUnitAdvice? For(string unit) => All.FirstOrDefault(a => a.Unit == unit);

    public static IReadOnlyList<OperatingUnitAdvice> Of(string audience) =>
        [.. All.Where(a => a.Audience == audience).OrderBy(a => a.Rank)];
}
