namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

/// <summary>
/// مُستَخدِم على مُستَوى المَنصَّة (صاحِب مَشروع/فِكرَة) — قَبل أَن يَملِك
/// متجراً. وَثيقَة Marten تَحت tenant ثابِت "_studio". المُصادَقَة وَهميَّة:
/// أَيّ رَقم هاتِف + الرَّمز "123456". الـ Id هو OwnerUserId المُستَخدَم في
/// <see cref="IncubatorSession"/>.
/// </summary>
public sealed class StudioUser
{
    public Guid Id { get; set; }
    public string Phone { get; set; } = "";

    /// <summary>البَريد الإلِكترونيّ — بِنَفس دَلالَة <see cref="Phone"/>:
    /// مُعَرِّفُ هُوِيَّةٍ مُستَقِلّ، فارِغٌ لِمَن دَخَلَ بِالهاتِف.
    ///
    /// <para><b>يُخَزَّن دائِماً مُطَبَّعاً</b> بِـ
    /// <c>EmailAddress.Normalize</c> (قَصّ + تَصغير) — نَفسِ الدالَّة الَّتي
    /// يُطَبِّعُ بِها مَسارُ الدُخول قَبلَ البَحث. التَخزينُ المُطَبَّعُ هُوَ
    /// ما يَجعَل المُقارَنَةَ غَيرَ حَسّاسَةٍ لِحالَةِ الأَحرُف **بِلا**
    /// دالَّةِ مُقارَنَةٍ خاصَّةٍ في كُلّ استِعلام (والاستِعلامُ في Marten
    /// يَقَع في Postgres، فَـ<c>StringComparison</c> لا تَعبُر إلَيه).</para>
    ///
    /// <para>حَقلٌ جَديد: وَثائِقُ سابِقَةٌ لا تَحمِلُه تُقرَأ بِـ<c>""</c>،
    /// والاستِعلامُ عَنه بِعُنوانٍ غَيرِ فارِغٍ لا يَلتَقِطُها.</para></summary>
    public string Email { get; set; } = "";

    public string FullName { get; set; } = "صاحِب المَشروع";
    public string PictureUrl { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastLoginAt { get; set; } = DateTime.UtcNow;

    // ─── Tier / billing ─────────────────────────────────────────────
    /// <summary>الباقَة الحالِيَّة: spark | lite | growth | scale.</summary>
    public string Tier { get; set; } = "spark";

    /// <summary>بِدايَة فَترَة الحِصَّة الحاليَّة. الحِصَّة تُعاد كُلّ ٣٠ يَوم.</summary>
    public DateTime PeriodStart { get; set; } = DateTime.UtcNow;

    public int AnalysesUsed { get; set; }
    public int RefinesUsed { get; set; }
    public int StoresBuilt { get; set; }

    // ─── ميزانِيَّةُ الوَكيل: نَوافِذُ يَوم/أُسبوع/شَهر ─────────────────
    public string AgentDayKey { get; set; } = "";
    public string AgentWeekKey { get; set; } = "";
    public string AgentMonthKey { get; set; } = "";
    public int AgentMessagesDay { get; set; }
    public int AgentMessagesWeek { get; set; }
    public int AgentMessagesMonth { get; set; }
    public int AgentWorksDay { get; set; }
    public int AgentWorksWeek { get; set; }
    public int AgentWorksMonth { get; set; }
    public int AgentEditsDay { get; set; }
    public int AgentEditsWeek { get; set; }
    public int AgentEditsMonth { get; set; }

    /// <summary>مُشرِف المَنصَّة — يَستَطيع الوُصول لِـ /admin ولوحَة
    /// المُراقَبَة. أَوَّل مُستَخدِم يُسَجِّل يَحصُل عَلَيها تِلقائيّاً (ميزَة
    /// MVP لِيَكون لَدَيك platform-admin مَوجود مِن البِدايَة).</summary>
    public bool IsPlatformAdmin { get; set; }

    /// <summary>حِسابُ مُراجَعَةِ Google Play المُهَيَّأ مِن إعدادات الخادِم — صَلاحِيَّتُه الكامِلَةُ
    /// مَربوطَةٌ بِهذا العَلَمِ لا بِباقَةٍ مُشتَراةٍ ولا بِرَمزٍ مَجهول.</summary>
    public bool IsReviewAccount { get; set; }

    /// <summary>بِدايَة فَترَةِ التَجرِبَة المَجّانِيَّة (٣ أَيّام) لِأَوَّلِ دُخول.</summary>
    public DateTime? TrialStartedAtUtc { get; set; }
    public DateTime? TrialEndsAtUtc { get; set; }
    public string TrialTenantSlug { get; set; } = "";

    /// <summary><b>إصدارُ الجَلسَة</b> (‏2026-10-28، قَرارُ المالِك د28) — نَظيرُ <c>User.SessionVersion</c> لِحِسابِ الاستوديو، ومِنه مُشرِفُ
    /// المَنَصَّة: جَلسَتُه أَثمَنُ جَلسَةٍ تُسرَق، ورَمزُها مِن <c>AuthHandlers.MakeToken</c> نَفسِها.</summary>
    public int SessionVersion { get; set; }

    // ─── Google Play Billing entitlement ───────────────────────────
    public string PlayTier { get; set; } = "";
    public DateTime? PlayTierExpiresAtUtc { get; set; }
    public string PlayProductId { get; set; } = "";
    public string PlayPurchaseTokenHash { get; set; } = "";
    public DateTime? PlayLastVerifiedAtUtc { get; set; }
}
