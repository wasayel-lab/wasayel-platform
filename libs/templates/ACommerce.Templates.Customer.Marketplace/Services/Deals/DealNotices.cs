using ACommerce.Kit.Auth;
using ACommerce.Kit.Notifications;
using ACommerce.Platform.I18n;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Marten;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals;

/// <summary>
/// <para><b>إشعاراتُ الصَفقَةِ عَلى الأُنبوبِ القائِم</b> — وَثيقَةُ <see cref="Notification"/>
/// ثُمَّ جَرَسُ <c>unread_changed</c> ثُمَّ الدَفعُ الفَوريُّ، بِحَرفِ ما تَفعَلُه نُقطَتا
/// <c>chats/{id}/send</c> و<c>offers/{id}/accept</c> (‏<c>offer_accepted</c>) في
/// <c>MarketplaceTemplateExtensions</c> (القاعِدَة ٨: لا أُنبوبَ رابِع).</para>
///
/// <para><b>المَقيسُ قَبلَه</b> (موجَزُ الفَجَوات P1-5؛ مُثَبَّتٌ في
/// <c>DealCashPathCharacterizationTests</c> ‏5554975): <c>/checkout/submit</c> يُنشِئُ
/// الصَفقَةَ ويَحذِفُ السَلَّةَ ويَحفَظُ — بِصِفرِ <c>Notification</c>/<c>NudgeAsync</c>/
/// <c>push.</c>؛ و<c>/accept</c> كَذلك؛ و<c>Notifications.razor</c> يَرسُمُ أَيقونَةً
/// لِنَوعَي <c>deal</c> و<c>deal_advanced</c> <b>بِصِفرِ مُنتِج</b>؛ وتَعليقُ <c>Deal.cs</c>
/// كانَ يَقول «إِشعار الأَطراف يَخرُج تِلقائيّاً» بِلا كود. فَالبائِعُ لا يَعلَمُ أَنّ طَلَباً
/// وَصَلَ إلّا إن فَتَحَ «صَفقات» بِنَفسِه، والمُشتَري لا يَعلَمُ أَنّ طَلَبَه قُبِل
/// (القاعِدَة ١٢).</para>
///
/// <para><b>ولِماذا خِدمَةٌ لا أَسطُرٌ في النُقطَة</b>: جِسمُ النُقطَةِ مُثَبَّتُ السَقف
/// (<c>EndpointBodyBleedTests</c>)، والتَركيبُ هُنا <b>دَوالُّ نَقِيَّةٌ</b>
/// (<see cref="NewDealFor"/>، <see cref="AcceptedFor"/>) تُقاسُ بِلا قاعِدَة؛ والأُنبوبُ
/// نَفسُه (<see cref="NotifyNewDealsAsync"/>، <see cref="NotifyAcceptedAsync"/>) يُقاسُ
/// حَيّاً عَلى Postgres. والنُصوصُ مِن القامُوس (القاعِدَة ١١) وتَحمِلُ عُنوانَ الإعلانِ
/// والمَبلَغ. ومالِكُ الإعلانِ يُقرَأُ مِن <c>Refs[listing_owner]</c> بِالدالَّةِ الواحِدَة
/// <see cref="DealAcceptAuthorization.OwnerIdOf"/> — فَصَفقَةٌ بِلا مالِكٍ لا تُشعِرُ أَحَداً.</para>
///
/// <para><b>والنَوعانِ هُما ما تَعرِفُه شاشَةُ الإشعاراتِ أَصلاً</b>: <c>deal</c> لِلطَلَبِ
/// الجَديد، و<c>deal_advanced</c> لِقَبولِه — فَالأَيقونَةُ اليَتيمَةُ صارَ لَها مُنتِج. <b>وثالِثٌ
/// ‏2026-10-11</b>: <c>deal_cancelled</c> حينَ يُلغي غَيرُ المُشتَري طَلَبَه (نُقطَةُ <c>/cancel</c>)،
/// أُضيفَ إلى مِفتاحِ الأَيقونَةِ نَفسِه في الشاشَة.</para>
/// </summary>
public sealed class DealNotices
{
    /// <summary>طَلَبٌ جَديدٌ وَصَلَ مالِكَ الإعلان.</summary>
    public const string NewDealType = "deal";

    /// <summary>قَبِلَ البائِعُ طَلَبَ المُشتَري.</summary>
    public const string AcceptedType = "deal_advanced";

    /// <summary>أَلغى غَيرُ المُشتَري طَلَبَه — البائِعُ المَربوطُ يَرفُضُه عِندَ <c>Offered</c> أَو
    /// يُلغيه بَعدَها (‏ADR-033 §٦‑ج مُلحَقاً، ‏2026-10-11). نَوعٌ ثالِثٌ تَرسُمُه شاشَةُ الإشعاراتِ
    /// بِأَيقونَةِ النَوعَينِ الأَوَّلَين.</summary>
    public const string CancelledType = "deal_cancelled";

    /// <summary>دَفَعَ المُشتَري ثَمَنَ الطَلَبِ عِندَ بَوّابَةِ المَتجَرِ وثَبَتَ الدَفعُ مِن الخادِم (‏ADR-032 الخُطوَة 10، تَيّارُ S9، ‏2026-10-12)
    /// — نَوعٌ رابِعٌ تَرسُمُه شاشَةُ الإشعاراتِ بِأَيقونَةِ الثَلاثَةِ الأُولى.</summary>
    public const string PaidType = "deal_paid";

    private readonly IDocumentStore _store;
    private readonly IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> _hub;
    private readonly WebPushService _push;
    private readonly IEmailOtpChannel? _email;
    private readonly ILogger<DealNotices>? _log;
    private readonly Features.FeatureDispatchService? _dispatch;

    /// <param name="email">(‏2026-10-30، تَدقيقُ الموجَة ١١ CO3 — ولا يُعادُ حَرفٌ فَوقَه) قَناةُ البَريدِ إن سُجِّلَت — بَريدُ صاحِبِ المَتجَرِ بِما عَلَيه
    /// (<see cref="NotifyStoreOwnerAsync(string, Deal, OwnerAction, L, CancellationToken)"/>)؛ وغِيابُها لا يُغَيِّرُ شَيئاً مِمّا سِواه.</param>
    /// <param name="log">سَطرُ اللوغِ حينَ يَفشَلُ البَريد — والإشعارُ قَد كُتِب.</param>
    public DealNotices(
        IDocumentStore store,
        IHubContext<ACommerce.Kit.Realtime.Server.RealtimeHub> hub,
        WebPushService push,
        IEmailOtpChannel? email = null,
        ILogger<DealNotices>? log = null,
        Features.FeatureDispatchService? dispatch = null)
    {
        _store = store;
        _hub = hub;
        _push = push;
        _email = email;
        _log = log;
        _dispatch = dispatch;
    }

    // ─── التَركيب — نَقِيٌّ ───────────────────────────────────────────────

    /// <summary>إشعارُ مالِكِ الإعلانِ بِطَلَبٍ جَديد — عُنوانُ الإعلانِ والمَبلَغُ في المَتن.</summary>
    public static Notification NewDealFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = NewDealType,
        Title = l["notifications.deal_new.title"],
        Body = l.Format("notifications.deal_new.body", deal.ListingTitle, deal.AmountSar),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    /// <summary>مَن يُشعَرُ بِالطَلَبِ الجَديد: مالِكُ الإعلانِ — <b>ما لَم يَكُن هو المُشتَري</b> (‏2026-10-11،
    /// مُراجَعَةُ الموجَةِ الثانِيَةِ الرابِعَة): نَصُّه «افتَح الصَّفقَة لِقَبولِه» والقَبولُ يَرُدُّه بِـ
    /// <see cref="DealAcceptAuthorization.ActorIsInitiator"/> — بابٌ لا يُفتَحُ لَه. و<c>null</c> لِصَفقَةٍ بِلا مالِك.</summary>
    public static Guid? NewDealRecipient(Deal deal)
        => DealAcceptAuthorization.OwnerIdOf(deal) is { } owner && owner != deal.InitiatorId ? owner : null;

    /// <summary>مَتنُ الدَفعِ الفَوريِّ لِلطَلَبِ الجَديد — أَقصَرُ مِن مَتنِ الوَثيقَة.</summary>
    public static string NewDealPushBody(Deal deal, L l)
        => l.Format("notifications.deal_new.push_body", deal.ListingTitle, deal.AmountSar);

    /// <summary>إشعارُ المُشتَري (المُبادِر) بِقَبولِ البائِعِ — عَلى نَسَقِ <c>offer_accepted</c>.</summary>
    public static Notification AcceptedFor(string slug, Deal deal, string acceptorName, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = deal.InitiatorId,
        Type = AcceptedType,
        Title = l["notifications.deal_accepted.title"],
        Body = l.Format("notifications.deal_accepted.body", acceptorName, deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string AcceptedPushBody(Deal deal, string acceptorName, L l)
        => l.Format("notifications.deal_accepted.push_body", acceptorName, deal.ListingTitle);

    /// <summary>إشعارُ المُشتَري (المُبادِر) بِأَنّ غَيرَه أَلغى طَلَبَه — بِاسمِ المُلغي وعُنوانِ الإعلان.</summary>
    public static Notification CancelledFor(string slug, Deal deal, string cancellerName, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = deal.InitiatorId,
        Type = CancelledType,
        Title = l["notifications.deal_cancelled.title"],
        Body = l.Format("notifications.deal_cancelled.body", cancellerName, deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string CancelledPushBody(Deal deal, string cancellerName, L l)
        => l.Format("notifications.deal_cancelled.push_body", cancellerName, deal.ListingTitle);

    /// <summary>
    /// <para><b>إشعارُ المُشتَري بِأَنّ إدارَةَ المَتجَرِ أَلغَت طَلَبَه — مِن الاستوديو</b> (‏2026-10-13، مُراجَعَةُ المَوجَة 3a — G4 (iii)؛
    /// ‏ADR-036 §١٢‑٣). نَوعُه نَوعُ الإلغاءِ وأَيقونَتُه، ونَصُّه غَيرُ نَصِّ <see cref="CancelledFor"/>: ذاكَ «أَلغى البائِعُ طَلَبَكَ» بِاسمِ المُلغي،
    /// ومالِكُ المَتجَرِ في الاستوديو لَيسَ بائِعَ الطَلَبِ في مَتجَرٍ مُتَعَدِّدِ البائِعين — ولا يُكتَبُ اسمُه الشَخصِيُّ في إشعارِ مُشتَرٍ لا يَعرِفُه.</para>
    /// </summary>
    public static Notification CancelledByStoreFor(string slug, Deal deal, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = deal.InitiatorId,
        Type = CancelledType,
        Title = l["notifications.deal_cancelled_by_store.title"],
        Body = l.Format("notifications.deal_cancelled_by_store.body", deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string CancelledByStorePushBody(Deal deal, L l)
        => l.Format("notifications.deal_cancelled_by_store.push_body", deal.ListingTitle);

    /// <summary>
    /// <para><b>إشعارُ المُشتَري بِأَنّ المَنصَّةَ أَلغَت طَلَبَه لِأَنّ البائِعَ أَغلَقَ حِسابَه</b> (‏2026-11-04، الموجَة ١٢ G1 · ٢، مُراجَعَةُ <c>f4e1296</c>؛ تَوصيفُه
    /// <c>6610358</c>): بابُ الحَذفِ يُلغي العَرضَ الوارِدَ الَّذي لَم يَقبَلْه أَحَدٌ بِمُلغٍ هُوَ المَنصَّة (<c>AccountErasure.ClosingCanceller</c>) وسَبَبٍ يَقولُ ذلك
    /// (<c>account.delete.cancel_reason</c>) — وكانَ يُخبِرُ المُشتَريَ بِـ<see cref="CancelledFor"/> بِاسمِ «حِسابٌ مَحذوف»: «أَلغى البائِعُ طَلَبَكَ» و«حِسابٌ مَحذوف أَلغى
    /// طَلَبَكَ» وصَفحَةُ الصَفقَةِ تَقولُ المَنصَّة. فَنَصُّه نَسَقُ <see cref="PaymentExpiredFor"/>: لا يُسَمّي مُلغياً، ويَقولُ السَبَبَ كَما يَقولُه سَطرُ الصَفقَة.</para>
    /// </summary>
    public static Notification ClosedByErasureFor(string slug, Deal deal, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = deal.InitiatorId,
        Type = CancelledType,
        Title = l["account.delete.closed_notice_title"],
        Body = l.Format("account.delete.closed_notice_body", deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string ClosedByErasurePushBody(Deal deal, L l)
        => l.Format("account.delete.closed_notice_push", deal.ListingTitle);

    /// <summary>
    /// <para><b>إشعارُ المُشتَري بِأَنّ مُهلَةَ دَفعِ طَلَبِه انتَهَت فَأُلغِيَ</b> (‏2026-10-29، قَرارُ المالِك د5 (٤): «ويُخبَر المشتري وكل بائع فيه»): نَوعُه نَوعُ الإلغاء،
    /// ونَصُّه لا يُسَمّي مُلغياً — المَنصَّةُ أَلغَتهُ بِالمُهلَة — ويَقولُ المُدَّةَ مِن ثابِتِها (<see cref="GatewayPayments.InvoiceLifetime"/>، القاعِدَة ١٦) وأَن لا خَصم.</para>
    /// </summary>
    public static Notification PaymentExpiredFor(string slug, Deal deal, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = deal.InitiatorId,
        Type = CancelledType,
        Title = l["notifications.deal_payment_expired.title"],
        Body = l.Format("notifications.deal_payment_expired.body", deal.ListingTitle, (int)GatewayPayments.InvoiceLifetime.TotalHours),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string PaymentExpiredPushBody(Deal deal, L l)
        => l.Format("notifications.deal_payment_expired.push_body", deal.ListingTitle);

    /// <summary>
    /// <para><b>إشعارُ المُشتَري بِأَنّ إدارَةَ المَتجَرِ قَبِلَت طَلَبَه</b> (‏2026-10-24، تَدقيقُ الإطلاق brief-P1a-1): المَسارُ الإداريُّ في الاستوديو يُخرِجُ
    /// <c>Offered</c> إلى <c>Booked</c> بِهُوِيَّةِ الطَرَف — قَبولٌ بِمِعيارِ <see cref="IsAcceptance"/> — وكانَ صامِتاً (تَوصيفُه <c>727bc9f</c>). نَوعُه نَوعُ القَبولِ
    /// وأَيقونَتُه، ونَصُّه نَسَقُ <see cref="CancelledByStoreFor"/>: «إدارَةُ المَتجَر» لا اسمٌ شَخصِيٌّ لِمالِكٍ لا يَعرِفُه المُشتَري.</para>
    /// </summary>
    public static Notification AcceptedByStoreFor(string slug, Deal deal, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = deal.InitiatorId,
        Type = AcceptedType,
        Title = l["notifications.deal_accepted_by_store.title"],
        Body = l.Format("notifications.deal_accepted_by_store.body", deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string AcceptedByStorePushBody(Deal deal, L l)
        => l.Format("notifications.deal_accepted_by_store.push_body", deal.ListingTitle);

    /// <summary>
    /// <para><b>أَقَبِلَ هذا التَقَدُّمُ الطَلَب؟</b> — نَجَحَ، وآخِرُ سَطرٍ في سِجِلِّ الصَفقَةِ الَّتي أَعادَها انتِقالٌ مِن <c>Offered</c> (‏2026-10-13،
    /// مُراجَعَةُ المَوجَة 3a — G4 (iii)). بابُ التَقَدُّمِ العامُّ يُخرِجُ <c>Offered</c> إلى <c>Booked</c> بِفاعِلِها — الطَرَفِ المُقابِل — فَهو قَبولٌ
    /// بِغَيرِ <c>/accept</c> (‏ADR-033 §٦‑ط‑٤: «يُعادِلُ القَبولَ بِلا إشعارِ المُشتَري»)؛ ومُستَهلِكُه نُقطَةُ التَقَدُّمِ في الـAPI. دالَّةٌ نَقِيَّة.</para>
    /// </summary>
    public static bool IsAcceptance(DealAdvanceResult res)
        => res.Ok && res.Deal is { Timeline.Count: > 0 } d
           && d.Timeline[^1] is { Action: "advanced", StageBefore: DealStage.Offered };

    /// <summary>إشعارُ مالِكِ الإعلانِ بِأَنّ ثَمَنَ الطَلَبِ دُفِعَ عِندَ بَوّابَةِ المَتجَر — عُنوانُ الإعلانِ والمَبلَغُ في المَتن.
    /// والمُستَلِمُ مَن يُستَلِمُ الطَلَبَ الجَديدَ نَفسُه (<see cref="NewDealRecipient"/>).</summary>
    public static Notification PaidFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = PaidType,
        Title = l["notifications.deal_paid.title"],
        Body = l.Format("notifications.deal_paid.body", deal.ListingTitle, deal.AmountSar),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string PaidPushBody(Deal deal, L l)
        => l.Format("notifications.deal_paid.push_body", deal.ListingTitle, deal.AmountSar);

    /// <summary>
    /// <para><b>مَن يُشعَرُ بِالدَفع</b>: مُستَلِمُ الطَلَبِ الجَديدِ نَفسُه (<see cref="NewDealRecipient"/>) — <b>ما دامَت الصَفقَةُ قائِمَة</b>
    /// (‏2026-10-12، مُراجَعَةُ تَيّارِ S9 الأولى). نَصُّه «دَفَعَ المُشتَري ثَمَنَ طَلَبِه ✓ … افتَحِ الصَّفقَة لِمُتابَعَتِها»، وصَفقَةٌ مُلغاةٌ أَو في
    /// نِزاعٍ لا يُتابِعُها بائِعُها — وكانَ دَفعٌ وَقَعَ عَلى طَلَبٍ أَلغاه البائِعُ نَفسُه يُبَشَّرُ بِه بِعَلامَةِ ✓. ودَفعُ المُلغاةِ مَكتوبٌ عَلَيها
    /// بِسَطرِ «استِرجاعُه مُستَحَقٌّ عِندَ بَوّابَةِ المَتجَر» يَراهُ صاحِبُ المَتجَرِ في سِجِلِّها. و<c>null</c> لِما سِوى ذلك.</para>
    /// </summary>
    /// <remarks>(‏2026-10-30، تَدقيقُ الموجَة ١١ C-PAY-3 — ولا يُعادُ حَرفٌ فَوقَه: «أَو في نِزاعٍ لا يُتابِعُها بائِعُها» كُتِبَ قَبلَ د38 — والنِزاعُ اليَومَ يُحسَمُ
    /// بِالاستِئناف، فَالصَفقَةُ تَعودُ قائِمَةً ويُتابِعُها بائِعُها. فَالدَفعُ الَّذي سُجِّلَ أَثناءَ النِزاعِ لا يَبتلِعُه هذا الحُكم: يُخبَرُ بِه البائِعُ لَحظَةَ الاستِئنافِ
    /// (<see cref="PaidDuringDispute"/> في <see cref="NotifyDisputeResolvedAsync"/>)، ويَبقى هذا الحُكمُ لِلمُلغاةِ ولِما هي في نِزاعٍ الآن.)</remarks>
    public static Guid? PaidRecipient(Deal deal) => deal.Status == DealStatus.Active ? NewDealRecipient(deal) : null;

    /// <summary>
    /// <para><b>أَسُجِّلَ دَفعُ هذِه الصَفقَةِ وهي في نِزاعِها الأَخير؟ — دالَّةٌ نَقِيَّة</b> (‏2026-10-30، تَدقيقُ الموجَة ١١ C-PAY-3): قَبَضَتها بَوّابَةُ المَتجَرِ نَفسُها
    /// (<see cref="GatewayPayments.CollectedByGateway"/>)، وآخِرُ سَطرِ <see cref="DealEvent.GatewayPaid"/> بَعدَ آخِرِ سَطرِ <c>disputed</c> — فَيَومَ كُتِبَ الدَفعُ تَجاوَزَ
    /// <see cref="NotifyPaidAsync"/> بائِعَها (<see cref="PaidRecipient"/>). ودَفعٌ قَبلَ النِزاعِ أُخبِرَ بِه يَومَها؛ ونِزاعٌ ثانٍ بَعدَ استِئنافٍ أَخبَرَ لا يُعيدُه.</para>
    /// </summary>
    public static bool PaidDuringDispute(Deal deal)
    {
        if (!GatewayPayments.CollectedByGateway(deal)) return false;
        var paid = deal.Timeline.FindLastIndex(e => e.Action == DealEvent.GatewayPaid);
        var disputed = deal.Timeline.FindLastIndex(e => e.Action == "disputed");
        return disputed >= 0 && paid > disputed;
    }

    /// <summary>مَن يُشعَرُ بِالإلغاء: المُشتَري، ما لَم يَكُن هُوَ المُلغي — فَمَن يُلغي طَلَبَه لا
    /// يُخبَرُ بِما فَعَلَه.</summary>
    public static bool TellsTheBuyer(Deal deal, Guid cancellerId) => cancellerId != deal.InitiatorId;

    /// <summary>
    /// <para><b>مَن يُخبَرُ مِن جِهَةِ البائِعِ بِالإلغاء</b> (‏2026-10-29، قَرارُ المالِك د8 «أ»: «إشعارٌ واحِدٌ لِلبائِعِ حينَ يُلغى طَلَبٌ عِندَه، أَيّاً كانَ
    /// مَن أَلغاه وأَيّاً كانَ المَسار، ما لَم يَكُن هُوَ المُلغي»): مُستَلِمُ الطَلَبِ الجَديدِ نَفسُه (<see cref="NewDealRecipient"/>) — مالِكُ الإعلانِ ما لَم
    /// يَكُن المُشتَري — <b>ما لَم يَكُن هُوَ المُلغي</b>. و<c>null</c> لِما سِوى ذلك: صَفقَةٌ بِلا مالِك (بَذرَةُ الاستوديو)، أَو بائِعٌ أَلغى بِنَفسِه.
    /// كانَ كُلُّ إشعارِ إلغاءٍ يُخاطِبُ المُشتَري وَحدَه (تَوصيفُه <c>05e2e13</c>)، فَيُجَهِّزُ البائِعُ طَلَباً أَلغاه المُشتَري أَو إدارَةُ المَتجَر.</para>
    /// </summary>
    public static Guid? VendorToTell(Deal deal, Guid cancellerId)
        => NewDealRecipient(deal) is { } vendor && vendor != cancellerId ? vendor : null;

    /// <summary>
    /// <para><b>أَصاحِبُ الاستوديو وهذا العُضوُ شَخصٌ واحِد؟ — دالَّةٌ نَقِيَّة</b> (‏2026-10-30، تَدقيقُ الموجَة ١١ CO4): الهُوِيَّتانِ مُنفَصِلَتانِ في الكود —
    /// <see cref="TenantAdminGuard"/> يَقبَلُ <c>Tenant.OwnerUserId == StudioUser.Id</c> أَو عُضواً بِـ<c>tenant.manage</c> ولا يَربِطُهُما — فَالصِلَةُ <b>الوَسيلَة</b>:
    /// هاتِفٌ يَدخُلُ بِه الاستوديو (<see cref="StudioUser.Phone"/>، يُخَزَّنُ بَعدَ رَمزِه) هُوَ هاتِفُ العُضوِ المُتَحَقَّقُ مِنه بِرَقَمِه لا بِكِتابَتِه
    /// (<see cref="PhoneNumber.Canonical"/>)، أَو بَريدٌ كَذلِك (<see cref="EmailAddress.Normalize"/>). وسيلَةٌ لَم يَتَحَقَّق مِنها العُضوُ لا تَربِطُ — يَكتُبُها مَن شاء.</para>
    /// </summary>
    public static bool SamePerson(StudioUser? studio, User? member)
        => studio is not null && member is not null
        && ((member.PhoneVerified && !string.IsNullOrWhiteSpace(studio.Phone) && !string.IsNullOrWhiteSpace(member.Phone)
                && PhoneNumber.Canonical(studio.Phone) == PhoneNumber.Canonical(member.Phone))
            || (member.EmailVerified && !string.IsNullOrWhiteSpace(studio.Email) && !string.IsNullOrWhiteSpace(member.Email)
                && EmailAddress.Normalize(studio.Email) == EmailAddress.Normalize(member.Email)));

    /// <summary>إشعارُ البائِعِ بِأَنّ طَلَباً عِندَه أُلغِيَ — بِنَوعِ الإلغاءِ وأَيقونَتِه، وعُنوانُ الإعلانِ في المَتن، ولا اسمَ لِلمُلغي: النَصُّ واحِدٌ لِكُلِّ
    /// مَسارٍ (المُشتَري، والاستوديو، ومِفتاحُ الربط) فَلا يُكتَبُ اسمٌ شَخصِيٌّ لِمالِكِ مَتجَرٍ في إشعارِ بائِع.</summary>
    public static Notification CancelledToVendorFor(string slug, Deal deal, Guid vendorId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = vendorId,
        Type = CancelledType,
        Title = l["notifications.deal_cancelled_for_vendor.title"],
        Body = l.Format("notifications.deal_cancelled_for_vendor.body", deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string CancelledToVendorPushBody(Deal deal, L l)
        => l.Format("notifications.deal_cancelled_for_vendor.push_body", deal.ListingTitle);

    // ─── صاحِبُ المَتجَر — ما عَلَيه أَن يَفعَلَه في لَوحَةِ ميسر (‏2026-10-29، قَرارُ المالِك د3 «د») ───────────────

    /// <summary>ما يُخبَرُ بِه صاحِبُ المَتجَرِ عَن صَفقَة — مَعجَمٌ مُغلَق: استِرجاعٌ مُستَحَقٌّ، أَو فاتورَةٌ تَعَذَّرَ إلغاؤها.
    /// (‏2026-10-29، قَرارُ المالِك د38 (٢)؛ مُراجَعَةُ تَيّارِ S5 الأولى — ولا يُعادُ حَرفٌ فَوقَه: وثالِثُها رَدٌّ نَقدِيٌّ مُستَحَقٌّ عَلى البائِع — <see cref="DealEvent.CashRefundDue"/>.)</summary>
    /// <remarks>(‏2026-10-30، تَدقيقُ الموجَة ١١ CO2 — ولا يُعادُ حَرفٌ فَوقَه: ورابِعُها إلغاءُ مُهلَةٍ يَئِسَ مِنه المُعالِج — <see cref="ExpiryFailedFor"/>؛ لا يَقرَؤُه
    /// <see cref="OwnerActionOf"/> مِن السِجِلّ — لا سَطرَ يُكتَبُ عَلى صَفقَةٍ لَم تُكتَب — بَل يُسَمّيه المُنادي، <see cref="NotifyStoreOwnerAsync(string, Deal, OwnerAction, L, CancellationToken)"/>.)</remarks>
    /// <remarks>(‏2026-11-04، الموجَة ١٢ G1 · ٤ — XS-2؛ ولا يُعادُ حَرفٌ فَوقَه: وخامِسُها طَلَبُ استِرجاعٍ بائِعُه أَغلَقَ حِسابَه — <see cref="ReturnVendorGoneFor"/>؛ يُسَمّيه
    /// <see cref="NotifyReturnRequestedAsync"/> كَما يُسَمّي المُنادي <see cref="OwnerAction.ExpiryFailed"/>.)</remarks>
    /// <remarks>(‏2026-11-05، الموجَة ١٢ G1b — مُراجَعَةُ الإصلاح ١، G1b-R1-2؛ ولا يُعادُ حَرفٌ فَوقَه: وسادِسُها طَلَبُ استِرجاعٍ عَلى صَفقَةٍ صاحِبُ المَتجَرِ طَرَفُها — قَبِلَها مِن
    /// الاستوديو — <see cref="ReturnToOwnerFor"/>؛ يُسَمّيه <see cref="NotifyReturnRequestedAsync"/>.)</remarks>
    public enum OwnerAction { RefundDue, InvoiceLeftOpen, CashRefundDue, ExpiryFailed, ReturnVendorGone, ReturnToOwner }

    /// <summary>
    /// <para><b>ما عَلى صاحِبِ المَتجَرِ أَن يَفعَلَه في هذِه الصَفقَة الآن</b> — آخِرُ سَطرٍ مِن السَطرَينِ في سِجِلِّها: <see cref="DealEvent.GatewayRefundDue"/> لِصَفقَةٍ مُلغاة
    /// (المالُ عِندَ المَتجَرِ ويُستَرجَعُ مِن لَوحَةِ ميسر)، أَو <see cref="DealEvent.GatewayInvoiceLeftOpen"/> (فاتورَةٌ قَد تُدفَعُ فَتُلغى مِن اللَوحَة). والآخِرُ لا الأَوَّل:
    /// فاتورَةٌ تَعَذَّرَ إلغاؤها ثُمَّ دَفَعَها المُشتَري صارَ عَلَيها استِرجاع. و<c>null</c> لِما سِواهُما. دالَّةٌ نَقِيَّة.</para>
    /// </summary>
    public static OwnerAction? OwnerActionOf(Deal deal)
    {
        for (var i = deal.Timeline.Count - 1; i >= 0; i--)
        {
            if (deal.Timeline[i].Action == DealEvent.GatewayRefundDue && deal.Status == DealStatus.Cancelled) return OwnerAction.RefundDue;
            if (deal.Timeline[i].Action == DealEvent.GatewayInvoiceLeftOpen) return OwnerAction.InvoiceLeftOpen;
            // (‏2026-10-29، قَرارُ المالِك د38 (٢) — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه): ونَقدٌ قُبِضَ عَن صَفقَةٍ مُلغاة — صاحِبُ المَتجَرِ يُتابِعُ رَدَّه مَعَ البائِع.
            if (deal.Timeline[i].Action == DealEvent.CashRefundDue && deal.Status == DealStatus.Cancelled) return OwnerAction.CashRefundDue;
        }
        return null;
    }

    /// <summary>مَن يُخبَرُ مِن جِهَةِ المَتجَر: صاحِبُه <c>Tenant.OwnerUserId</c> — مَن رَبَطَ مِفتاحَ ميسر في الاستوديو ولِلوَحَتِه يُحالُ الفِعل — و<c>null</c> لِمَتجَرٍ
    /// بِلا مالِكٍ مُعَيَّن.</summary>
    public static Guid? StoreOwnerOf(ACommerce.Kit.Tenants.Tenant? tenant)
        => tenant is { OwnerUserId: var owner } && owner != Guid.Empty ? owner : null;

    /// <summary>إشعارُ صاحِبِ المَتجَرِ بِاستِرجاعٍ مُستَحَقّ — بِنَصِّ القَرارِ بِحَرفِه: «استرجاعٌ مستحقّ: أُلغي طلب على «{المنتج}» بعد دفع {المبلغ} {العملة} — استرجعه للمشتري
    /// من لوحة ميسر.» والمَبلَغُ مَبلَغُ الصَفقَةِ (سَطرُها في الفاتورَة) والعُملَةُ عُملَةُ الفاتورَةِ كَما ثَبَتَت (<see cref="DealsService.PaymentCurrencyRef"/>)، فَإن غابَت
    /// فَعُملَةُ إنشاءِ الفاتورَةِ نَفسُها (<see cref="ACommerce.Kit.Payments.MoyasarClient.Currency"/>). والرابِطُ صَفحَةُ الصَفقَةِ في الاستوديو.</summary>
    public static Notification RefundDueFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = CancelledType,
        Title = l["notifications.deal_refund_due.title"],
        Body = l.Format("notifications.deal_refund_due.body", deal.ListingTitle, deal.AmountSar, CurrencyOf(deal)),
        RelatedUrl = StudioDealUrl(slug, deal.Id),
        At = at,
    };

    /// <summary>إشعارُ صاحِبِ المَتجَرِ بِفاتورَةٍ تَعَذَّرَ إلغاؤها — بِنَصِّ القَرارِ بِحَرفِه: «تعذّر إلغاء فاتورة الطلب الملغى على «{المنتج}» عند ميسر — ألغِها من لوحة ميسر
    /// حتى لا تُدفع.»</summary>
    public static Notification InvoiceLeftOpenFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = CancelledType,
        Title = l["notifications.deal_invoice_left_open.title"],
        Body = l.Format("notifications.deal_invoice_left_open.body", deal.ListingTitle),
        RelatedUrl = StudioDealUrl(slug, deal.Id),
        At = at,
    };

    /// <summary>إشعارُ صاحِبِ المَتجَرِ بِرَدٍّ نَقدِيٍّ مُستَحَقّ (‏2026-10-29، قَرارُ المالِك د38 (٢) «إلغاء مع تسجيل استرجاع مستحقّ إن كانت مدفوعة»؛ مُراجَعَةُ تَيّارِ S5
    /// الأولى): أُلغِيَت صَفقَةٌ بَعدَ أَن قَبَضَ البائِعُ ثَمَنَها نَقداً عِندَ التَسليم — فَالرَدُّ عَلى البائِع، وصاحِبُ المَتجَرِ يُتابِعُه، ولا مالَ يَمُرُّ بِالمَنصَّة.
    /// المَبلَغُ مَبلَغُ الصَفقَةِ بِحَرفِ <c>notifications.deal_new.body</c> («ريال»)، ونَوعُه نَوعُ الإلغاءِ (نَسَقُ <see cref="RefundDueFor"/>)، والرابِطُ صَفحَتُها في الاستوديو.</summary>
    public static Notification CashRefundDueFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = CancelledType,
        Title = l["notifications.deal_cash_refund_due.title"],
        Body = l.Format("notifications.deal_cash_refund_due.body", deal.ListingTitle, deal.AmountSar),
        RelatedUrl = StudioDealUrl(slug, deal.Id),
        At = at,
    };

    /// <summary>إشعارُ صاحِبِ المَتجَرِ بِأَنّ المَنصَّةَ لَم تَستَطِع إلغاءَ طَلَبٍ انتَهَت مُهلَةُ دَفعِه (‏2026-10-30، تَدقيقُ الموجَة ١١ CO2): المُعالِجُ أَعادَ حَتّى يَئِسَ والرِسالَةُ في
    /// الرَسائِلِ الميتَة — فَالطَلَبُ قائِمٌ يَحجِزُ بائِعيه حَتّى يُلغيه هُوَ؛ والرابِطُ صَفحَتُه في الاستوديو. لا بَياناتِ مُشتَرٍ.</summary>
    public static Notification ExpiryFailedFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = CancelledType,
        Title = l["notifications.deal_expiry_failed.title"],
        Body = l.Format("notifications.deal_expiry_failed.body", deal.ListingTitle),
        RelatedUrl = StudioDealUrl(slug, deal.Id),
        At = at,
    };

    /// <summary>
    /// <para><b>بَريدُ صاحِبِ المَتجَرِ بِإشعارِه</b> (‏2026-10-30، تَدقيقُ الموجَة ١١ CO3): العُنوانُ اسمُ المَتجَرِ وعُنوانُ الإشعار، والمَتنُ مَتنُ الإشعارِ بِحَرفِه
    /// ثُمَّ المَتجَرُ والطَلَبُ وسَطرُ المال (مَبلَغُ الصَفقَةِ بِعُملَتِها — <see cref="CurrencyOf"/>) ثُمَّ صَفحَتُها في الاستوديو (<see cref="Notification.RelatedUrl"/>،
    /// <see cref="StudioDealUrl"/>). <b>مَساراً لا رابِطاً مُطلَقاً</b>: لا أَصلَ مُعَدّاً لِلمَنصَّة، وأَصلُ الطَلَبِ مِن تَرويسَةِ <c>Host</c> يَصنَعُه مَن يُرسِلُ الطَلَب
    /// (تَسميمُ رَوابِطِ البَريد) — وبَعضُ مُنادِيه رِسالَةٌ مُجَدوَلَةٌ لا طَلَبَ لَها. <b>ولا بَياناتِ مُشتَرٍ</b>: لا هاتِفَ ولا عُنوانَ ولا اسم — ما في الإشعارِ وَحدَه. دالَّةٌ نَقِيَّة.</para>
    /// </summary>
    public static (string Subject, string Text) OwnerEmailFor(string storeName, Deal deal, Notification notice, L l)
        => (l.Format("notifications.owner_email.subject", storeName, notice.Title),
            l.Format("notifications.owner_email.body", notice.Body, storeName, deal.ListingTitle, deal.AmountSar, CurrencyOf(deal), notice.RelatedUrl ?? ""));

    /// <summary>صَفحَةُ الصَفقَةِ في الاستوديو — رابِطُ إشعارَي صاحِبِ المَتجَرِ (<see cref="RefundDueFor"/>، <see cref="InvoiceLeftOpenFor"/>)، ومِنه بادِئَةُ ما يَرسُمُه
    /// قارِئُها (<see cref="OwnerNoticesOf"/>): كاتِبٌ وقارِئٌ بِتَعريفٍ واحِد.</summary>
    public static string StudioDealUrl(string slug, Guid dealId) => $"{StudioDealsPath(slug)}{dealId}";

    private static string StudioDealsPath(string slug) => $"/studio/apps/{slug}/deals/";

    /// <summary>
    /// <para><b>ما يَرسُمُه الاستوديو لِصاحِبِ المَتجَرِ مِن إشعاراتِه</b> (‏2026-10-29، مُراجَعَةُ تَيّارِ S3 الجَولَة ٢ — كُبرى عَلى <c>d85bc0f</c>؛ قَرارُ المالِك د3 (٢) «د»؛
    /// تَوصيفُه <c>63ad0de</c>): إشعارا <see cref="NotifyStoreOwnerAsync"/> يُكتَبانِ لِمُعَرِّفِه في الاستوديو (<see cref="StoreOwnerOf"/>) — ولا صَندوقَ في الواجِهَةِ يَقرَأُ
    /// ذلكَ المُعَرِّف. فَيَقرَؤُهُما في صَفحَةِ «العَمَلِيّات» بِالقارِئِ القائِمِ نَفسِه (<c>AccountQueries.NotificationsAsync</c>، القاعِدَة ٨) بِمُعَرِّفِ جَلسَةِ الاستوديو،
    /// وهذِه الدالَّةُ تُبقي مِنها ما رابِطُه صَفحَةُ صَفقَةٍ <b>في هذا المَتجَرِ</b> في الاستوديو — فَلا يُرسَمُ رابِطٌ غَيرُ ذلك — بِتَرتيبِ ما قَرَأ. دالَّةٌ نَقِيَّة.</para>
    /// </summary>
    public static IReadOnlyList<Notification> OwnerNoticesOf(IEnumerable<Notification>? mine, string slug)
        => (mine ?? Array.Empty<Notification>())
            .Where(n => n.RelatedUrl is { } url && url.StartsWith(StudioDealsPath(slug), StringComparison.Ordinal)
                && url.Length > StudioDealsPath(slug).Length)
            .ToList();

    // ─── شُحنَةٌ تَحتاجُ تَدَخُّلاً (‏2026-10-29، قَرارُ المالِك د9 (١) «أ») ───────────────

    /// <summary>
    /// <para><b>إشعارُ «شُحنَةٌ تَحتاجُ تَدَخُّلاً»</b> — أَبلَغَت OTO أَنّ الشُحنَةَ فُقِدَت أَو تَلِفَت أَو أُتلِفَت، ولَم يُغلَقِ الطَلَب: «ويُبلَّغ البائع وصاحب المتجر،
    /// وهما يقرّران الإلغاء أو التعويض أو إعادة الإرسال». المُستَلِمُ والرابِطُ مِن المُنادي — البائِعُ إلى صَفحَةِ الصَفقَة، وصاحِبُ المَتجَرِ إلى صَفحَتِها في
    /// الاستوديو (<see cref="StudioDealUrl"/>، فَيَقرَؤُه <see cref="OwnerNoticesOf"/>). <b>ونَوعُه نَوعُ الطَلَبِ الجَديد</b> (<see cref="NewDealType"/>): النَوعُ مِفتاحُ
    /// أَيقونَةٍ في شاشَةِ الإشعاراتِ لا غَير، و«deal» أَصلُ العائِلَة — فَلا نَوعَ خامِسَ ولا حَرفَ جَديداً في القارِئ.</para>
    /// </summary>
    public static Notification InterventionFor(string slug, Deal deal, Guid userId, string relatedUrl, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = NewDealType,
        Title = l["notifications.deal_needs_intervention.title"],
        Body = l.Format("notifications.deal_needs_intervention.body", deal.ListingTitle),
        RelatedUrl = relatedUrl,
        At = at,
    };

    // ─── نِزاعٌ حَسَمَه صاحِبُ المَتجَر (‏2026-10-29، قَرارُ المالِك د38 (٣) «أ»: «نعم، إشعار لكل طرف بالنتيجة») ───────────────

    /// <summary>
    /// <para><b>مَن يُخبَرُ بِحَسمِ النِزاع</b>: طَرَفا الصَفقَة — المُشتَري (<c>InitiatorId</c>) والطَرَفُ المُقابِلُ، أَو مالِكُ الإعلانِ حينَ لا طَرَفَ مُقابِل
    /// (<see cref="NewDealRecipient"/>) — بِلا تَكرار، <b>ما لَم يَكُن أَحَدُهُما صاحِبَ المَتجَرِ الَّذي حَسَم</b> (مَن قَرَّرَ لا يُخبَرُ بِما قَرَّر)، ولا مُعَرِّفٌ
    /// فارِغ. دالَّةٌ نَقِيَّة.</para>
    /// </summary>
    public static IReadOnlyList<Guid> DisputePartiesToTell(Deal deal, Guid resolverId)
    {
        var parties = new List<Guid>();
        foreach (var id in new[] { (Guid?)deal.InitiatorId, deal.CounterpartyId ?? NewDealRecipient(deal) })
            if (id is { } p && p != Guid.Empty && p != resolverId && !parties.Contains(p)) parties.Add(p);
        return parties;
    }

    /// <summary>إشعارُ طَرَفٍ بِأَنّ إدارَةَ المَتجَرِ حَسَمَت النِزاعَ عَلى صَفقَتِه <b>بِإلغائِها</b> — نَوعُه نَوعُ الإلغاءِ وأَيقونَتُه، والنَصُّ «إدارَةُ المَتجَر» لا اسمٌ
    /// شَخصِيٌّ (نَسَقُ <see cref="CancelledByStoreFor"/>)، والرابِطُ صَفحَةُ الصَفقَةِ لِلطَرَف.</summary>
    public static Notification DisputeCancelledFor(string slug, Deal deal, Guid userId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = CancelledType,
        Title = l["notifications.deal_dispute_cancelled.title"],
        Body = l.Format("notifications.deal_dispute_cancelled.body", deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    /// <summary>إشعارُ طَرَفٍ بِأَنّ إدارَةَ المَتجَرِ حَسَمَت النِزاعَ <b>بِاستِئنافِ الصَفقَةِ مِن مَرحَلَتِها</b> — بِاسمِ المَرحَلَة؛ ونَوعُه نَوعُ الطَلَبِ الجَديد
    /// (أَصلُ العائِلَة، نَسَقُ <see cref="InterventionFor"/>) فَلا نَوعَ جَديدَ في القارِئ.</summary>
    public static Notification DisputeResumedFor(string slug, Deal deal, Guid userId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = NewDealType,
        Title = l["notifications.deal_dispute_resumed.title"],
        Body = l.Format("notifications.deal_dispute_resumed.body", deal.ListingTitle, DealsPolicy.LabelAr(deal.Stage)),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    public static string DisputeResolvedPushBody(Deal deal, string outcome, L l)
        => outcome == DealDisputeResolution.Cancel
            ? l.Format("notifications.deal_dispute_cancelled.push_body", deal.ListingTitle)
            : l.Format("notifications.deal_dispute_resumed.push_body", deal.ListingTitle, DealsPolicy.LabelAr(deal.Stage));

    // ─── طَلَبُ استِرجاعٍ مِن المُشتَري (‏2026-10-29، قَرارُ المالِك د30 «١»: «الزرّ يُشعر البائع») ───────────────

    /// <summary>مَن يُخبَرُ بِطَلَبِ الاستِرجاع: بائِعُ الصَفقَة — طَرَفُها المُقابِل، أَو مالِكُ الإعلانِ حينَ لا طَرَف (<see cref="NewDealRecipient"/>) — ما لَم يَكُن
    /// هُوَ المُشتَري نَفسَه؛ و<c>null</c> لِما سِوى ذلك. دالَّةٌ نَقِيَّة.</summary>
    public static Guid? ReturnRecipient(Deal deal)
        => (deal.CounterpartyId ?? NewDealRecipient(deal)) is { } vendor && vendor != Guid.Empty && vendor != deal.InitiatorId ? vendor : null;

    /// <summary>إشعارُ البائِعِ بِأَنّ المُشتَري طَلَبَ استِرجاعَ سِلعَةٍ سُلِّمَت — عُنوانُ الإعلانِ في المَتن، ونَوعُه نَوعُ الطَلَبِ الجَديد (أَصلُ العائِلَة، فَلا نَوعَ
    /// جَديدَ في القارِئ)، والرابِطُ صَفحَةُ الصَفقَة. ولا مالَ يُذكَرُ: الرَدُّ والاستِردادُ بَينَهُما بِسِياسَةِ المَتجَر.</summary>
    public static Notification ReturnRequestedFor(string slug, Deal deal, Guid vendorId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = vendorId,
        Type = NewDealType,
        Title = l["notifications.deal_return_requested.title"],
        Body = l.Format("notifications.deal_return_requested.body", deal.ListingTitle),
        RelatedUrl = $"/{slug}/deals/{deal.Id}",
        At = at,
    };

    // ─── والبائِعُ أَغلَقَ حِسابَه (‏2026-11-04، الموجَة ١٢ G1 · ٤ — XS-2 + D-3 + B-3؛ تَوصيفُه 77b8471؛ «أ» P1/P2) ───────────────

    /// <summary>
    /// <para><b>إشعارُ صاحِبِ المَتجَرِ بِطَلَبِ استِرجاعٍ بائِعُه أَغلَقَ حِسابَه</b>: كانَ الإشعارُ الوَحيدُ يُكتَبُ في صُندوقِ المَمحُوّ — لا يَقرَؤُه أَحَد — والسِجِلُّ يَقولُ
    /// «أُخبِرَ البائِع» (د30 «الزرّ يُشعر البائع»). وصاحِبُ المَتجَرِ هُوَ مَن يُدَبِّرُ مَتجَرَه وسِياسَةَ استِرجاعِه (P2)، فَيُخبَرُ هُوَ بِالأُنبوبِ القائِم. نَوعُه نَوعُ الطَلَبِ الجَديد
    /// (نَسَقُ <see cref="ReturnRequestedFor"/>)، والرابِطُ صَفحَةُ الصَفقَةِ في الاستوديو (فَيَقرَؤُه <see cref="OwnerNoticesOf"/>)، ولا بَياناتِ مُشتَرٍ.</para>
    /// </summary>
    public static Notification ReturnVendorGoneFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = NewDealType,
        Title = l["notifications.deal_return_vendor_gone.title"],
        Body = l.Format("notifications.deal_return_vendor_gone.body", deal.ListingTitle),
        RelatedUrl = StudioDealUrl(slug, deal.Id),
        At = at,
    };

    /// <summary>
    /// <para><b>إشعارُ صاحِبِ المَتجَرِ بِطَلَبِ استِرجاعٍ عَلى صَفقَةٍ هُوَ طَرَفُها</b> (‏2026-11-05، الموجَة ١٢ G1b — مُراجَعَةُ الإصلاح ١، G1b-R1-2؛ تَوصيفُه <c>5741f59</c>):
    /// <c>/studio/apps/{slug}/deals/{id}/advance</c> يُعَيِّنُه الطَرَفَ المُقابِلَ بِمُعَرِّفِه في الاستوديو، ولا وَثيقَةَ لَه في المَتجَر — فَكانَ يُخبَرُ بِـ<see cref="ReturnVendorGoneFor"/>
    /// «بائِعُه أَغلَقَ حِسابَه» عَن نَفسِه. نَصٌّ مُحايِدٌ بِلا غِياب، ونَوعُه ورابِطُه نَوعُ أَخيه ورابِطُه (صَفحَةُ الصَفقَةِ في الاستوديو، فَيَقرَؤُه <see cref="OwnerNoticesOf"/>)، ولا بَياناتِ مُشتَرٍ.</para>
    /// </summary>
    public static Notification ReturnToOwnerFor(string slug, Deal deal, Guid ownerId, L l, DateTime at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = ownerId,
        Type = NewDealType,
        Title = l["notifications.deal_return_owner.title"],
        Body = l.Format("notifications.deal_return_owner.body", deal.ListingTitle),
        RelatedUrl = StudioDealUrl(slug, deal.Id),
        At = at,
    };

    /// <summary>مَرجِعُ «مَن أُخبِرَ بِطَلَبِ الاستِرجاع» — يُلحِقُه <see cref="NotifyReturnRequestedAsync"/> بِـ<see cref="DealsService.AttachRefAsync(string, Guid, string, string, CancellationToken)"/>
    /// حينَ لا يُخبَرُ البائِع، وقيمَتُه مِن مَعجَمٍ مُغلَقٍ واحِد (<see cref="ReturnToldValue"/>). وغِيابُه: أُخبِرَ البائِع.</summary>
    public const string ReturnToldRef = "return_told";

    /// <summary>أُخبِرَت إدارَةُ المَتجَر — البائِعُ أَغلَقَ حِسابَه.</summary>
    public const string ReturnToldStore = "store";

    /// <summary>‏(‏2026-11-05، G1b-R1-1) لَم يُخبَر أَحَد — البائِعُ أَغلَقَ حِسابَه ولا صاحِبَ مُعَيَّناً لِلمَتجَر (<see cref="StoreOwnerOf"/> فارِغ).</summary>
    public const string ReturnToldNobody = "nobody";

    /// <summary>‏(‏2026-11-05، G1b-R1-2) أُخبِرَت إدارَةُ المَتجَرِ وهي طَرَفُ الصَفقَة — صاحِبُ المَتجَرِ قَبِلَها مِن الاستوديو؛ لا غِيابَ لِأَحَد.</summary>
    public const string ReturnToldOwner = "owner";

    /// <summary>
    /// <para><b>مَن يُخبَرُ بِطَلَبِ الاستِرجاع — مَعجَمٌ مُغلَق</b> (‏2026-11-05، الموجَة ١٢ G1b — مُراجَعَةُ الإصلاح ١، G1b-R1-1؛ تَوصيفُه <c>d3d728a</c>): البائِع،
    /// أَو إدارَةُ المَتجَرِ حينَ أَغلَقَ البائِعُ حِسابَه، أَو لا أَحَدَ حينَ لا صاحِبَ مُعَيَّناً لِلمَتجَرِ أَيضاً. كانَ «البائِعُ الغائِبُ ⇐ إدارَةُ المَتجَر» قيمَةً واحِدَةً تُكتَبُ
    /// بَعدَ أَن يَنجَحَ إشعارُ صاحِبِ المَتجَر — فَفي مَتجَرٍ بِلا صاحِبٍ لا يُكتَبُ شَيءٌ ويَقولُ السِجِلُّ «أُخبِرَ البائِع»، والتَلميحُ يَعِدُ بِإدارَةٍ لا تُخبَر.</para>
    /// <para>‏(‏2026-11-05، G1b-R1-2؛ تَوصيفُه <c>5741f59</c>) <b>ورابِعُها <see cref="ReturnTold.Owner"/></b>: البائِعُ هُوَ صاحِبُ المَتجَرِ نَفسُه — طَرَفُها بِمُعَرِّفِه في الاستوديو،
    /// ولا وَثيقَةَ لَه في المَتجَر — فَكانَ يُقرَأُ «أَغلَقَ حِسابَه» ويُخبَرُ بِذلك عَن نَفسِه.</para>
    /// </summary>
    public enum ReturnTold { Vendor, Owner, Store, Nobody }

    /// <summary>القَرارُ الواحِد — يَسأَلُه الأُنبوبُ (<see cref="NotifyReturnRequestedAsync"/>) قَبلَ أَيِّ إشعار، وتَسأَلُه صَفحَةُ الصَفقَةِ لِلتَلميح، بِالمُدخَلَينِ أَنفُسِهِما:
    /// وَثيقَةُ البائِعِ الَّذي تُسَمّيه <see cref="ReturnRecipient"/>، وصاحِبُ المَتجَر (<see cref="StoreOwnerOf"/>). البائِعُ القائِمُ يُخبَر؛ والغائِبُ
    /// (<see cref="Identity.AccountErasure.PartnerGone"/>) ⇐ إدارَةُ المَتجَرِ إن كانَ لَه صاحِبٌ مُعَيَّن، وإلّا لا أَحَد. نَقِيَّة.
    /// <para>‏(‏2026-11-05، G1b-R1-2) <b>وصاحِبُ المَتجَرِ قَبلَ الغِياب</b>: بائِعٌ مُعَرِّفُه صاحِبُ المَتجَرِ ⇐ <see cref="ReturnTold.Owner"/> قَبلَ أَن يُسأَلَ <c>PartnerGone</c> —
    /// مُعَرِّفُ الاستوديو لا وَثيقَةَ لَه في المَتجَر، فَالسُؤالُ عَنه «غائِب» دائِماً.</para></summary>
    public static ReturnTold ReturnToldFor(Guid vendorId, ACommerce.Kit.Auth.User? vendor, Guid? storeOwner)
        => vendorId == storeOwner ? ReturnTold.Owner
            : !ACommerce.Templates.Customer.Marketplace.Services.Identity.AccountErasure.PartnerGone(vendor) ? ReturnTold.Vendor
            : storeOwner is null ? ReturnTold.Nobody : ReturnTold.Store;

    /// <summary>قيمَةُ <see cref="ReturnToldRef"/> لِما يُقَرِّرُه <see cref="ReturnToldFor"/> — و<c>null</c> لِلبائِع (غِيابُ المَرجِعِ كَما كانَ قَبلَه). نَقِيَّة.</summary>
    public static string? ReturnToldValue(ReturnTold told) => told switch
    {
        ReturnTold.Owner => ReturnToldOwner,
        ReturnTold.Store => ReturnToldStore,
        ReturnTold.Nobody => ReturnToldNobody,
        _ => null,
    };

    /// <summary>مَن أُخبِرَ بِطَلَبِ استِرجاعِ هذِه الصَفقَة — مِن مَرجِعِها؛ وغِيابُه أَو قيمَةٌ خارِجَ المَعجَمِ: البائِع (ما كُتِبَ قَبلَ المَرجِع). نَقِيَّة.</summary>
    public static ReturnTold ReturnToldOf(Deal deal)
        => !deal.Refs.TryGetValue(ReturnToldRef, out var told) ? ReturnTold.Vendor : told switch
        {
            ReturnToldOwner => ReturnTold.Owner,
            ReturnToldStore => ReturnTold.Store,
            ReturnToldNobody => ReturnTold.Nobody,
            _ => ReturnTold.Vendor,
        };

    /// <summary>لاحِقَةُ بَديلِ «إدارَةُ المَتجَر» في مَفاتيحِ عائِلَةِ الاستِرجاع (<see cref="ReturnKeys"/>).</summary>
    public const string StoreVariant = "_store";

    /// <summary>‏(‏2026-11-05، G1b-R1-1) لاحِقَةُ بَديلِ «لَم يُخبَر أَحَد» — ونَصُّه يُسَمّي البابَ الَّذي تُسَمّيه سِياسَةُ خُصوصِيَّةِ المَنصَّة: «التَواصُل».</summary>
    public const string NobodyVariant = "_nobody";

    /// <summary>‏(‏2026-11-05، G1b-R1-2) لاحِقَةُ بَديلِ «أُخبِرَت إدارَةُ المَتجَر» حينَ هي طَرَفُ الصَفقَة — بِلا «أَغلَقَ حِسابَه».</summary>
    public const string OwnerVariant = "_owner";

    /// <summary>مَفاتيحُ النُصوصِ الَّتي تَقولُ مَن يُخبَرُ بِطَلَبِ الاستِرجاع — ولِكُلٍّ بَديلاهُ بِـ<see cref="StoreVariant"/> و<see cref="NobodyVariant"/> في القامُوس
    /// (صَفٌّ يَعُدُّها ويَفشَلُ عَلى غائِب)؛ وثالِثُها بِـ<see cref="OwnerVariant"/> (‏2026-11-05، G1b-R1-2).</summary>
    public static readonly IReadOnlyList<string> ReturnKeys = new[]
    {
        "deals.detail.event_return_requested", "studio.deal.event_return_requested", "deals.detail.return_hint", "deals.detail.err_return_already_requested",
    };

    private static string? VariantOf(ReturnTold told) => told switch
    {
        ReturnTold.Owner => OwnerVariant,
        ReturnTold.Store => StoreVariant,
        ReturnTold.Nobody => NobodyVariant,
        _ => null,
    };

    /// <summary>مِفتاحٌ مِن عائِلَةِ الاستِرجاعِ بِبَديلِ مَن أُخبِر — ولِلبائِعِ ومِفتاحٍ مِن خارِجِها كَما هُوَ. نَقِيَّة.</summary>
    public static string ReturnKey(string key, ReturnTold told)
        => VariantOf(told) is { } variant && ReturnKeys.Contains(key, StringComparer.Ordinal) ? key + variant : key;

    /// <summary>تَسمِيَةُ سَطرِ «طَلَبَ المُشتَري الاستِرجاع» في سِجِلِّ الصَفقَةِ — لِلطَرَفِ (<paramref name="studio"/> = <c>false</c>) ولِلاستوديو — بِمَن أُخبِرَ فِعلاً
    /// (<see cref="ReturnToldOf"/>). دالَّةُ التَسمِيَةِ لا عَلامَةُ الصَفحَة: تَقرَؤُها الصَفحَتانِ بِحَرفِها. نَقِيَّة.</summary>
    public static string ReturnEventKey(Deal deal, bool studio)
        => ReturnKey(studio ? "studio.deal.event_return_requested" : "deals.detail.event_return_requested", ReturnToldOf(deal));

    /// <summary>مِفتاحُ رَدِّ النُقطَةِ عَلى صَفحَةِ الصَفقَة (<c>?err=</c>) — ورَدُّ التَكرارِ بِبَديلِ مَن أُخبِر. نَقِيَّة.</summary>
    public static string RefusalKeyFor(string key, Deal deal)
        => string.Equals(key, "deals.detail.err_return_already_requested", StringComparison.Ordinal) ? ReturnKey(key, ReturnToldOf(deal)) : key;

    /// <summary>عُملَةُ الصَفقَة: عُملَةُ الفاتورَةِ كَما ثَبَتَت، وإلّا عُملَةُ إنشائِها (‏2026-11-04، G1 · ٥: صارَت تَقرَؤُها صَفحَةُ الحَذفِ لِبِطاقَةِ البائِع).</summary>
    public static string CurrencyOf(Deal deal)
        => deal.Refs.TryGetValue(DealsService.PaymentCurrencyRef, out var c) && !string.IsNullOrWhiteSpace(c) ? c : ACommerce.Kit.Payments.MoyasarClient.Currency;

    // ─── الأُنبوب — تَخزينٌ ثُمَّ جَرَسٌ ثُمَّ دَفع ──────────────────────────

    /// <summary>بَعدَ حَفظِ <c>/checkout/submit</c>: إشعارٌ واحِدٌ لِمالِكِ إعلانِ كُلِّ
    /// صَفقَةٍ وُلِدَت. تُقرَأُ الصَفَقاتُ مِن المَخزَنِ (ما حُفِظَ لا ما في الذاكِرَة)، وصَفقَةٌ
    /// بِلا مالِكٍ — أَو مالِكُها مُشتَريها (<see cref="NewDealRecipient"/>) — تُتَجاوَز. تُرجِعُ عَدَدَ ما
    /// أُشعِر — فَلا يُقالُ «أُشعِروا» بِلا عَدّ.</summary>
    public async Task<int> NotifyNewDealsAsync(
        string slug, IReadOnlyList<Guid> dealIds, L l, CancellationToken ct = default)
    {
        var sent = new List<(Guid UserId, Guid DealId, Notification N, string PushBody)>();
        await using (var s = _store.LightweightSession(slug))
        {
            foreach (var id in dealIds)
            {
                var deal = await s.LoadAsync<Deal>(id, ct);
                if (deal is null) continue;
                var ownerId = NewDealRecipient(deal);
                if (ownerId is null) continue;
                var n = NewDealFor(slug, deal, ownerId.Value, l, DateTime.UtcNow);
                s.Store(n);
                sent.Add((ownerId.Value, deal.Id, n, NewDealPushBody(deal, l)));
            }
            if (sent.Count > 0) await s.SaveChangesAsync(ct);
        }

        foreach (var (userId, dealId, n, pushBody) in sent)
        {
            await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, userId);
            await _push.SendAsync(_store, slug, userId, n.Id, n.Title, pushBody, url: n.RelatedUrl, tag: $"deal-{dealId}", ct: ct);
            await DispatchNoticeAsync(slug, userId, n.Title, n.Body, ct);
        }
        return sent.Count;
    }

    /// <summary>بَعدَ قَبولِ <c>/accept</c>: إشعارٌ لِلمُشتَري بِاسمِ القابِل.</summary>
    public async Task NotifyAcceptedAsync(
        string slug, Deal deal, string acceptorName, L l, CancellationToken ct = default)
    {
        var n = AcceptedFor(slug, deal, acceptorName, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, deal.InitiatorId);
        await _push.SendAsync(_store, slug, deal.InitiatorId, n.Id, n.Title, AcceptedPushBody(deal, acceptorName, l),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, deal.InitiatorId, n.Title, n.Body, ct);
    }

    /// <summary>بَعدَ إلغاءٍ ناجِحٍ في <c>/cancel</c>: إشعارٌ لِلمُشتَري بِاسمِ المُلغي إن لَم يَكُن هُوَ
    /// (<see cref="TellsTheBuyer"/>). كانَ الإلغاءُ صامِتاً: البائِعُ المَربوطُ عِندَ الوِلادَةِ يَرفُضُ
    /// الطَلَبَ عِندَ <c>Offered</c> والمُشتَري لا يَعلَمُ إلّا إن فَتَحَ صَفقَتَه. تُرجِعُ هَل أُشعِر.</summary>
    /// <remarks>(‏2026-10-29، قَرارُ المالِك د8 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه: <b>والبائِعُ يُخبَرُ قَبلَه</b> بِـ<see cref="NotifyVendorCancelledAsync"/> ما لَم يَكُن
    /// هُوَ المُلغي — فَإلغاءُ المُشتَري طَلَبَه، وقَد كانَ لا يُخبِرُ أَحَداً، يُخبِرُ بائِعَه. و«تُرجِعُ هَل أُشعِر» باقِيَةٌ لِلمُشتَري.)</remarks>
    public async Task<bool> NotifyCancelledAsync(
        string slug, Deal deal, Guid cancellerId, string cancellerName, L l, CancellationToken ct = default)
    {
        await NotifyVendorCancelledAsync(slug, deal, cancellerId, l, ct);
        await NotifyStoreOwnerAsync(slug, deal, l, ct);
        if (!TellsTheBuyer(deal, cancellerId)) return false;
        var n = CancelledFor(slug, deal, cancellerName, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, deal.InitiatorId);
        await _push.SendAsync(_store, slug, deal.InitiatorId, n.Id, n.Title, CancelledPushBody(deal, cancellerName, l),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, deal.InitiatorId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>بَعدَ إلغاءٍ ناجِحٍ مِن الاستوديو (<c>/studio/apps/{slug}/deals/{id}/cancel</c>): إشعارٌ لِلمُشتَري بِنَصِّ «إدارَةِ المَتجَر»
    /// (<see cref="CancelledByStoreFor"/>) إن لَم يَكُن مالِكُ المَتجَرِ هُوَ المُشتَري (<see cref="TellsTheBuyer"/>) — وكانَ هذا الإلغاءُ صامِتاً
    /// (تَوصيفُه <c>DealNoticeDoorsTests</c>). بِتَرتيبِ الأُنبوبِ نَفسِه. تُرجِعُ هَل أُشعِر. (‏2026-10-13، مُراجَعَةُ المَوجَة 3a — G4 (iii).)</summary>
    /// <remarks>(‏2026-10-29، قَرارُ المالِك د8 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه: والبائِعُ يُخبَرُ قَبلَه بِـ<see cref="NotifyVendorCancelledAsync"/> ما لَم يَكُن مالِكُ
    /// المَتجَرِ هُوَ البائِع.)</remarks>
    public async Task<bool> NotifyCancelledByStoreAsync(
        string slug, Deal deal, Guid ownerId, L l, CancellationToken ct = default)
    {
        // (‏2026-10-30، تَدقيقُ الموجَة ١١ CO4 — ولا يُعادُ حَرفٌ فَوقَه): المُلغي بِهُوِيَّةِ عُضوِه إن كانَ صاحِبُ الاستوديو هُوَ البائِع — لا يُخبَرُ بِما فَعَلَه.
        await NotifyVendorCancelledAsync(slug, deal, await VendorIfStudioOwnerAsync(slug, deal, ownerId, ct) ?? ownerId, l, ct);
        await NotifyStoreOwnerAsync(slug, deal, l, ct);
        if (!TellsTheBuyer(deal, ownerId)) return false;
        var n = CancelledByStoreFor(slug, deal, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, deal.InitiatorId);
        await _push.SendAsync(_store, slug, deal.InitiatorId, n.Id, n.Title, CancelledByStorePushBody(deal, l),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, deal.InitiatorId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>بَعدَ أَن يُلغِيَ بابُ الحَذفِ عَرضاً وارِداً لَم يَقبَلْه البائِعُ المَحذوف (<c>AccountErasure.CloseIncomingAsync</c>): إشعارٌ لِلمُشتَري بِنَصِّ
    /// <see cref="ClosedByErasureFor"/> — بِتَرتيبِ الأُنبوبِ نَفسِه، والبائِعُ المَحذوفُ لا يُخبَرُ (هُوَ <paramref name="erasedId"/>) وصاحِبُ المَتجَرِ يُخبَرُ كَما في
    /// <see cref="NotifyCancelledAsync"/>. تُرجِعُ هَل أُشعِر. (‏2026-11-04، الموجَة ١٢ G1 · ٢ — كانَ البابُ يُنادي <see cref="NotifyCancelledAsync"/> بِاسمِ «حِسابٌ مَحذوف».)</summary>
    public async Task<bool> NotifyClosedByErasureAsync(
        string slug, Deal deal, Guid erasedId, L l, CancellationToken ct = default)
    {
        await NotifyVendorCancelledAsync(slug, deal, erasedId, l, ct);
        await NotifyStoreOwnerAsync(slug, deal, l, ct);
        if (!TellsTheBuyer(deal, erasedId)) return false;
        var n = ClosedByErasureFor(slug, deal, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, deal.InitiatorId);
        await _push.SendAsync(_store, slug, deal.InitiatorId, n.Id, n.Title, ClosedByErasurePushBody(deal, l),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, deal.InitiatorId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>بَعدَ قَبولٍ مِن المَسارِ الإداريِّ في الاستوديو (<c>/studio/apps/{slug}/deals/{id}/advance</c> حينَ <see cref="IsAcceptance"/>): إشعارٌ لِلمُشتَري
    /// بِنَصِّ «إدارَةِ المَتجَر» (<see cref="AcceptedByStoreFor"/>) إن لَم يَكُن مالِكُ المَتجَرِ هُوَ المُشتَري (<see cref="TellsTheBuyer"/>) — بِتَرتيبِ الأُنبوبِ
    /// نَفسِه. تُرجِعُ هَل أُشعِر. (‏2026-10-24، تَدقيقُ الإطلاق brief-P1a-1؛ نَسَقُ <see cref="NotifyCancelledByStoreAsync"/>.)</summary>
    public async Task<bool> NotifyAcceptedByStoreAsync(
        string slug, Deal deal, Guid ownerId, L l, CancellationToken ct = default)
    {
        if (!TellsTheBuyer(deal, ownerId)) return false;
        var n = AcceptedByStoreFor(slug, deal, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, deal.InitiatorId);
        await _push.SendAsync(_store, slug, deal.InitiatorId, n.Id, n.Title, AcceptedByStorePushBody(deal, l),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, deal.InitiatorId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>بَعدَ أَن يَثبُتَ دَفعُ فاتورَةِ البَوّابَةِ ويُكتَبَ (<c>/payments/verify</c>؛ ‏ADR-032 الخُطوَة 10): إشعارٌ واحِدٌ لِمالِكِ إعلانِ
    /// كُلِّ صَفقَةٍ كُتِبَ عَلَيها الدَفعُ <b>الآن</b> — فَالتَحَقُّقُ الثاني لا يُشعِرُ ثانِيَة. بِتَرتيبِ الأُنبوبِ نَفسِه، وصَفقَةٌ بِلا مالِكٍ —
    /// أَو مالِكُها مُشتَريها — تُتَجاوَز. تُرجِعُ عَدَدَ ما أُشعِر.
    /// (‏2026-10-12، مُراجَعَةُ تَيّارِ S9 الأولى — ولا يُعادُ حَرفٌ فَوقَه: والمُستَلِمُ <see cref="PaidRecipient"/> — صَفقَةٌ لَم تَعُد قائِمَةً
    /// تُتَجاوَزُ أَيضاً، ودَفعُها مَكتوبٌ عَلَيها.)</summary>
    public async Task<int> NotifyPaidAsync(
        string slug, IReadOnlyList<Guid> dealIds, L l, CancellationToken ct = default)
    {
        if (dealIds.Count == 0) return 0;
        var owed = new List<Deal>();
        var sent = new List<(Guid UserId, Guid DealId, Notification N, string PushBody)>();
        await using (var s = _store.LightweightSession(slug))
        {
            foreach (var id in dealIds)
            {
                var deal = await s.LoadAsync<Deal>(id, ct);
                // (‏2026-10-29، قَرارُ المالِك د3 — ولا يُعادُ حَرفٌ فَوقَ ما سَبَق: ودَفعٌ ثَبَتَ عَلى صَفقَةٍ مُلغاةٍ يُخبَرُ بِه صاحِبُ المَتجَرِ «استِرجاعٌ مُستَحَقّ».)
                if (deal is not null && OwnerActionOf(deal) == OwnerAction.RefundDue) owed.Add(deal);
                if (deal is null || PaidRecipient(deal) is not { } ownerId) continue;
                var n = PaidFor(slug, deal, ownerId, l, DateTime.UtcNow);
                s.Store(n);
                sent.Add((ownerId, deal.Id, n, PaidPushBody(deal, l)));
            }
            if (sent.Count > 0) await s.SaveChangesAsync(ct);
        }

        foreach (var (userId, dealId, n, pushBody) in sent)
        {
            await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, userId);
            await _push.SendAsync(_store, slug, userId, n.Id, n.Title, pushBody, url: n.RelatedUrl, tag: $"deal-{dealId}", ct: ct);
            await DispatchNoticeAsync(slug, userId, n.Title, n.Body, ct);
        }
        foreach (var deal in owed) await NotifyStoreOwnerAsync(slug, deal, l, ct);
        return sent.Count;
    }

    /// <summary>
    /// <para><b>بَعدَ أَن تُلغِيَ المَنصَّةُ طَلَباً انتَهَت مُهلَةُ دَفعِه</b> (<c>/payments/verify</c>؛ ‏2026-10-29، قَرارُ المالِك د5 (٤) «ب»: «ويُخبَر المشتري وكل بائع فيه»):
    /// لِكُلِّ صَفقَةٍ أَلغاها التَحَقُّقُ <b>الآن</b> (<see cref="GatewayVerifyResult.Expired"/>) — بائِعُها بِالإشعارِ الواحِد (<see cref="NotifyVendorCancelledAsync"/>، والمُلغي
    /// المَنصَّةُ لا هُوَ)، وصاحِبُ المَتجَرِ إن بَقِيَت الفاتورَةُ مَفتوحَة (<see cref="NotifyStoreOwnerAsync"/>)، ثُمَّ المُشتَري بِـ<see cref="PaymentExpiredFor"/> — بِتَرتيبِ الأُنبوبِ
    /// نَفسِه. صَفقَةٌ لا تَزالُ قائِمَةً أَو لا توجَدُ تُتَجاوَز. تُرجِعُ عَدَدَ ما أُشعِرَ بِه المُشتَري.</para>
    /// <para>(‏2026-10-30، جَولَةُ الإصلاحِ الأولى لِلمَسار F3؛ تَوصيفُه <c>8e19697</c> — ولا يُعادُ حَرفٌ فَوقَ ما سَبَق): <b>و<paramref name="told"/> يُنادى لِكُلِّ صَفقَةٍ بَعدَ
    /// إشعاراتِها</b> — أَو بَعدَ تَجاوُزِها — فَيَسِمُها المُنادي (<see cref="GatewayPayments.MarkExpiryToldAsync"/>)؛ وإشعارٌ يَرمي قَبلَه يَترُكُها بِلا عَلامَةٍ فَتُخبِرُ بِها
    /// الإعادَة. و<c>null</c> لِمُنادٍ لا يَسِم.</para>
    /// </summary>
    public async Task<int> NotifyPaymentExpiredAsync(
        string slug, IReadOnlyList<Guid> dealIds, L l, CancellationToken ct = default, Func<Guid, Task>? told = null)
    {
        var buyers = 0;
        foreach (var id in dealIds)
        {
            Deal? deal;
            await using (var r = _store.LightweightSession(slug)) deal = await r.LoadAsync<Deal>(id, ct);
            // (‏2026-10-30، تَدقيقُ الموجَة ١١ C-PAY-2 — ولا يُعادُ حَرفٌ فَوقَه): ومُلغاةٌ قُبِضَ دَفعُها لا يُقالُ لِمُشتَريها «لَم يُخصَم مِنكَ شَيء» — كَذِبٌ يُناقِضُ «أ» S3·١٢؛
            // استِرجاعُها يُخبَرُ بِه صاحِبُ المَتجَرِ مِن `NotifyPaidAsync`.
            if (deal is not { Status: DealStatus.Cancelled } || DealsService.IsCaptured(deal))
            {
                if (told is not null) await told(id);
                continue;
            }
            await NotifyVendorCancelledAsync(slug, deal, GatewayPayments.ExpiryCanceller.ActorId, l, ct);
            await NotifyStoreOwnerAsync(slug, deal, l, ct);
            var n = PaymentExpiredFor(slug, deal, l, DateTime.UtcNow);
            await using (var s = _store.LightweightSession(slug))
            {
                s.Store(n);
                await s.SaveChangesAsync(ct);
            }
            await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, deal.InitiatorId);
            await _push.SendAsync(_store, slug, deal.InitiatorId, n.Id, n.Title, PaymentExpiredPushBody(deal, l),
                url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
            await DispatchNoticeAsync(slug, deal.InitiatorId, n.Title, n.Body, ct);
            buyers++;
            if (told is not null) await told(id);
        }
        return buyers;
    }

    /// <summary>مُعَرِّفُ البائِعِ العُضوِ إن كانَ هُوَ صاحِبَ الاستوديو <paramref name="studioUserId"/> نَفسَه (<see cref="SamePerson"/>)، وإلّا <c>null</c> — قِراءَتانِ
    /// (‏2026-10-30، تَدقيقُ الموجَة ١١ CO4).</summary>
    private async Task<Guid?> VendorIfStudioOwnerAsync(string slug, Deal deal, Guid studioUserId, CancellationToken ct)
    {
        if (NewDealRecipient(deal) is not { } vendor) return null;
        StudioUser? studio;
        await using (var q = _store.QuerySession(StudioAuth.Tenant)) studio = await q.LoadAsync<StudioUser>(studioUserId, ct);
        if (studio is null) return null;
        await using var m = _store.QuerySession(slug);
        return SamePerson(studio, await m.LoadAsync<User>(vendor, ct)) ? vendor : null;
    }

    /// <summary>
    /// <para><b>إشعارُ إلغاءٍ واحِدٌ لِلبائِع — تَمُرُّ بِه مَساراتُ الإلغاءِ كُلُّها</b> (‏2026-10-29، قَرارُ المالِك د8 «أ»): يُناديه <see cref="NotifyCancelledAsync"/>
    /// (بابُ العُضوِ ومِفتاحُ الربط) و<see cref="NotifyCancelledByStoreAsync"/> (الاستوديو) قَبلَ إخبارِ المُشتَري، والإلغاءُ الآليُّ عِندَ انتِهاءِ الفاتورَةِ يَمُرُّ
    /// بِالأَوَّل. والمُستَلِمُ <see cref="VendorToTell"/>، وبِتَرتيبِ الأُنبوبِ نَفسِه. تُرجِعُ هَل أُشعِر.</para>
    /// <para><b>وما يُستَثنى بِقَصد</b>: طَلَبٌ لَم تُفتَح فاتورَتُه أَو تَعَذَّرَ حَجزُه عِندَ الشِراءِ لا يُخبَرُ بائِعُه بِإلغائِه — لَم يُخبَر بِوِلادَتِه أَصلاً
    /// (‏ADR-032 §٨‑ح‑١٠، و§٩ مُلحَقاً)؛ ذلكَ الإلغاءُ في <c>GatewayPayments</c> ولا يَمُرُّ بِهذِه الخِدمَة.</para>
    /// </summary>
    public async Task<bool> NotifyVendorCancelledAsync(
        string slug, Deal deal, Guid cancellerId, L l, CancellationToken ct = default)
    {
        if (VendorToTell(deal, cancellerId) is not { } vendorId) return false;
        var n = CancelledToVendorFor(slug, deal, vendorId, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, vendorId);
        await _push.SendAsync(_store, slug, vendorId, n.Id, n.Title, CancelledToVendorPushBody(deal, l),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, vendorId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>
    /// <para><b>شُحنَةٌ تَحتاجُ تَدَخُّلاً: البائِعُ وصاحِبُ المَتجَر</b> (‏2026-10-29، قَرارُ المالِك د9 (١) «أ»؛ يُناديه <see cref="DealShipping"/> بَعدَ أَن كَتَبَ العَلامَة):
    /// البائِعُ مُستَلِمُ الطَلَبِ الجَديدِ نَفسُه (<see cref="NewDealRecipient"/>) إلى صَفحَةِ الصَفقَة، وصاحِبُ المَتجَرِ (<see cref="StoreOwnerOf"/>) إلى صَفحَتِها في الاستوديو
    /// — ومُعَرِّفٌ واحِدٌ لَهُما يُخبَرُ مَرَّة. بِتَرتيبِ الأُنبوبِ نَفسِه. تُرجِعُ عَدَدَ ما أُشعِر.</para>
    /// </summary>
    public async Task<int> NotifyInterventionAsync(string slug, Deal deal, L l, CancellationToken ct = default)
    {
        var sent = new List<Notification>();
        await using (var s = _store.LightweightSession(slug))
        {
            var vendor = NewDealRecipient(deal);
            if (vendor is { } v) sent.Add(InterventionFor(slug, deal, v, $"/{slug}/deals/{deal.Id}", l, DateTime.UtcNow));
            if (StoreOwnerOf(await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug, ct)) is { } owner && owner != vendor)
                sent.Add(InterventionFor(slug, deal, owner, StudioDealUrl(slug, deal.Id), l, DateTime.UtcNow));
            if (sent.Count == 0) return 0;
            foreach (var n in sent) s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        foreach (var n in sent)
        {
            await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, n.UserId);
            await _push.SendAsync(_store, slug, n.UserId, n.Id, n.Title, n.Body, url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
            await DispatchNoticeAsync(slug, n.UserId, n.Title, n.Body, ct);
        }
        return sent.Count;
    }

    /// <summary>
    /// <para><b>بَعدَ حَسمٍ ناجِحٍ مِن الاستوديو</b> (<c>/studio/apps/{slug}/deals/{id}/resolve</c>؛ ‏2026-10-29، قَرارُ المالِك د38 (٣) «أ»): إشعارٌ لِكُلِّ طَرَفٍ
    /// تُسَمّيه <see cref="DisputePartiesToTell"/> بِـ<see cref="DisputeCancelledFor"/> أَو <see cref="DisputeResumedFor"/>، ثُمَّ — في بَديلِ الإلغاءِ — صاحِبُ المَتجَرِ بِما عَلَيه في لَوحَةِ ميسر
    /// (<see cref="NotifyStoreOwnerAsync"/>، نَسَقُ إشعاراتِ الإلغاء)؛ بِتَرتيبِ الأُنبوبِ نَفسِه (القاعِدَة ٨). تُرجِعُ عَدَدَ الطَرَفَينِ اللَّذَينِ أُخبِرا.</para>
    /// </summary>
    public async Task<int> NotifyDisputeResolvedAsync(
        string slug, Deal deal, Guid resolverId, string outcome, L l, CancellationToken ct = default)
    {
        var cancelled = outcome == DealDisputeResolution.Cancel;
        var sent = DisputePartiesToTell(deal, resolverId)
            .Select(id => cancelled ? DisputeCancelledFor(slug, deal, id, l, DateTime.UtcNow) : DisputeResumedFor(slug, deal, id, l, DateTime.UtcNow))
            .ToList();
        if (sent.Count > 0)
        {
            await using var s = _store.LightweightSession(slug);
            foreach (var n in sent) s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        foreach (var n in sent)
        {
            await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, n.UserId);
            await _push.SendAsync(_store, slug, n.UserId, n.Id, n.Title, DisputeResolvedPushBody(deal, outcome, l), url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
            await DispatchNoticeAsync(slug, n.UserId, n.Title, n.Body, ct);
        }
        if (cancelled) await NotifyStoreOwnerAsync(slug, deal, l, ct);
        // (‏2026-10-30، تَدقيقُ الموجَة ١١ C-PAY-3 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه): **واستِئنافُ صَفقَةٍ دُفِعَت أَثناءَ نِزاعِها يُخبِرُ بائِعَها بِالدَفعِ مَرَّةً** بِالأُنبوبِ
        // نَفسِه — كانَ يَومَ كُتِبَ الدَفعُ تَجاوَزَه (لَيسَت قائِمَة) ولا شَيءَ بَعدَه يُخبِرُه، فَلا يَسمَعُ «دُفِع» أَبَداً. فَلا يَتَغَيَّرُ جِسمُ `/resolve`.
        else if (PaidDuringDispute(deal)) await NotifyPaidAsync(slug, new[] { deal.Id }, l, ct);
        return sent.Count;
    }

    /// <summary>بَعدَ طَلَبِ استِرجاعٍ كُتِبَ (<c>/{slug}/deals/{id}/return</c>؛ ‏2026-10-29، قَرارُ المالِك د30 «١»): إشعارٌ واحِدٌ لِمَن تُسَمّيه
    /// <see cref="ReturnRecipient"/> بِـ<see cref="ReturnRequestedFor"/>، بِتَرتيبِ الأُنبوبِ نَفسِه (القاعِدَة ٨). تُرجِعُ هَل أُشعِر.
    /// <para>‏(‏2026-11-04، الموجَة ١٢ G1 · ٤ — XS-2؛ تَوصيفُه <c>77b8471</c>؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) <b>والبائِعُ الغائِبُ لا يُكتَبُ في صُندوقِه</b>: يُسأَلُ
    /// <see cref="Identity.AccountErasure.PartnerGone"/> عَلى وَثيقَتِه — كانَ الإشعارُ يُكتَبُ لِلمَمحُوِّ وصاحِبُ المَتجَرِ لا يُخبَر («لِلمَمحُوّ 1 · لِصاحِبِ المَتجَر 0»)،
    /// وصَفقَةٌ مُكتَمِلَةٌ لا تَمنَعُ الحَذفَ (<c>IsOpen</c>) والنافِذَةُ سَبعَةُ أَيّام. فَيُخبَرُ صاحِبُ المَتجَرِ بِإشعارٍ وبَريدٍ (<see cref="OwnerAction.ReturnVendorGone"/>
    /// بِالأُنبوبِ القائِم)، ويُلحَقُ بِالصَفقَةِ <see cref="ReturnToldRef"/> = <see cref="ReturnToldStore"/> بِكاتِبِ المَراجِعِ الواحِد — فَيَقولُ السِجِلُّ والتَكرارُ مَن أُخبِر.</para>
    /// <para>‏(‏2026-11-05، الموجَة ١٢ G1b — مُراجَعَةُ الإصلاح ١، G1b-R1-1؛ تَوصيفُه <c>d3d728a</c>؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) <b>والقَرارُ دالَّةٌ واحِدَة</b>
    /// (<see cref="ReturnToldFor"/>) تَسأَلُها صَفحَةُ الصَفقَةِ أَيضاً: في مَتجَرٍ بِلا صاحِبٍ كانَ <see cref="NotifyStoreOwnerAsync(string, Deal, OwnerAction, L, CancellationToken)"/>
    /// يَرُدُّ false فَيَعودُ الأُنبوبُ بِلا كِتابَة («الإشعاراتُ كُلُّها 0 · return_told غائِب · السِجِلّ «أُخبِرَ البائِع» True»). فَيُلحَقُ <see cref="ReturnToldNobody"/>
    /// — ومَعَه حينَ يَرُدُّ إشعارُ صاحِبِ المَتجَرِ بِلا كِتابَة — بِالكاتِبِ الواحِدِ نَفسِه.</para>
    /// <para>‏(‏2026-11-05، G1b-R1-2؛ تَوصيفُه <c>5741f59</c>؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) <b>وصاحِبُ المَتجَرِ الَّذي قَبِلَ الصَفقَةَ لا يُقرَأُ «غائِباً»</b>: كانَ يُخبَرُ
    /// «طَلَبُ استِرجاعٍ بائِعُه أَغلَقَ حِسابَه» عَن نَفسِه ويُلحَقُ <c>return_told=store</c>؛ فَيُخبَرُ بِـ<see cref="OwnerAction.ReturnToOwner"/> (نَصٌّ مُحايِدٌ إلى صَفحَةِ الاستوديو)
    /// ويُلحَقُ <see cref="ReturnToldOwner"/>.</para></summary>
    public async Task<bool> NotifyReturnRequestedAsync(string slug, Deal deal, DealsService deals, L l, CancellationToken ct = default)
    {
        if (ReturnRecipient(deal) is not { } vendorId) return false;
        ReturnTold told;
        await using (var q = _store.QuerySession(slug))
            told = ReturnToldFor(vendorId, await q.LoadAsync<ACommerce.Kit.Auth.User>(vendorId, ct), StoreOwnerOf(await q.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug, ct)));
        if (told == ReturnTold.Owner && !await NotifyStoreOwnerAsync(slug, deal, OwnerAction.ReturnToOwner, l, ct)) told = ReturnTold.Nobody;
        if (told == ReturnTold.Store && !await NotifyStoreOwnerAsync(slug, deal, OwnerAction.ReturnVendorGone, l, ct)) told = ReturnTold.Nobody;
        if (ReturnToldValue(told) is { } value)
        {
            await deals.AttachRefAsync(slug, deal.Id, ReturnToldRef, value, ct);
            return told != ReturnTold.Nobody;
        }
        var n = ReturnRequestedFor(slug, deal, vendorId, l, DateTime.UtcNow);
        await using (var s = _store.LightweightSession(slug))
        {
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, vendorId);
        await _push.SendAsync(_store, slug, vendorId, n.Id, n.Title, l.Format("notifications.deal_return_requested.push_body", deal.ListingTitle),
            url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await DispatchNoticeAsync(slug, vendorId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>
    /// <para><b>صاحِبُ المَتجَرِ يُخبَرُ بِما عَلَيه في لَوحَةِ ميسر</b> (‏2026-10-29، قَرارُ المالِك د3 «د»: «ومعه إشعار لصاحب المتجر بكل استرجاع مستحقّ وبكل فاتورة
    /// تعذّر إلغاؤها»؛ تَوصيفُ «اليَوم» <c>b55fead</c>): ما تُسَمّيه <see cref="OwnerActionOf"/> لِمَن تُسَمّيه <see cref="StoreOwnerOf"/>، بِتَرتيبِ الأُنبوبِ نَفسِه. يُناديه
    /// إشعارا الإلغاءِ (بَعدَ إلغاءٍ كَتَبَ أَحَدَ السَطرَين) و<see cref="NotifyPaidAsync"/> (دَفعٌ ثَبَتَ عَلى مُلغاة) — فَلا تَتَغَيَّرُ أَجسامُ النِقاط. ولا مالَ يَتَحَرَّك:
    /// الاستِرجاعُ يَدَوِيٌّ مِن اللَوحَة (د3 «أ»). تُرجِعُ هَل أُشعِر.</para>
    /// <para>(‏2026-10-29، قَرارُ المالِك د38 (٢)؛ مُراجَعَةُ تَيّارِ S5 الأولى — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه): <b>وما لَيسَ في اللَوحَة</b> — رَدٌّ نَقدِيٌّ مُستَحَقٌّ عَلى البائِع
    /// (<see cref="CashRefundDueFor"/>) بِالأُنبوبِ نَفسِه، فَإشعارا الإلغاءِ وإشعارُ حَسمِ النِزاعِ يَبلُغونَه بِلا لَمس.</para>
    /// </summary>
    public async Task<bool> NotifyStoreOwnerAsync(string slug, Deal deal, L l, CancellationToken ct = default)
        => OwnerActionOf(deal) is { } action && await NotifyStoreOwnerAsync(slug, deal, action, l, ct);

    /// <summary>الأُنبوبُ نَفسُه بِفِعلٍ يُسَمّيه المُنادي (‏2026-10-30، تَدقيقُ الموجَة ١١ CO2): ما لا سَطرَ لَه في سِجِلِّ الصَفقَة — <see cref="OwnerAction.ExpiryFailed"/> مِن سِياسَةِ فَشَلِ
    /// رِسالَةِ المُهلَة — وما سِواه كَما يُسَمّيه <see cref="OwnerActionOf"/> بِحَرفِه.</summary>
    public async Task<bool> NotifyStoreOwnerAsync(string slug, Deal deal, OwnerAction action, L l, CancellationToken ct = default)
    {
        Notification n;
        string storeName;
        await using (var s = _store.LightweightSession(slug))
        {
            var tenant = await s.LoadAsync<ACommerce.Kit.Tenants.Tenant>(slug, ct);
            if (StoreOwnerOf(tenant) is not { } ownerId) return false;
            storeName = tenant!.Name;
            n = action switch
            {
                OwnerAction.RefundDue => RefundDueFor(slug, deal, ownerId, l, DateTime.UtcNow),
                OwnerAction.CashRefundDue => CashRefundDueFor(slug, deal, ownerId, l, DateTime.UtcNow),   // ‏2026-10-29، قَرارُ المالِك د38 (٢)
                OwnerAction.ExpiryFailed => ExpiryFailedFor(slug, deal, ownerId, l, DateTime.UtcNow),   // ‏2026-10-30، تَدقيقُ الموجَة ١١ CO2
                OwnerAction.ReturnVendorGone => ReturnVendorGoneFor(slug, deal, ownerId, l, DateTime.UtcNow),   // ‏2026-11-04، الموجَة ١٢ G1 · ٤
                OwnerAction.ReturnToOwner => ReturnToOwnerFor(slug, deal, ownerId, l, DateTime.UtcNow),   // ‏2026-11-05، G1b-R1-2
                _ => InvoiceLeftOpenFor(slug, deal, ownerId, l, DateTime.UtcNow),
            };
            s.Store(n);
            await s.SaveChangesAsync(ct);
        }
        await MarketplaceTemplateExtensions.NudgeAsync(_hub, slug, n.UserId);
        await _push.SendAsync(_store, slug, n.UserId, n.Id, n.Title, n.Body, url: n.RelatedUrl, tag: $"deal-{deal.Id}", ct: ct);
        await MailStoreOwnerAsync(slug, storeName, deal, n, l, ct);   // ‏2026-10-30، تَدقيقُ الموجَة ١١ CO3
        await DispatchNoticeAsync(slug, n.UserId, n.Title, n.Body, ct);
        return true;
    }

    /// <summary>
    /// <para><b>وبَريدٌ واحِدٌ بِالإشعارِ نَفسِه</b> (‏2026-10-30، تَدقيقُ الموجَة ١١ CO3) — بَعدَ أَن كُتِبَ وقُرِعَ ودُفِع: إلى بَريدِ صاحِبِ المَتجَرِ في الاستوديو
    /// (<see cref="StudioUser.Email"/> — يُخَزَّنُ حينَ يَدخُلُ بِه بِرَمزٍ، فَهو مُتَحَقَّقٌ مِنه) بِقَناةِ البَريدِ المُسَجَّلَةِ خَلفَ <see cref="OtpSendGuard"/>
    /// (نَسَقُ <c>AccountContacts.NoticeLinkedAsync</c>، القاعِدَة ٨). <b>أَثَرٌ لا شَرط</b>: بِلا قَناةٍ أَو بِلا بَريدٍ لا شَيء، وفَشَلُه — القِراءَةُ أَو الإرسال — سَطرُ
    /// لوغٍ لا يَرُدُّ إشعاراً كُتِب. تُرجِعُ هَل أُرسِل.</para>
    /// </summary>
    private async Task<bool> MailStoreOwnerAsync(string slug, string storeName, Deal deal, Notification n, L l, CancellationToken ct)
    {
        if (_email is not { } email) return false;
        try
        {
            string? to;
            await using (var q = _store.QuerySession(StudioAuth.Tenant))
                to = (await q.LoadAsync<StudioUser>(n.UserId, ct))?.Email;
            if (string.IsNullOrWhiteSpace(to)) return false;
            var (subject, text) = OwnerEmailFor(storeName, deal, n, l);
            // ‏(‏2026-11-12، الموجَة ١٣ W13-6·١٢ — ADR-051 §١٩) البَريدُ نِداءٌ مَعدود: المَتجَرُ، ومُعَرِّفُ طَلَبِه مُعَرِّفُ الإشعارِ المَكتوبِ قَبلَه (التَصميم §6.2).
            var call = ACommerce.Platform.Shared.Metering.ProviderCall.ForChannel(
                ACommerce.Platform.Shared.Metering.OutboundUnits.NoticeEmailSend, slug, n.Id.ToString("N"));
            await OtpSendGuard.SendWithinAsync(t => email.SendNoticeAsync(call, to, subject, text, t), ct);
            return true;
        }
        catch (Exception e)
        {
            _log?.LogWarning(e, "تَعَذَّرَ بَريدُ صاحِبِ المَتجَرِ {Slug} عَن الصَفقَة {DealId} — الإشعارُ مَكتوبٌ في الاستوديو", slug, deal.Id);
            return false;
        }
    }

    private async Task DispatchNoticeAsync(string slug, Guid userId, string title, string body, CancellationToken ct)
    {
        if (_dispatch is null) return;
        try
        {
            string? phone = null;
            string? email = null;
            await using (var q = _store.QuerySession(slug))
            {
                var user = await q.LoadAsync<ACommerce.Kit.Auth.User>(userId, ct);
                if (user is not null)
                {
                    phone = user.Phone;
                    email = user.Email;
                }
            }
            if (string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(email))
            {
                await using var q = _store.QuerySession(StudioAuth.Tenant);
                var studio = await q.LoadAsync<StudioUser>(userId, ct);
                if (studio is not null)
                {
                    phone = studio.Phone;
                    email = studio.Email;
                }
            }
            if (string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(email)) return;
            await _dispatch.SendDealNoticeAsync(slug, phone, email, title, body, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _log?.LogWarning(e, "تَعَذَّرَ إرسالُ إشعارِ الميزات لِلمَتجَر {Slug}", slug);
        }
    }
}
