using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.Shared.Metering;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Billing;

/// <summary>
/// <para><b>مُهايِئُ HTTP لِنُقطَتَي PayPal</b> — يُحَوِّل الرُؤوسَ إلى
/// نَوعٍ مَكتوب، والقَرارَ النَقِيَّ إلى رَدٍّ وسَطرِ لوغ.</para>
///
/// <para><b>ولِماذا مُهايِئٌ ومُجَلَّدُ الخِدماتِ بِلا واحِد</b>:
/// <c>Services/Subscriptions</c> مَفروضٌ عَلَيه <b>صِفرُ مَعرِفَةٍ
/// بِـHTTP</b> (<c>TenantConfigServiceShapeTests</c>). فَما يَعرِف
/// <c>HttpRequest</c> و<c>IResult</c> يَسكُن هُنا مَعَ النُقطَة، ولا
/// يَتَسَلَّل إلى الخِدمَة — وهذا هُوَ نَفسُ الحَدِّ الَّذي يَفصِل
/// <c>TenantConfigSurface</c> عَن خِدماتِه.</para>
/// </summary>
public static class PayPalSurface
{
    // ─── رُموزُ الرَدّ — مَعجَمٌ مُغلَقٌ لا سَلاسِلُ مَنثورَة ───────
    public const string UnreadableCode = "paypal_event_unreadable";
    public const string LinkUnavailable = "paypal_unavailable";
    public const string LinkRefused     = "paypal_link_failed";

    /// <summary>
    /// <para><b>لِماذا لا يُنشَأُ رابِطُ اشتِراك — بِتَرتيبِ الغِيابِ ثُمَّ الحالَة، و<c>null</c> يَعني «يُنشَأ»</b> (‏2026-11-05، الموجَة ١٢ G4 · E-1).
    /// لا باقَة، أَو PayPal غَيرُ مُهَيَّأ، أَو لا خُطَّةَ لِلباقَة ⇐ <see cref="LinkUnavailable"/> كَما كان؛ واشتِراكٌ قائِمٌ
    /// (<see cref="TenantPlanPolicy.HoldsLiveSubscription"/>) ⇐ <see cref="TenantPlanPolicy.PayPalSubscriptionLive"/> — رابِطٌ ثانٍ يُوافَقُ
    /// عَلَيه فَيَخصِمُ الاثنانِ مَتجَراً واحِداً، والقائِمُ يُلغى مِن لَوحَةِ PayPal ورِسالَةُ إلغائِه تَفُكُّ الإمساك.</para>
    /// </summary>
    public static string? LinkRefusal(TenantPlan? plan, bool configured, string? payPalPlanId)
        => plan is null || !configured || string.IsNullOrWhiteSpace(payPalPlanId) ? LinkUnavailable
         : TenantPlanPolicy.HoldsLiveSubscription(plan) ? TenantPlanPolicy.PayPalSubscriptionLive
         : null;

    /// <summary>
    /// <para><b>سُطورُ تَدقيقِ إنشاءِ خُطَّةِ PayPal</b>: سَطرُ الخُطَّةِ كَما كانَ، ثُمَّ سَطرٌ لِكُلِّ مَتجَرٍ أُسقِطَ رابِطُه (‏2026-11-05، الموجَة ١٢ G4 · E-6) —
    /// بِسلاجِه نِطاقاً وبِالخُطَّةِ الجَديدَةِ مُلاحَظَةً، فَيُقرَأُ في سِجِلِّ كُلِّ مَتجَرٍ لِماذا اختَفى زِرُّ الدَفعِ مِن استوديو صاحِبِه.</para>
    /// </summary>
    public static async Task AuditCatalogPlanAsync(
        Services.Audit.AuditWriter audit, string slug, Guid? adminId, string by,
        string platformPlanSlug, string payPalPlanId, IReadOnlyList<string> droppedLinks)
    {
        await audit.WriteAsync(slug, adminId, by,
            Services.Subscriptions.PayPalBillingService.CatalogPlanAuditAction,
            "PlatformPlan", platformPlanSlug, note: payPalPlanId);
        foreach (var store in droppedLinks)
            await audit.WriteAsync(store, adminId, by,
                Services.Subscriptions.PayPalBillingService.LinkDroppedAuditAction,
                "Tenant", store, note: payPalPlanId);
    }

    /// <summary>الرُؤوسُ الخَمسَة مِن الطَلَب — الغائِبُ سِلسِلَةٌ
    /// فارِغَة، و<see cref="PayPalWebhookHeaders.IsComplete"/> هي
    /// الَّتي تَحكُم. فَلا <c>null</c> يَتَسَلَّل إلى دالَّةِ
    /// القَرار.</summary>
    public static PayPalWebhookHeaders HeadersFrom(HttpRequest req) => new(
        req.Headers[PayPalWebhookHeaders.TransmissionIdHeader].ToString(),
        req.Headers[PayPalWebhookHeaders.TransmissionTimeHeader].ToString(),
        req.Headers[PayPalWebhookHeaders.CertUrlHeader].ToString(),
        req.Headers[PayPalWebhookHeaders.AuthAlgoHeader].ToString(),
        req.Headers[PayPalWebhookHeaders.TransmissionSigHeader].ToString());

    /// <summary>
    /// <para><b>نِداءُ التَحَقُّقِ مِن التَوقيعِ المَعدود — مِفتاحُه اسمٌ مُستَعارٌ لِرَأسِ الإرسالِ لا الرَأسُ نَفسُه</b> (‏2026-11-13، مُراجَعَةُ المَرحَلَةِ ج
    /// الثانِيَة · M6C-SEC-R2-1 — ADR-051 §١٩). البابُ مُعفًى مِن بَوّابَةِ المَصدَر، والرَأسُ <c>paypal-transmission-id</c> نَصٌّ يَكتُبُه أَيُّ مَجهولٍ
    /// <b>قَبلَ</b> أَن يُتَحَقَّقَ مِن شَيء، ونِداءُ التَحَقُّقِ يُقبَلُ ولو أَجابَ PayPal بِـ‏200 و«FAILURE». فَكانَ الرَأسُ كَما هُوَ مُعَرِّفَ سَطرٍ ونِيَّةٍ
    /// لا يُمحَيان: مُعَرِّفُ مُستَخدِمٍ مَخزونٍ أَو هاتِفٌ يَزرَعُه طَلَبٌ مَجهول، ورَأسٌ طَويلٌ يُسقِطُ الكِتابَتَينِ بِحَدِّ فِهرِسِ btree فَيَمُرُّ النِداءُ بِلا عَدّ.</para>
    /// <para>والاسمُ المُستَعار (<see cref="UsageEntryId.Pseudonym"/>) ‏32 مِحرَفاً لا يُعكَس، وإعادَةُ PayPal لِلإرسالِ نَفسِه سَطرٌ واحِدٌ كَما كانَت.</para>
    /// </summary>
    public static ProviderCall VerifyCall(PayPalWebhookHeaders headers)
        => ProviderCall.ForChannel(OutboundUnits.BillingPayPalWebhookVerify, MeterSentinels.Platform,
            UsageEntryId.Pseudonym(OutboundUnits.BillingPayPalWebhookVerify, MeterSentinels.Platform, headers.TransmissionId));

    /// <summary>
    /// <para>رَفضُ البَوّابَة — <b>‏400 لا ‏500، وبِلا تَحويلٍ ولا
    /// HTML</b>: المُنادي آلَةٌ لا مُتَصَفِّح (نَفسُ حُجَّةِ
    /// الطَبَقَة ١٠).</para>
    ///
    /// <para><b>و‏400 لا ‏401 عَمداً</b>: ‏PayPal تُعيد الإرسالَ عِندَ
    /// ‏5xx وتَتَوَقَّف عِندَ ‏4xx. ورِسالَةٌ بِتَوقيعٍ فاسِدٍ لا
    /// تُريدُ إعادَتَها — إعادَتُها آلافُ المُحاوَلاتِ على بابٍ
    /// مُغلَق.</para>
    /// </summary>
    public static IResult Rejected(ILogger log, PayPalWebhookGate gate)
    {
        var code = PayPalBillingPolicy.GateCode(gate);
        // يُقالُ في اللوغ بِاسمِه: «لا مُعَرِّفَ Webhook» غَيرُ
        // «تَوقيعٌ فاشِل»، وخَلطُهُما يُرسِل المالِكَ يُفَتِّشُ عَن
        // سِرٍّ خاطِئٍ ومُشكِلَتُه سِرٌّ غائِب.
        log.LogWarning("[PayPal] رِسالَةٌ مَرفوضَة: {Code}", code);
        return Results.BadRequest(new { error = code });
    }

    public static IResult Unreadable(ILogger log)
    {
        log.LogWarning("[PayPal] جِسمٌ مُوَثَّقٌ لكِنّ غَيرُ مَقروء — لا id/event_type.");
        return Results.BadRequest(new { error = UnreadableCode });
    }

    /// <summary>
    /// <para><b>قَرارٌ بِلا كِتابَة — ويُقالُ سَبَبُه</b>. و‏200 لا
    /// ‏4xx: الرِسالَةُ وَصَلَت صَحيحَةً وفُهِمَت، وقَرارُنا أَلّا
    /// نَفعَل. ورَدُّ خَطَإٍ هُنا يَجعَل PayPal تُعيدُها إلى الأَبَد
    /// على حَدَثٍ لا يَعنينا.</para>
    ///
    /// <para><b>والسَطرُ هُوَ المُنتَج</b> في حالَةِ
    /// <c>UnknownTenant</c>: مالٌ وَصَلَ وَسايِل ولا يُعرَف
    /// لِمَن — <b>يُقالُ بِصَوتٍ ولا يُبتلَع</b>، ويُسَوّى بِضَبطِ
    /// باقَةِ المَتجَرِ مِن <c>/admin</c> ثُمَّ إعادَةِ إرسالِ
    /// الرِسالَةِ مِن لَوحَةِ PayPal.</para>
    /// </summary>
    public static IResult NoWrite(ILogger log, PayPalWebhookEvent e, PayPalBillingDecision d)
    {
        // ‏(‏2026-11-05، E-1) واشتِراكٌ ثانٍ يَخصِمُ المَتجَرَ مالٌ يَصِلُ ولا يُمَدِّد — يُقالُ بِصَوتٍ كَالمُستَأجِرِ المَجهول.
        if (d.Action is PayPalBillingAction.UnknownTenant or PayPalBillingAction.ForeignSubscription)
            log.LogError("[PayPal] {Action} — الحَدَث {EventId} ({Type}): {Reason}",
                d.Action, e.EventId, e.EventType, d.ReasonAr);
        else
            log.LogInformation("[PayPal] {Action} — الحَدَث {EventId} ({Type}): {Reason}",
                d.Action, e.EventId, e.EventType, d.ReasonAr);

        return Results.Ok(new { action = d.Action.ToString(), applied = false });
    }

    public static IResult Applied(ILogger log, PayPalWebhookEvent e, PayPalBillingDecision d)
    {
        log.LogInformation("[PayPal] {Action} — {Slug} حَتّى {Expires:yyyy-MM-dd}: {Reason}",
            d.Action, e.TenantSlug, d.NewExpiresAt, d.ReasonAr);
        return Results.Ok(new { action = d.Action.ToString(), applied = true });
    }

    /// <summary>سَطرُ تَدقيقٍ لِكُلّ تَمديدٍ وكُلّ إيقافِ تَجديد —
    /// «لا قَرارَ إداريٌّ بِلا أَثَر»، وتَحريكُ تاريخِ انتِهاءِ مَتجَرٍ
    /// قَرارٌ إداريٌّ ولَو كانَ فاعِلُه آلَة.</summary>
    public static Task AuditAsync(
        Services.Audit.AuditWriter audit, PayPalWebhookEvent e,
        PayPalBillingDecision d, HttpContext http)
        => audit.WriteAsync(
            e.TenantSlug ?? Services.Subscriptions.PayPalBillingService.UnknownTenantScope,
            actorId: null, actorName: $"paypal · {e.EventType}",
            Services.Subscriptions.PayPalBillingService.AuditActionFor(d.Action),
            "TenantPlan", e.TenantSlug ?? "",
            note: d.ReasonAr,
            ip: http.Connection.RemoteIpAddress?.ToString(),
            after: $"expiresAt={d.NewExpiresAt:yyyy-MM-dd}; event={e.EventId}");

    /// <summary>
    /// <para><b>مِفتاحُ مَرَّة-واحِدَة عِندَ PayPal
    /// (<c>PayPal-Request-Id</c>) — مُشتَقٌّ حَتمِيّاً مِن المُدخَلاتِ
    /// الثابِتَةِ وَحدَها.</b></para>
    ///
    /// <para><b>وكانَ يَحمِلُ الوَقت، وهذا عَطَبٌ لا اصطِلاح</b>: الصيغَةُ
    /// السابِقَةُ <c>$"plan-link:{slug}:{now:yyyyMMddHHmm}"</c> تَجعَل
    /// <b>نَقرَتَينِ في دَقيقَتَينِ مُختَلِفَتَينِ تُنشِئانِ
    /// اشتِراكَين</b> — ومِفتاحُ مَرَّة-واحِدَةٍ مُشتَقٌّ مِن الساعَةِ
    /// لَيسَ مِفتاحَ مَرَّة-واحِدَة. والمُصادَفَةُ وَحدَها هي الَّتي
    /// كانَت تَمنَع الاشتِراكَ الثاني: أَن تَقَعَ النَقرَتانِ في
    /// الدَقيقَةِ ذاتِها. <b>ونَفسُ الاشتِقاقِ كانَ سَيُستَعمَل على
    /// <c>/capture</c></b> — أَي خَطَرٌ ماليٌّ مُباشِر (‏ADR-006 §٤).</para>
    ///
    /// <para><b>والصيغَةُ الجَديدَةُ نَفسُ صيغَةِ جارَتِها</b>
    /// <c>PayPalCatalogPolicy.PlanRequestId</c> في المِلَفِّ المُجاوِر:
    /// بَصمَةٌ ثابِتَةٌ عَبرَ العَمَلِيّات مِن السلاجِ ومُعَرِّفِ
    /// الخُطَّة. فَنَقرَتانِ على نَفسِ المَتجَرِ بِنَفسِ الخُطَّةِ
    /// ⇒ <b>اشتِراكٌ واحِد</b>، وتَغييرُ الخُطَّةِ ⇒ اشتِراكٌ جَديدٌ
    /// حينَ يُرادُ فِعلاً.</para>
    /// </summary>
    public static string LinkKey(string slug, string payPalPlanId)
        => "wsl-s-" + PayPalCatalogPolicy.Fingerprint(
            (slug ?? "").Trim().ToLowerInvariant(), (payPalPlanId ?? "").Trim());

    /// <summary>فَشَلُ إنشاءِ الرابِط — <b>تَحويلٌ لا JSON</b>: هذِه
    /// نُقطَةُ نَموذَجٍ في <c>/admin</c> يُنادِيها مُتَصَفِّحٌ، لا
    /// آلَة. (والطَبَقَةُ ١٠ تَمنَع التَحويلَ تَحتَ <c>/api/v1</c>
    /// وَحدَها، ولِهذا السَبَبِ بِعَينِه.)</summary>
    ///
    /// <para><b>والرَمزُ يُهرَّب</b>: مِنه ما هُوَ رِسالَةُ PayPal
    /// نَفسِها بِرَمزِها ونَصِّها (وفيها مَسافاتٌ وأَقواسٌ وعَرَبِيَّة)،
    /// ورِسالَةٌ غَيرُ مُهَرَّبَةٍ في مَسارٍ تُنتِج عُنواناً مَكسوراً
    /// فَتَضيع العِلَّةُ الَّتي كانَت تُقال. وتَهريبُ رَمزٍ ASCII
    /// (‏<c>paypal_unavailable</c>) يُعطي نَفسَه حَرفاً — فَلا يَتَغَيَّر
    /// سُلوكُ ما كانَ.</para>
    public static IResult LinkFailed(string slug, string code)
        => Results.Redirect($"/admin/tenants/{slug}/plan?err={Uri.EscapeDataString(code)}");

    /// <summary>فَشَلُ طَلَبِ الرابِطِ مِن صاحِبِ المَتجَر — عَودَةٌ إلى
    /// الاستوديو بِرَمزٍ مُهَرَّبٍ يَقرَؤُه <c>StudioHome</c>.</summary>
    public static IResult OwnerLinkFailed(string code)
        => Results.Redirect($"/studio?err={Uri.EscapeDataString(code)}");
}
