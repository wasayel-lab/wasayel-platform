using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Server;
using Marten;
using Microsoft.AspNetCore.Http;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

/// <summary>
/// مُصادَقَة studio على مُستَوى المَنصَّة (مُنفَصِلَة عَن مُصادَقَة المَتاجِر).
/// تُخَزِّن <see cref="StudioUser"/> تَحت tenant "_studio" وَتَكتُب cookie
/// ".acommerce.studio". تُعيد استِخدام <c>AuthHandlers</c> بِـ tenant = "_studio":
/// نَفسُ تَوليدِ الرَمزِ وتَجزئَتِه ومُهلَتِه وحُدودِ مُعَدَّلِه.
///
/// <para><b>ما كانَ وما صار (‏2026-08-23)</b>: كانَ التَحَقُّقُ
/// <c>code.Trim() != DevCode</c> حَيثُ <c>DevCode = "123456"</c> ثابِتٌ
/// <b>بِلا شَرطِ بيئَة</b> — وهذا البابُ هُوَ المَوضِعُ الوَحيدُ الَّذي
/// يُنتِج جَلسَةَ مُشرِفِ مَنَصَّة. صارَ الرَمزُ يُطلَب عَبر قَناةٍ
/// مُسَجَّلَة (‏<see cref="AuthChannelSelection"/>)، عَشوائِيّاً مُجَزَّأً
/// بِمُهلَة؛ والثابِتُ <b>حُذِف</b>، فَلا سَبيلَ لَه إلى الإنتاجِ ولا إلى
/// التَطويرِ إلّا مِن <c>DevHintCode</c> لِقَناةٍ مُحاكيَة.</para>
/// </summary>
public sealed class StudioAuth
{
    public const string Tenant = "_studio";
    public const string CookieName = ".acommerce.studio";

    /// <summary>اسمُ كوكيِّ جَلسَةِ الاستوديو كَما يُكتَبُ ويُقرَأُ عَلى طَلَبٍ آمِنٍ أَو غَيرِه (‏2026-11-07، ADR-050 §٥ · W13-4·C2c·2) — نَظيرُ
    /// <c>AuthSession.CookieNameFor</c>، يَسأَلُه <see cref="Load"/> و<see cref="WriteCookie"/> و<see cref="DeleteCookie"/> وجَزيرَتا الوَكيل.</summary>
    /// <remarks>‏(‏2026-11-07، ADR-050 §٥ · W13-4·C2c·2) وعَلى طَلَبٍ آمِنٍ بِالبادِئَةِ <c>AuthSession.HostPrefix</c> — كوكيُّ المَتجَرِ نَفسُه.</remarks>
    public static string CookieNameFor(bool secure) => secure ? AuthSession.HostPrefix + CookieName : CookieName;

    /// <summary>الاسمُ عَلى هذا الطَلَب — بِقَرارِ <c>AuthSession.SecureFor</c> نَفسِه الَّذي يَضبِطُ <c>Secure</c>.</summary>
    public static string CookieNameOn(HttpRequest? request) => CookieNameFor(AuthSession.SecureFor(request));

    private readonly IHttpContextAccessor _http;
    public StudioAuth(IHttpContextAccessor http) => _http = http;

    public Guid? UserId { get; private set; }
    public string? UserName { get; private set; }
    public bool IsAuthenticated => UserId.HasValue;

    /// <summary>يُحَمِّل الحالَة مِن cookie الطَّلَب الحاليّ.</summary>
    public void Load()
    {
        var ctx = _http.HttpContext;
        if (ctx is null) return;
        var name = CookieNameOn(ctx.Request);
        var token = AuthSession.CookieValue(ctx.Request, name);
        var parsed = AuthHandlers.ParseToken(token);
        if (parsed is null || parsed.Value.TenantSlug != Tenant) { Clear(); return; }
        UserId = parsed.Value.UserId;
        UserName = AuthSession.CookieValue(ctx.Request, name + ".name");
    }

    public void Clear() { UserId = null; UserName = null; }

    // ─── طَلَبُ الرَمز — عَبر القَناة المُسَجَّلَة وَحدَها ──────────────

    /// <summary>يُطَبِّع المُعَرِّف بِحَسَب طَريقَتِه. البَريد بِـ
    /// <see cref="EmailAddress.Normalize"/> — <b>نَفسِ الدالَّةِ بِعَينِها</b>
    /// الَّتي يُطَبِّعُ بِها <see cref="PlatformAdminGrant"/> قَبلَ المَنح.
    /// انحِرافُ المَوضِعَينِ يَمنَح الصَلاحِيَّةَ لِعُنوانٍ لا يُطابِقُه
    /// الدُخول — ثَغرَةً صامِتَةً بِلا رِسالَةِ خَطَإ.</summary>
    public static string NormalizeSubject(StudioAuthMethod method, string? subject)
        => method == StudioAuthMethod.Email
            ? EmailAddress.Normalize(subject ?? "")
            : (subject ?? "").Trim();

    /// <summary>يُصدِر رَمزاً ويُرسِلُه بِالهاتِف. يُعيد تَلميحَ المُحاكي
    /// (‏<c>null</c> مَع مُزَوِّدٍ فِعليّ). يَرمي <see cref="InvalidOperationException"/>
    /// عِندَ تَجاوُزِ الحَدّ، ويُمَرِّرُ ما تَرميه القَناةُ عِندَ فَشَلِ
    /// الإرسال.</summary>
    /// <remarks>‏(‏2026-11-12، الموجَة ١٣ W13-6·١١ — ADR-051 §١٨) <b>النِداءُ مَعدود</b>: المَتجَرُ المَنَصَّةُ نَفسُها (<c>_platform</c>)، ومُعَرِّفُ الطَلَبِ مُعَرِّفُ نِداءٍ
    /// جَديد — فَكُلُّ إرسالٍ عَمَلِيَّتُه (التَصميم §6.2).</remarks>
    public static async Task<string?> SendPhoneCodeAsync(
        IOtpChannel channel, string phone, CancellationToken ct = default)
        => await SendAsync(StudioAuthMethod.Phone, phone, channel.DevHintCode,
            (code, token) => channel.SendOtpAsync(
                ACommerce.Platform.Shared.Metering.ProviderCall.ForChannel(ACommerce.Platform.Shared.Metering.OutboundUnits.OtpSmsSend,
                    ACommerce.Platform.Shared.Metering.MeterSentinels.Platform, ACommerce.Platform.Shared.Metering.ProviderCall.FreshRequestId()),
                AuthHandlers.PhoneDestination(phone), code, token), ct);

    /// <summary>نَظيرُه لِلبَريد — نَفسُ الجِسمِ بِقَناةٍ أُخرى.</summary>
    /// <remarks>‏(‏2026-11-12، W13-6·١٢ — ADR-051 §١٩) والنِداءُ مَعدودٌ كَأَخيه: <c>_platform</c> ومُعَرِّفُ نِداءٍ جَديد.</remarks>
    public static async Task<string?> SendEmailCodeAsync(
        IEmailOtpChannel channel, string email, CancellationToken ct = default)
        => await SendAsync(StudioAuthMethod.Email, email, channel.DevHintCode,
            (code, token) => channel.SendOtpAsync(
                ACommerce.Platform.Shared.Metering.ProviderCall.ForChannel(ACommerce.Platform.Shared.Metering.OutboundUnits.OtpEmailSend,
                    ACommerce.Platform.Shared.Metering.MeterSentinels.Platform, ACommerce.Platform.Shared.Metering.ProviderCall.FreshRequestId()),
                email, code, token), ct);

    /// <summary><b>والرَمزُ يُمَرَّر ولا يُلتَقَط</b>: كانَ الـ<c>ct</c>
    /// مَحبوساً في المُغلَق (‏<c>closure</c>) بَينَما المُهلَةُ تُقاس على
    /// رَمزٍ آخَر — فَلا يَصِل الإلغاءُ إلى القَناة. الآنَ يَصنَع
    /// <see cref="OtpSendGuard"/> الرَمزَ ويُمَرِّرُه إلى الإرسالِ نَفسِه،
    /// فَالمُهلَةُ تَقطَع فِعلاً لا اسماً.</summary>
    private static async Task<string?> SendAsync(
        StudioAuthMethod method, string subject, string? devHint,
        Func<string, CancellationToken, Task> send, CancellationToken ct)
    {
        // ‏(‏2026-10-24، تَدقيقُ الإطلاق lens-security-3) الجَوّالُ يُعَدُّ بِرَقَمِه لا بِكِتابَتِه (`PhoneDestination`)، ثُمَّ سَقفُ المَنَصَّة —
        // والمَوضوعُ (المُحاوَلَةُ والمُستَخدِم) يَبقى كَما كُتِب.
        var counted = method == StudioAuthMethod.Phone ? AuthHandlers.PhoneDestination(subject) : subject;
        if (!AuthHandlers.TryConsumeSendQuota($"{Tenant}|{counted}")
            || !AuthHandlers.TryConsumeGlobalSendQuota(AuthHandlers.GlobalSendsPerHour))
            throw new InvalidOperationException("rate_limited");
        var code = AuthHandlers.NewCode(devHint);
        AuthHandlers.IssueAttempt(Tenant, subject, code, StudioAuthDoor.Kind(method));
        // نَفسُ حارِسِ الأُنبوبِ الَّذي يَمُرّ بِه بابُ المُستَأجِرين —
        // ‏`OtpSendGuard`. بابُ الاستوديو عَلِقَ ‏90+ ثانِيَة في الإنتاج.
        await OtpSendGuard.SendWithinAsync(token => send(code, token), ct);
        return devHint;
    }

    // ─── التَحَقُّق ────────────────────────────────────────────────────

    /// <summary>يَستَهلِك الرَمزَ ثُمَّ يُنشِئ أَو يُحَمِّل المُستَخدِمَ
    /// بِمُعَرِّفِه، يَكتُب الـcookie، ويُعيد الـuser. <c>null</c> = رَمزٌ
    /// خاطِئٌ أَو مُنتَهٍ أَو مُعَرِّفٌ فارِغ.
    ///
    /// <para><b>والبَريدُ مِفتاحُ هُوِيَّةٍ مُستَقِلّ</b> لا يُخلَط بِبَحثِ
    /// الهاتِف — وإلّا لَالتَقَطَ بَحثُ البَريدِ الفارِغِ أَوَّلَ مُستَخدِمِ
    /// هاتِف. نَفسُ عِلَّةِ <c>AuthHandlers.GetOrCreateUserAsync</c>
    /// و<c>PlatformAdminSeeder</c>.</para></summary>
    public static async Task<StudioUser?> VerifyAsync(
        IDocumentStore store, HttpResponse res,
        StudioAuthMethod method, string subject, string code)
    {
        var user = await VerifyUserAsync(store, method, subject, code);
        if (user is not null) WriteCookie(res, user);
        return user;
    }

    /// <summary>نَواةُ التَحَقُّقِ نَفسُها بِلا <c>HttpResponse</c>: تَستَهلِك الرَمزَ وَالحِصَّة، تُنشِئ أَو تُحَمِّل المُستَخدِم،
    /// وَتَحفَظ <c>LastLoginAt</c>؛ ولا تَكتُب كوكي. يَستَهلِكها سَطحُ الويب (ثُمَّ يَكتُب الكوكي) وَتَطبيقُ أَندرويد
    /// (الَّذي يُصَدِّر Bearer token بَعدَها).</summary>
    public static async Task<StudioUser?> VerifyUserAsync(
        IDocumentStore store, StudioAuthMethod method, string subject, string code,
        CancellationToken ct = default)
    {
        subject = NormalizeSubject(method, subject);
        if (string.IsNullOrEmpty(subject)) return null;
        if (!AuthHandlers.TryConsumeVerifyQuota($"{Tenant}|{subject}")) return null;
        if (!AuthHandlers.ConsumeAttempt(
                Tenant, subject, (code ?? "").Trim(), StudioAuthDoor.Kind(method)))
            return null;

        await using var s = store.LightweightSession(Tenant);
        // ‏(‏2026-10-28، قَرارُ المالِك د57 «أ»؛ ‏ADR-044) الجَوّالُ كَما كُتِبَ أَوَّلاً ثُمَّ مُوَحَّداً، والجَديدُ يُكتَبُ مُوَحَّداً — قاعِدَةُ دُخولِ العُضوِ بِعَينِها
        // (`PhoneNumber`)؛ كانَ `u.Phone == subject` و`Phone = subject` (تَوصيفُه `d72e34e`). والمَوضوعُ (المُحاوَلَةُ والحِصَّة) كَما كُتِب.
        var phoneForms = PhoneNumber.LookupForms(subject).ToArray();
        var user = method == StudioAuthMethod.Email
            ? (await s.Query<StudioUser>().Where(u => u.Email == subject).ToListAsync(ct))
                .FirstOrDefault()
            : PhoneNumber.Pick(await s.Query<StudioUser>().Where(u => phoneForms.Contains(u.Phone)).ToListAsync(ct), u => u.Phone, subject);
        var isNewUser = user is null;
        user ??= method == StudioAuthMethod.Email
            ? new StudioUser { Id = Guid.NewGuid(), Email = subject }
            : new StudioUser { Id = Guid.NewGuid(), Phone = PhoneNumber.Canonical(subject) };
        if (isNewUser) StudioTrialPolicy.StartTrial(user, DateTime.UtcNow);
        user.LastLoginAt = DateTime.UtcNow;
        s.Store(user);
        await s.SaveChangesAsync(ct);
        return user;
    }

    /// <summary><b>الكوكيّانِ بِصِفاتِ كوكي المَتجَرِ نَفسِها</b> (‏2026-10-24، تَدقيقُ الإطلاق lens-security-6، كُبرى): كانَ كوكي الجَلسَةِ
    /// — وهُوَ وَحدَه يُنتِجُ جَلسَةَ مُشرِفِ المَنَصَّة — بِلا <c>Secure</c>، وكوكي الاسمِ بِلا <c>HttpOnly</c> ولا <c>Secure</c> ولا <c>SameSite</c>.
    /// صارا <c>HttpOnly</c>/<c>Lax</c>/<c>Secure</c> بِقَرارِ <c>AuthSession.SecureFor</c> لِطَلَبِ هذا الرَدّ (HTTP المَحَلِّيُّ بِلا Secure كَما
    /// كان). والاسمُ لا يَقرَؤُه سِكربت: الخادِمُ وَحدَه (<see cref="Load"/>). مَحروسٌ في <c>AuthCookieFlagsTests</c>.</summary>
    public static void WriteCookie(HttpResponse res, StudioUser user)
    {
        var token = AuthHandlers.MakeToken(user.Id, Tenant, user.SessionVersion);
        var opts = new CookieOptions
        {
            HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax,
            Secure = AuthSession.SecureFor(res.HttpContext.Request),
            Path = "/", Expires = DateTimeOffset.UtcNow.AddDays(30)
        };
        var name = CookieNameOn(res.HttpContext.Request);
        res.Cookies.Append(name, token, opts);
        res.Cookies.Append(name + ".name", user.FullName, opts);
    }

    public static void DeleteCookie(HttpResponse res)
    {
        // المَحوُ بِصِفَةِ الكِتابَةِ نَفسِها — نَسَقُ `AuthSession.ClearCookie`.
        var opts = new CookieOptions { Path = "/", Secure = AuthSession.SecureFor(res.HttpContext.Request) };
        var name = CookieNameOn(res.HttpContext.Request);
        res.Cookies.Delete(name, opts);
        res.Cookies.Delete(name + ".name", opts);
        // ‏(‏2026-11-11، SEC-C2c-R3-3 — يُلحَقُ) وعَلى HTTPS الاسمُ القَديمُ مَعَه — كَوكيُّ المَتجَرِ نَفسُه (`AuthSession.ClearCookie`): جَلسَةُ مُشرِفٍ قَبلَ `__Host-` لا تَعودُ بِتَراجُع.
        if (opts.Secure)
        {
            var legacy = CookieNameFor(false);
            res.Cookies.Delete(legacy, opts);
            res.Cookies.Delete(legacy + ".name", opts);
        }
    }
}
