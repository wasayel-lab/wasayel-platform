using ACommerce.Templates.Customer.Marketplace.Services.Deals;

namespace ACommerce.Templates.Customer.Marketplace.Services.Ux;

/// <summary>مَوقِع المُستَخدِم الحاليّ مِن الصَّفقَة.</summary>
public enum DealSide
{
    /// <summary>صاحِب الطَلَب — مَن بَدَأ الصَّفقَة.</summary>
    Initiator,
    /// <summary>الطَّرَف الآخَر — بائِع/سائِق/مالِك.</summary>
    Counterparty,
    /// <summary>لا طَرَف: زائِر يَقرَأ شَرح التَدَفُّق قَبل أَن يَبدَأ.</summary>
    Observer
}

/// <summary>ما يَحتاج المُستَخدِم مَعرِفَتَه الآن عَن صَفقَة قائِمَة.</summary>
/// <param name="IsMine">هَل الإجراء التالي مَطلوب مِنّي أَنا؟</param>
/// <param name="ActorKey">الفاعِل المُخَوَّل كَما تُعلِنُه
/// <see cref="DealsPolicy.Actor"/> — أَحَد أَربَعَة: initiator |
/// counterparty | either | platform. <b>وهُوَ فاعِلُ الخُروجِ مِن المَرحَلَة</b>
/// (<see cref="DealsPolicy.RequiredActorToLeave(string, DealStage, string?)"/> — فاعِلُ التالي،
/// ‏ADR-033 §٦‑ط)، وعِندَ آخِرِ مَرحَلَةٍ فاعِلُها هِيَ كَما كان.</param>
/// <param name="NextStage">المَرحَلَة الَّتي يَنتَقِل إلَيها التَقَدُّم،
/// أَو <c>null</c> عِندَ آخِر مَرحَلَة.</param>
/// <param name="IsFinished">لا مَرحَلَة تالِيَة — انتَهى التَدَفُّق.</param>
public sealed record DealTurn(
    bool IsMine,
    string ActorKey,
    DealStage? NextStage,
    bool IsFinished);

/// <summary>
/// <para>طَبَقَة عَرض فَوق <see cref="DealsPolicy"/> — تُجيب سُؤالاً
/// واحِداً: «هَل الدَور دَوري، وَما المَطلوب؟». <b>قِراءَة فَقَط</b>:
/// لا تُعَدِّل السِّياسَة وَلا تُكَرِّر مَراحِلَها وَلا تَحمِل نُسخَة
/// ثانِيَة مِن أَيّ نَصّ مَرحَلَة — كُلّ شَيء يُشتَقّ مِن
/// <c>StagesFor</c>/<c>Next</c>/<c>Actor</c>/<c>LabelAr</c>.</para>
///
/// <para>دَوالّ نَقِيَّة بِلا قاعِدَة بَيانات لِتُختَبَر مُباشَرَةً.</para>
/// </summary>
public static class DealTurnView
{
    /// <summary>يُحَدِّد مَوقِع مُستَخدِم مِن أَطراف الصَّفقَة.</summary>
    public static DealSide SideOf(Guid userId, Guid initiatorId, Guid? counterpartyId)
    {
        if (userId != Guid.Empty && userId == initiatorId) return DealSide.Initiator;
        if (userId != Guid.Empty && counterpartyId is { } c && c == userId) return DealSide.Counterparty;
        return DealSide.Observer;
    }

    /// <summary>
    /// حالَة الدَور عِندَ مَرحَلَة مُعَيَّنَة. الفاعِل المُخَوَّل هو فاعِل
    /// <b>المَرحَلَة الحاليَّة</b> — نَفس القاعِدَة الَّتي يَفرِضُها
    /// <c>DealsService.AdvanceAsync</c>، فَلا تَفتَرِق الواجِهَة عَن
    /// المُحَرِّك.
    /// <para><b>وصارَ فاعِلَ المَرحَلَةِ التالِيَة — والقاعِدَةُ هي هي</b> (‏ADR-033 §٦‑ط، ‏2026-10-11؛
    /// ولا يُعادُ حَرفٌ فَوقَه): المُحَرِّكُ يَسأَلُ اليَومَ <c>DealsPolicy.RequiredActorToLeave</c>، فَتَسأَلُها
    /// الواجِهَةُ نَفسَها — وكانَت «الحالِيَّة» إزاحَةَ مَرحَلَةٍ تَقولُ لِلمُشتَري «دَورُكَ الآن: تَأكيد: حَجز».</para>
    /// </summary>
    public static DealTurn For(string pattern, DealStage stage, DealSide side)
        => For(pattern, stage, side, payMethod: null);

    /// <summary>نَفسُها بِوَعيِ طَريقَةِ الدَفع (‏ADR-033 §٦): التالي مِن
    /// <see cref="DealsPolicy.Next(string, DealStage, string?)"/>، فَلا تَعِدُ البِطاقَةُ
    /// مُشتَريَ نَقدٍ بِـ«تَأكيد: دَفع» ولا تُجلِسُه عِندَ مَرحَلَةٍ لا تَزورُها
    /// صَفقَتُه. والحِملُ الثُلاثِيُّ أَعلاه = <c>null</c> (الطَريقُ كامِلاً) فَلا
    /// مُستَهلِكٌ قَديمٌ تَغَيَّرَ جَوابُه.</summary>
    public static DealTurn For(string pattern, DealStage stage, DealSide side, string? payMethod)
    {
        var next  = DealsPolicy.Next(pattern, stage, payMethod);
        // مَن يُخرِجُ الصَفقَةَ مِن مَرحَلَتِها: فاعِلُ التالي — الدالَّةُ نَفسُها الَّتي يَفرِضُها
        // المُحَرِّك (‏ADR-033 §٦‑ط). وعِندَ آخِرِ مَرحَلَةٍ لا خُروج، فَيَبقى المِفتاحُ فاعِلَها هِيَ
        // كَما كانَ (`IsMine` كاذِبٌ هُناكَ أَيّاً كان) — فَسَطرُ الانتِظارِ لِصَفقَةٍ فَعّالَةٍ انتَهَت
        // مَراحِلُها (`classifieds`) لا يَتَغَيَّرُ حَرفاً.
        var actor = DealsPolicy.RequiredActorToLeave(pattern, stage, payMethod) ?? DealsPolicy.Actor(stage);

        var mine = next is not null && side switch
        {
            DealSide.Initiator    => actor is "initiator" or "either",
            DealSide.Counterparty => actor is "counterparty" or "either",
            _                     => false
        };

        return new DealTurn(mine, actor, next, next is null);
    }

    /// <summary>مِن الصَفقَةِ نَفسِها — المَوضِعُ الَّذي تَقرَؤُه الشاشَة، فَالنَمَطُ
    /// والمَرحَلَةُ وطَريقَةُ الدَفعِ مِن وَثيقَةٍ واحِدَة.</summary>
    public static DealTurn For(Deal deal, DealSide side)
    {
        var next = DealsPolicy.Next(deal);
        var stage = deal.Stage;
        var actor = DealsPolicy.RequiredActorToLeave(deal) ?? DealsPolicy.Actor(stage);
        var mine = next is not null && side switch
        {
            DealSide.Initiator    => actor is "initiator" or "either",
            DealSide.Counterparty => actor is "counterparty" or "either",
            _                     => false
        };
        return new DealTurn(mine, actor, next, next is null);
    }

    // ─── تَسمِيات الفاعِلين — مَفاتيح لا جُمَل ───────────────────────
    //
    // ‏ADR-001، الخِيار (د). كانَت هاتانِ الدالَّتانِ تُرجِعانِ **جُمَلاً
    // عَرَبِيَّة** (‏10 حَرفِيّات، ‏6 قيَم مُتَمايِزَة) — نَصٌّ يَراهُ
    // المُستَخدِم ولا يَبلُغُه **أَيُّ** عَدّاد: الطَبَقَة ٧ تَقرَأ
    // `.razor` وحدَها، ومَصرِفُ الـ`.cs` يَلتَقِط `Title=/Body=/Subject=`
    // فَقَط. أَي أَنّ الدَينَ كانَ خارِجَ كُلّ ميزان.
    //
    // **ولِماذا مِفتاحٌ لا حَقنُ `L`**: الدالَّةُ **ساكِنَة ونَقِيَّة**،
    // وحَقنُ مَنفَذٍ فيها يَجعَلُها تَعرِف الطَلَب والكوكي واللُغَة —
    // ثَلاثَةُ أَشياءَ لا شَأنَ لَها بِقَرار «مَن دَورُه». فَتَبقى
    // نَقِيَّةً وتُرجِع مِفتاحاً، ويَحُلُّه razor الَّذي يَملِك `L`
    // أَصلاً. القَرارُ هُنا، والكَلامُ في المَعجَم.
    //
    // **والمَجهولُ يَسقُطُ إلى نَفسِه**: `_ => actorKey` كَما كانَ —
    // ‏`L[x]` لِمِفتاحٍ خارِجَ القامُوس يُرجِع `x` حَرفاً، فَالسُلوكُ
    // عِندَ فاعِلٍ غَير مَعروف لَم يَتَبَدَّل بايتاً.

    /// <summary>مِفتاحُ تَسمِيَةِ الفاعِل بِلا مَنظور — لِشَرح التَدَفُّق
    /// العامّ.</summary>
    public static string ActorLabelKey(string actorKey) => actorKey switch
    {
        "initiator"    => "deals.actor.initiator",
        "counterparty" => "deals.actor.counterparty",
        "either"       => "deals.actor.either",
        "platform"     => "deals.actor.platform",
        _              => actorKey
    };

    /// <summary>مِفتاحُ تَسمِيَةِ الفاعِل مِن مَنظور المُشاهِد — «أَنتَ»
    /// حينَ يَنطَبِق، وَإلّا «الطَّرَف الآخَر».</summary>
    public static string ActorLabelKey(string actorKey, DealSide side) => (actorKey, side) switch
    {
        ("platform", _)                          => "deals.actor.platform",
        (_, DealSide.Observer)                   => ActorLabelKey(actorKey),
        ("either", _)                            => "deals.actor.you_or_other",
        ("initiator", DealSide.Initiator)        => "deals.actor.you",
        ("counterparty", DealSide.Counterparty)  => "deals.actor.you",
        ("initiator", DealSide.Counterparty)     => "deals.actor.counterparty",
        ("counterparty", DealSide.Initiator)     => "deals.actor.counterparty",
        _                                        => ActorLabelKey(actorKey)
    };
}
