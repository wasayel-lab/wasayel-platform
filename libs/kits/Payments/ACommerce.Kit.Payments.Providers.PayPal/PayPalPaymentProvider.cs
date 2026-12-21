using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ACommerce.Kit.Payments.Providers.PayPal;

/// <summary>
/// <para><b>مُزَوِّدُ PayPal — الثالِثُ بِجِوارِ Moyasar وNoon، ولِتَدَفُّقٍ
/// آخَر.</b> ذانِكَ لِمَدفوعاتِ مُشتَري المَتجَر (‏KSA، بِطاقات)، وهذا
/// لِـ<b>اشتِراكِ المُستَأجِرِ في وَسايِل</b>. ونَفسُ نَمَطِهِما حَرفاً:
/// خِياراتٌ + <c>AddHttpClient</c> بِمُهلَة + رَميٌ عِندَ الفَشَل، ولا
/// حُزمَةَ SDK — HTTP خامٌّ إلى واجِهَةٍ مُوَثَّقَة.</para>
///
/// <para><b>وما لا يُنَفَّذ يُقالُ بِاسمِه</b>: الحَجزُ والخَصمُ
/// والاستِردادُ يَرمونَ <see cref="NotSupportedException"/> <b>تُسَمّي
/// البَديل</b>. وتَنفيذٌ شَكليٌّ يُرجِع <c>true</c> أَخطَرُ مِن
/// رَمي: يَجعَل استِرداداً لَم يَقَع يَبدو واقِعاً.</para>
/// </summary>
public sealed class PayPalPaymentProvider : IPaymentProvider
{
    // ─── نِقاطُ الواجِهَة — مُثَبَّتَةٌ لِيَقرَأَها الاختِبارُ بَدَلَ
    //     أَن يَنسَخَها ───────────────────────────────────────────────
    public const string TokenPath         = "/v1/oauth2/token";
    public const string SubscriptionsPath = "/v1/billing/subscriptions";
    public const string VerifySignaturePath = "/v1/notifications/verify-webhook-signature";
    public const string CapturesPath      = "/v2/payments/captures";

    /// <summary>كاتالوجُ المُنتَجات — <c>POST</c> يُنشِئ، وهُوَ ما
    /// يُغني عَن صَفحَةِ المُنتَجاتِ في اللَوحَة.</summary>
    public const string ProductsPath      = "/v1/catalogs/products";

    /// <summary>خُطَطُ الفَوتَرَة — والمُعَرِّفُ العائِدُ مِنها
    /// (‏<c>P-…</c>) هُوَ ما يُخَزَّن ويُمَرَّر إلى إنشاءِ
    /// الاشتِراك.</summary>
    public const string PlansPath         = "/v1/billing/plans";

    /// <summary><b>طَلَباتُ الدَفعِ المَرِنَة — Orders v2</b> (‏ADR-006).
    /// <c>POST</c> يُنشِئ طَلَباً بِمَبلَغِه ويُعيد رابِطاً مُستَضافاً،
    /// و<c>POST {OrdersPath}/{id}/capture</c> يَلتَقِط.</summary>
    public const string OrdersPath        = "/v2/checkout/orders";

    /// <summary>مَسارُ الالتِقاطِ لِطَلَبٍ بِعَينِه — <b>مَوضِعٌ واحِدٌ
    /// يَقرَؤُه المُنتِجُ والمُختَبِر</b> بَدَلَ سِلسِلَةٍ تُركَّبُ في
    /// مَوضِعَين.</summary>
    public static string CapturePathFor(string orderId)
        => $"{OrdersPath}/{orderId}/capture";

    /// <summary>‏<c>Prefer: return=representation</c> — كُلُّ أَمثِلَةِ
    /// الالتِقاطِ في المُواصَفَةِ (بِما فيها المَوسومَةُ «‏Minimal
    /// Representation») تُظهِر <c>payments.captures[]</c> كامِلاً،
    /// <b>ونَصُّ الاستِجابَةِ ‏201 يَقول «‏By default, the response is
    /// minimal»</b>. مُتَناقِضٌ ولَم يُفصَل بِنِداءٍ حَقيقيّ — <b>فَيُرسَل
    /// الرَأس: كُلفَتُه صِفرٌ واليَقينُ يَستَحِقّ</b>.</summary>
    public const string PreferHeader = "Prefer";
    public const string PreferRepresentation = "return=representation";

    /// <summary>اسمُ العَميلِ المُطَبَّع — التَسجيلُ والحَلُّ يَقرَآنِه
    /// مِن هُنا.</summary>
    public const string HttpClientName = "paypal";

    /// <summary>رَأسُ مَرَّة-واحِدَة عِندَ PayPal — <b>يَحفَظُه الخادِمُ
    /// ‏72 ساعَة</b>، وإعادَةُ المُحاوَلَةِ بِلا مِفتاحٍ تُنشِئ خُطَّةً
    /// (أَو اشتِراكاً) ثانِياً. مَوضِعٌ واحِدٌ يَقرَؤُه المُنتِجُ
    /// والمُختَبِر.</summary>
    public const string RequestIdHeader = "PayPal-Request-Id";

    // ‏(‏2026-11-12، الموجَة ١٣ W13-6·١٤ — ADR-051 §١٩؛ التَصميم §3.4 و§6.1–§6.2؛ تَوصيفُه `PaymentsRequestShapeCharacterizationTests`): **لا `HttpClient` هُنا** —
    // `ProviderHttp<PayPalPaymentProvider>` مالِكُه. والعَمَلِيّاتُ المَعدودَةُ الخَمسُ (الخُطَّة، الرابِط، الطَلَب، الالتِقاط، التَحَقُّقُ مِن التَوقيع) تَأخُذُ
    // `ProviderCall` أَوَّلَ وُسَطائِها والعُدَّةُ تَسِمُه بِاسمِها، ومُعَرِّفُ الطَلَبِ مِفتاحُ PayPal نَفسُه (`PayPal-Request-Id`) — حَتّى الخُطَّة الَّتي لا يُعرَفُ مِفتاحُها
    // إلّا بَعدَ المُنتَج (`ProviderCall.Keyed`). والرَمزُ ومُنتَجُ الكاتالوجِ نِداءانِ مُساعِدانِ لا يُعَدّان (`oauth_token`، `catalog_product`)، وعُضوا الواجِهَةِ بِلا
    // مُنادٍ (`CancelSubscriptionAsync`، `GetInvoiceAsync`) مُساعِدانِ بِسَبَبِ دَينِهِما (`uncalled_member`). وعُضوُ الواجِهَةِ `CreateSubscriptionAsync` بِلا
    // `ProviderCall` صَريحٌ يَبني نِداءَه مِن طَلَبِه (المَتجَرُ في `CustomerId` ومِفتاحُ مَرَّة-واحِدَة) — فَلا طَريقَ إلى PayPal بِلا عَدّ.
    // ‏(‏2026-11-13، مُراجَعَةُ المَرحَلَةِ ج الثالِثَة · M6C-RULES-R3-1 — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) **صارَ عُضوُ الواجِهَةِ ذاكَ مُساعِداً ثالِثاً بِسَبَبِ دَينِه**
    // (`uncalled_member`) لا نِداءً مَعدوداً يُخَمِّنُ المَتجَرَ مِن طَلَبِه: صِفرُ مُنادٍ لَه في وَقتِ التَشغيل، ومَقعَدُه في G6c، وPayPal لا يُحَلُّ عَلى `IPaymentProvider` (G6d).
    private readonly PayPalOptions _opts;
    private readonly ProviderHttp<PayPalPaymentProvider> _http;
    private readonly PayPalTokenCache _tokens;
    private readonly ILogger<PayPalPaymentProvider> _logger;
    private readonly string _baseUrl;

    public PayPalPaymentProvider(
        IOptions<PayPalOptions> opts, ProviderHttp<PayPalPaymentProvider> http,
        PayPalTokenCache tokens, ILogger<PayPalPaymentProvider> logger)
    {
        _opts = opts.Value;
        _http = http;
        _tokens = tokens;
        _logger = logger;

        // فَشَلٌ عِندَ التَركيبِ لا عِندَ الطَلَب، ويُسَمّي مِفتاحَ
        // التَهيئَة — نَفسُ شَكلِ `BrevoEmailChannel`. ورِسالَةٌ تَقول
        // «فَشِل الدَفع» عِندَ أَوَّلِ دافِعٍ أَسوَأُ مِن إقلاعٍ يَشتَكي.
        if (string.IsNullOrWhiteSpace(_opts.ClientId))
            throw new InvalidOperationException(
                $"PayPal ClientId غَير مُعَرَّف ({PayPalEnvironment.ClientIdKey}).");
        if (string.IsNullOrWhiteSpace(_opts.ClientSecret))
            throw new InvalidOperationException(
                $"PayPal ClientSecret غَير مُعَرَّف ({PayPalEnvironment.ClientSecretKey}).");

        _baseUrl = PayPalEnvironment.BaseUrlFor(_opts.Environment)
            ?? throw new InvalidOperationException(
                $"PayPal Environment «{_opts.Environment}» خارِجَ المَعجَم " +
                $"({PayPalEnvironment.Sandbox}/{PayPalEnvironment.Live}) — " +
                $"اضبِط {PayPalEnvironment.EnvironmentKey}.");
    }

    public string ProviderName => "PayPal";

    /// <summary>المُضيفُ المُختار — يَقرَؤُه الاختِبارُ فَلا يَبقى
    /// «‏sandbox أَم live» دَعوى.</summary>
    public string BaseUrl => _baseUrl;

    // ═══ الرَمز ═══════════════════════════════════════════════════════

    /// <summary>
    /// <para><b>‏OAuth2 <c>client_credentials</c> — مَرَّةً لِكُلّ
    /// ثَماني ساعاتٍ لا مَرَّةً لِكُلّ نِداء.</b> التَخزينُ في
    /// <see cref="PayPalTokenCache"/> المُفرَدَة، لِأَنّ هذا الصِنفَ
    /// عابِرٌ بِتَسجيلِ <c>AddHttpClient</c>.</para>
    ///
    /// <para>والاعتِمادُ يُرسَل <c>Basic</c> — نَفسُ شَكلِ Moyasar،
    /// و<b>لا يُكتَبُ في لوغ</b>.</para>
    /// </summary>
    public Task<string> AccessTokenAsync(CancellationToken ct = default)
        => _tokens.GetAsync(FetchTokenAsync, DateTimeOffset.UtcNow, ct);

    private async Task<(string Token, int ExpiresInSeconds)> FetchTokenAsync(CancellationToken ct)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Post, _baseUrl + TokenPath)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials"
            })
        };
        msg.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_opts.ClientId}:{_opts.ClientSecret}")));

        using var resp = await SendAsync(Helper(ProviderHelperReasons.OauthToken), msg, ct);
        if (!resp.IsSuccessStatusCode)
        {
            _logger.LogError("[PayPal] فَشِل طَلَبُ الرَمز {Status}", resp.StatusCode);
            throw new InvalidOperationException($"PayPal فَشِل طَلَبُ الرَمز: {(int)resp.StatusCode}");
        }

        var dto = await resp.Content.ReadFromJsonAsync<TokenDto>(cancellationToken: ct);
        if (dto is null || string.IsNullOrWhiteSpace(dto.access_token))
            throw new InvalidOperationException("PayPal رَدَّ بِلا access_token.");

        return (dto.access_token, dto.expires_in);
    }

    private async Task<HttpRequestMessage> AuthorizedAsync(
        HttpMethod method, string path, CancellationToken ct)
    {
        var msg = new HttpRequestMessage(method, _baseUrl + path);
        msg.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", await AccessTokenAsync(ct));
        return msg;
    }

    // ═══ الكاتالوج: مُنتَجٌ ثُمَّ خُطَّة — بِلا لَوحَة ═════════════════
    //
    // **العِلَّة**: خُطُواتُ `docs/DEPLOY.md` §٢·ج كانَت تَفتَرِض صَفحَةَ
    // المُنتَجات/الخُطَط في لَوحَةِ PayPal، **وقَد تَعَذَّرَ على المالِكِ
    // فَتحُها**. والواجِهَةُ REST تُنشِئُهُما بِنِداءَين — فَاللَوحَةُ
    // تَصير طَريقاً أَوَّلَ لا شَرطاً.
    //
    // **والتَرتيبُ مُلزِمٌ لا تَفضيليّ**: مُنتَجٌ ثُمَّ خُطَّة. مُنشِئُ
    // الخُطَّةِ يَشتَرِط `product_id` قائِماً، فَلا خُطَّةَ بِلا مُنتَج.
    //
    // **والفَشَلُ يَرمي ولا يُرجِع نَتيجَةً صامِتَة** (نَفسُ نَمَطِ
    // `BrevoEmailChannel`): هذا نِداءٌ يُنادِيه **مُشرِفٌ يَنتَظِرُ
    // شاشَة**، لا رِسالَةٌ آلِيَّةٌ تُعيدُها PayPal. ونَتيجَةٌ فارِغَةٌ
    // تَعني «أُنشِئَت خُطَّةٌ لا مُعَرِّفَ لَها» — وذاكَ يُخَزَّن
    // فَيَنكَسِر الدَفعُ بَعدَ أَيّام. والرِسالَةُ **تَحمِل رَمزَ PayPal
    // ونَصَّه** لِيُعرَفَ ما يُصلَح، **ولا تَحمِل سِرّاً** (مُثَبَّتٌ
    // بِاختِبارٍ سالِب).

    /// <summary>
    /// <para><b>يُنشِئ مُنتَجَ الكاتالوجِ ويُعيد مُعَرِّفَه
    /// (‏<c>PROD-…</c>).</b></para>
    ///
    /// <para><b>ولا يُمَرَّرُ <c>id</c> إطلاقاً — وهذا فَخٌّ حَقيقيّ</b>:
    /// مُخَطَّطُ المُنتَجِ يَسمَح بِمُعَرِّفٍ مِن ‏6 إلى ‏50 مِحرَفاً،
    /// لكِنّ <b>مُنشِئَ الخُطَّةِ يَشتَرِط ‏22 مِحرَفاً بِالضَبط</b>
    /// ونَمَط <c>^PROD-[A-Z0-9]*$</c>. فَتَمريرُ SKU خاصٍّ بِنا
    /// <b>يَنجَح في إنشاءِ المُنتَج ثُمَّ تُرفَض الخُطَّة</b> — مُنتَجٌ
    /// يَتيمٌ عِندَ PayPal ورِسالَةُ خَطَإٍ تُشير إلى النِداءِ الخَطَإ.
    /// فَالمُعَرِّفُ يُتركُ لِـPayPal ويُخَزَّنُ ما تُعيدُه.</para>
    /// </summary>
    public async Task<string> CreateCatalogProductAsync(
        PayPalPlanDraft draft, CancellationToken ct = default)
    {
        var dto = await PostForAsync<CatalogIdDto>(Helper(ProviderHelperReasons.CatalogProduct),
            ProductsPath, PayPalCatalogPolicy.ProductRequestId(draft),
            new Dictionary<string, object>
            {
                ["name"]     = draft.TrimmedName,
                ["type"]     = PayPalCatalogPolicy.ProductType,
                ["category"] = PayPalCatalogPolicy.ProductCategory,
            },
            "إنشاءَ مُنتَجِ الكاتالوج", ct);

        return string.IsNullOrWhiteSpace(dto.id)
            ? throw new InvalidOperationException("PayPal رَدَّ بِلا مُعَرِّفِ مُنتَج.")
            : dto.id!;
    }

    /// <summary>
    /// <para><b>يُنشِئ خُطَّةَ الفَوتَرَةِ ويُعيد مُعَرِّفَها
    /// (‏<c>P-…</c>)</b> — وهُوَ ما يُخَزَّن ويُمَرَّر إلى
    /// <see cref="CreateSubscriptionAsync"/> بَعدَ ذلك.</para>
    ///
    /// <para><b>ودَورَةٌ اعتِيادِيَّةٌ واحِدَةٌ بِلا تَجرِبَة</b>:
    /// <c>total_cycles = 0</c> أَي **لا نِهائِيَّة** — وهُوَ المَوضِعُ
    /// الَّذي يُضبَط فيه التَجديدُ الدائِم، لا <c>auto_renewal</c>
    /// المُهمَلَة على الاشتِراك.</para>
    ///
    /// <para><b>والافتِراضانِ يُضبَطانِ صَراحَةً لِأَنَّهُما قاسِيان</b>:
    /// <c>setup_fee_failure_action</c> افتِراضُها <b>CANCEL</b> و
    /// <c>payment_failure_threshold</c> افتِراضُها <b>صِفر</b> — أَي
    /// إلغاءُ اشتِراكِ مَتجَرٍ عِندَ **أَوَّلِ** تَعَثُّرِ بِطاقَة.
    /// فَتُكتَبانِ <c>CONTINUE</c> و<c>3</c> كَما في مِثالِ PayPal
    /// الرَسميّ.</para>
    ///
    /// <para><b>ولا يُرسَل وَصف</b>: حَقلٌ اختِيارِيٌّ يُملَأُ بِنَصٍّ
    /// مُخترَعٍ بَياناتُ مُنتَجٍ لا تُخترَع (القاعِدَة ١٦) — وسَقفُه
    /// هُنا ‏127 لا ‏256 كَوَصفِ المُنتَج، فَرقٌ يُنسى فَيَرتَدُّ
    /// النِداء.</para>
    /// </summary>
    public async Task<string> CreateBillingPlanAsync(
        ProviderCall call, string productId, PayPalPlanDraft draft, CancellationToken ct = default)
    {
        var requestId = PayPalCatalogPolicy.PlanRequestId(productId, draft);
        var dto = await PostForAsync<CatalogIdDto>(Counted(call.Keyed(requestId)),
            PlansPath, requestId,
            new Dictionary<string, object>
            {
                ["product_id"] = productId,
                ["name"]       = draft.TrimmedName,
                ["status"]     = PayPalCatalogPolicy.PlanStatusActive,
                ["billing_cycles"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["tenure_type"]  = PayPalCatalogPolicy.TenureRegular,
                        ["sequence"]     = 1,
                        ["total_cycles"] = PayPalCatalogPolicy.InfiniteCycles,
                        ["frequency"] = new Dictionary<string, object>
                        {
                            ["interval_unit"]  = draft.NormalizedInterval,
                            ["interval_count"] = 1,
                        },
                        ["pricing_scheme"] = new Dictionary<string, object>
                        {
                            ["fixed_price"] = new Dictionary<string, object>
                            {
                                // سِلسِلَةٌ نَصِّيَّةٌ لا رَقَم — نَمَطُ
                                // PayPal يَشتَرِط ذلك حَرفاً.
                                ["value"]         = PayPalCurrencies.Money(
                                                        draft.Amount, draft.NormalizedCurrency),
                                ["currency_code"] = draft.NormalizedCurrency,
                            },
                        },
                    },
                },
                ["payment_preferences"] = new Dictionary<string, object>
                {
                    ["auto_bill_outstanding"]    = true,
                    ["setup_fee_failure_action"] = PayPalCatalogPolicy.SetupFeeFailureAction,
                    ["payment_failure_threshold"] = PayPalCatalogPolicy.PaymentFailureThreshold,
                },
            },
            "إنشاءَ خُطَّةِ الفَوتَرَة", ct);

        return string.IsNullOrWhiteSpace(dto.id)
            ? throw new InvalidOperationException("PayPal رَدَّ بِلا مُعَرِّفِ خُطَّة.")
            : dto.id!;
    }

    /// <summary>نِداءُ إنشاءٍ واحِدٌ: رَأسُ مَرَّة-واحِدَة، وجِسمٌ،
    /// ورَدٌّ يُقرَأ أَو يَرمي بِرَمزِ PayPal ونَصِّه.</summary>
    private async Task<T> PostForAsync<T>(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        string path, string requestId, object body, string whatAr, CancellationToken ct)
        where T : class
    {
        using var msg = await AuthorizedAsync(HttpMethod.Post, path, ct);
        msg.Headers.Add(RequestIdHeader, requestId);
        msg.Content = JsonContent.Create(body);

        using var resp = await SendAsync(send, msg, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
            _logger.LogError("[PayPal] فَشِل {What} {Status}: {Body}", whatAr, resp.StatusCode, raw);
            throw new InvalidOperationException(
                $"PayPal فَشِل {whatAr}: {(int)resp.StatusCode} — {Describe(raw)}");
        }

        return Deserialize<T>(raw)
            ?? throw new InvalidOperationException($"PayPal رَدَّ على {whatAr} بِجِسمٍ غَيرِ مَقروء.");
    }

    /// <summary>رَمزُ الخَطَإ ونَصُّه كَما تَقولُهُما PayPal —
    /// <b>لِيُعرَفَ ما يُصلَح</b>. و«‏422» وَحدَها تُرسِل المالِكَ
    /// يُخَمِّن، و«‏UNIT_AMOUNT_NOT_ALLOWED» تَقولُ لَه أَينَ
    /// المُشكِلَة.</summary>
    private static string Describe(string body)
    {
        var e = Deserialize<ErrorDto>(body);
        var code  = string.IsNullOrWhiteSpace(e?.name) ? "?" : e!.name!;
        var issue = e?.details is { Length: > 0 } && !string.IsNullOrWhiteSpace(e.details[0].issue)
            ? $" [{e.details[0].issue}]" : "";
        var text  = string.IsNullOrWhiteSpace(e?.message) ? "" : $" — {e!.message}";
        return code + issue + text;
    }

    // ═══ الاشتِراك ════════════════════════════════════════════════════

    /// <summary>
    /// <para><b>يُنشِئ اشتِراكاً ويُعيد رابِطَ المُوافَقَة.</b>
    /// <c>req.PlanId</c> هُوَ <c>paypalPlanId</c> مِن تَعريفِ الباقَة،
    /// و<c>req.CustomerId</c> هُوَ <b>سلاجُ المُستَأجِر</b> — يُوضَع في
    /// <c>custom_id</c> فَتَعودُ بِه كُلُّ رِسالَةٍ لاحِقَة. وهذا هُوَ
    /// الرِباطُ الوَحيدُ بَينَ دافِعٍ في PayPal ومَتجَرٍ عِندَنا؛ وبِلا
    /// وَضعِه هُنا تَصير كُلُّ دَفعَةٍ «مُستَأجِراً مَجهولاً».</para>
    ///
    /// <para><b>و<c>MonthlyAmountSar</c> لا يُرسَل — ويُقالُ لِماذا</b>:
    /// السِعرُ يَسكُن في خُطَّةِ PayPal الَّتي أَنشَأَها المالِك، وهُوَ
    /// ما سَتَخصِمُه فِعلاً. فَإرسالُ رَقَمٍ ثانٍ يُنشِئ <b>تَعريفَينِ
    /// لِقيمَةٍ واحِدَة</b> — أَحَدُهُما يُعرَض والآخَرُ يُخصَم، وهُوَ
    /// عَينُ الانجِرافِ الَّذي تَمنَعُه القاعِدَة ٤.</para>
    /// </summary>
    public async Task<SubscriptionResult> CreateSubscriptionAsync(
        ProviderCall call, SubscriptionRequest req, string idempotencyKey, CancellationToken ct = default)
        => await SubscribeAsync(Counted(call.Keyed(idempotencyKey)), req, idempotencyKey, ct);

    /// <summary>‏(‏2026-11-13، مُراجَعَةُ المَرحَلَةِ ج الثالِثَة · M6C-RULES-R3-1 — ADR-051 §١٩) <b>جِسمُ الاشتِراكِ بِلا نِداءٍ مَبنِيٍّ فيه</b>: يُرسِلُ بِما يُعطاه —
    /// المَعدودُ مِن <see cref="CreateSubscriptionAsync(ProviderCall, SubscriptionRequest, string, CancellationToken)"/>، والمُساعِدُ بِسَبَبِ دَينِه مِن عُضوِ الواجِهَة.
    /// والطَلَبُ والجَوابُ بِحَرفِهِما (<c>PaymentsRequestShapeCharacterizationTests</c>).</summary>
    private async Task<SubscriptionResult> SubscribeAsync(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, SubscriptionRequest req, string idempotencyKey, CancellationToken ct)
    {
        using var msg = await AuthorizedAsync(HttpMethod.Post, SubscriptionsPath, ct);

        // ‏PayPal-Request-Id هُوَ مِفتاحُ مَرَّة-واحِدَة عِندَ PayPal —
        // نَفسُ دَورِ `X-Idempotency-Key` في Moyasar، بِاسمٍ آخَر.
        msg.Headers.Add(RequestIdHeader, idempotencyKey);
        var requestBody = new Dictionary<string, object>
        {
            ["plan_id"]   = req.PlanId,
            ["custom_id"] = req.CustomerId,
        };
        if (!string.IsNullOrWhiteSpace(req.ReturnUrl) || !string.IsNullOrWhiteSpace(req.CancelUrl))
        {
            var context = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(req.ReturnUrl)) context["return_url"] = req.ReturnUrl!;
            if (!string.IsNullOrWhiteSpace(req.CancelUrl)) context["cancel_url"] = req.CancelUrl!;
            requestBody["application_context"] = context;
        }
        msg.Content = JsonContent.Create(requestBody);

        using var resp = await SendAsync(send, msg, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
            _logger.LogError("[PayPal] فَشِل إنشاءُ الاشتِراك {Status}: {Body}", resp.StatusCode, body);

            // **الرَمزُ والنَصُّ كَما تَقولُهُما PayPal، لا رَقَمُ
            // الحالَةِ وَحدَه** — ونَفسُ صِياغَةِ مَسارِ الخُطَّةِ
            // حَرفاً، فَيَقرَؤُهُما `PayPalFailure.ScreenCode` بِقاعِدَةٍ
            // واحِدَة. و«‏422» وَحدَها كانَت تَبتَلِع
            // `Merchant not enabled for reference transaction` — وهُوَ
            // **الخَطَأُ الَّذي يُنتَظَر وُقوعُه هُنا بِالذاتِ**: خُطَّةٌ
            // تَنجَح ثُمَّ أَوَّلُ اشتِراكٍ يَفشَل بِعَطَبِ استِحقاق.
            // و`Describe` تَقرَأُ **جِسمَ رَدِّ PayPal وَحدَه** فَلا
            // سِرَّ فيها (مُثَبَّتٌ بِاختِبارٍ سالِب).
            return new SubscriptionResult("", false, default,
                $"PayPal فَشِل إنشاءُ الاشتِراك: {(int)resp.StatusCode} — {Describe(body)}");
        }

        var dto = Deserialize<SubscriptionDto>(body);
        if (dto is null || string.IsNullOrWhiteSpace(dto.id))
            return new SubscriptionResult("", false, default, "PayPal رَدَّ بِلا مُعَرِّفِ اشتِراك.");

        var approve = dto.links?.FirstOrDefault(
            l => string.Equals(l.rel, "approve", StringComparison.OrdinalIgnoreCase))?.href;

        return new SubscriptionResult(
            dto.id,
            IsActive: string.Equals(dto.status, "ACTIVE", StringComparison.Ordinal),
            CurrentPeriodEnd: dto.billing_info?.next_billing_time ?? default,
            FailureReason: null,
            ApproveUrl: approve);
    }

    /// <summary>‏(‏2026-11-12، W13-6·١٤) <b>عُضوُ الواجِهَةِ بِلا <see cref="ProviderCall"/></b> — PayPal لا يُسَجَّلُ عَلى <see cref="IPaymentProvider"/> (<c>PayPalExtensions</c>)
    /// فَلا مُنادِيَ لَه في وَقتِ التَشغيل؛ ويَبني نِداءَه مِن طَلَبِه: المَتجَرُ <c>CustomerId</c> (سلاجُه في <c>custom_id</c>) والمُعَرِّفُ مِفتاحُ مَرَّة-واحِدَة — النِداءُ
    /// الَّذي يَبنيه <c>PayPalGateway</c> بِحَرفِه.</summary>
    /// <remarks>‏(‏2026-11-13، مُراجَعَةُ المَرحَلَةِ ج الثالِثَة · M6C-RULES-R3-1 — ADR-051 §١٩؛ يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) <b>صارَ مُساعِداً بِسَبَبِ دَينِه
    /// (<see cref="ProviderHelperReasons.UncalledMember"/>) كَأَخَوَيه <see cref="CancelSubscriptionAsync"/> و<see cref="GetInvoiceAsync"/></b>: كانَ أَخاً بِلا
    /// <see cref="ProviderCall"/> يُرسِلُ <c>billing.paypal.link.create</c> مَعدوداً ويُخَمِّنُ المَتجَرَ مِن حَقلِ طَلَبٍ (<c>req.CustomerId</c>) — والقاعِدَة ٦ تَجعَلُ
    /// المَتجَرَ في يَدِ مَن يَعرِفُه — وبِلا مُنادٍ في وَقتِ التَشغيل (القاعِدَة ١)، وبِلا مَقعَدٍ في G6c. الآن مَقعَدُه الثامِنَ عَشَرَ (<c>MeterTestSeamTests.UncalledMembers</c>)،
    /// والنِداءُ عَبرَ الواجِهَةِ لا يَبلُغُه لِأَنّ PayPal لا يُحَلُّ عَلى <see cref="IPaymentProvider"/> في المُضيفِ المُرَكَّب (G6d، <c>MeterCompositionTests</c>).</remarks>
    Task<SubscriptionResult> IPaymentProvider.CreateSubscriptionAsync(SubscriptionRequest req, string idempotencyKey, CancellationToken ct)
        => SubscribeAsync(Helper(ProviderHelperReasons.UncalledMember), req, idempotencyKey, ct);

    // ═══ طَلَبُ دَفعٍ مَرِن — Orders v2 (‏ADR-006) ════════════════════
    //
    // **ولا مُزَوِّدَ ثانِياً**: نَفسُ الصِنفِ ونَفسُ `HttpClient`
    // بِمُهلَتِه ونَفسُ `PayPalTokenCache` ونَفسُ نَمَطِ الأَخطاء
    // (‏`PayPalFailure` يَقرَأُ ما تُعيدُه هذِه الدَوالّ). فَما أُضيفَ
    // نِداءانِ لا طَبَقَة.

    /// <summary>
    /// <para><b>يُنشِئ طَلَبَ دَفعٍ ويُعيد رابِطَ الصَفحَةِ
    /// المُستَضافَة.</b> المَبلَغُ والعُملَةُ والوَصفُ ومَرجِعُنا
    /// <b>مُعامَلاتٌ لَحظَةَ الطَلَب</b> — بِلا خُطَّةٍ مُسبَقَةٍ ولا
    /// صَفحَةِ لَوحَة.</para>
    ///
    /// <para><b>ورابِطُ التَحويلِ يُلتَقَط بِوَسمَينِ لا بِواحِد</b>:
    /// طَلَبٌ فيه <c>experience_context</c> — وهُوَ شَكلُنا — يَرُدّ
    /// <c>payer-action</c> و<c>approve</c> <b>غائِبٌ أَصلاً</b>. والكودُ
    /// القائِمُ في <see cref="CreateSubscriptionAsync"/> يَبحَث عَن
    /// <c>approve</c> وَحدَه، <b>فَيُوَسَّع هُنا ولا يُنسَخ</b>
    /// (<see cref="PayPalOrderPolicy.ApproveRels"/>).</para>
    /// </summary>
    public async Task<PayPalOrderResult> CreateOrderAsync(
        ProviderCall call, PayPalOrderDraft draft, string reference, string origin,
        string idempotencyKey, CancellationToken ct = default)
    {
        using var msg = await AuthorizedAsync(HttpMethod.Post, OrdersPath, ct);
        msg.Headers.Add(RequestIdHeader, idempotencyKey);
        msg.Content = JsonContent.Create(
            PayPalOrderPolicy.CreateBody(draft, reference, origin));

        using var resp = await SendAsync(Counted(call.Keyed(idempotencyKey)), msg, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
            _logger.LogError("[PayPal] فَشِل إنشاءُ الطَلَب {Status}: {Body}", resp.StatusCode, body);
            return new PayPalOrderResult("", "", null,
                $"PayPal فَشِل إنشاءُ طَلَبِ الدَفع: {(int)resp.StatusCode} — {Describe(body)}");
        }

        var dto = Deserialize<OrderDto>(body);
        if (dto is null || string.IsNullOrWhiteSpace(dto.id))
            return new PayPalOrderResult("", "", null, "PayPal رَدَّ بِلا مُعَرِّفِ طَلَب.");

        return new PayPalOrderResult(
            dto.id!, dto.status ?? "", LinkFrom(dto.links), FailureReason: null);
    }

    /// <summary>
    /// <para><b>يَلتَقِطُ المالَ لِطَلَبٍ وافَقَ عَلَيه الدافِع.</b>
    /// الجِسمُ <c>{}</c> حَرفاً (<c>requestBody.required: false</c>،
    /// والمِثالُ الرَسميُّ فارِغ).</para>
    ///
    /// <para><b>ورَأسُ مَرَّة-واحِدَة هُنا ضَرورَةٌ مالِيَّةٌ لا
    /// تَرَف</b>: تَوجيهُ PayPal الصَريحُ عِندَ ‏5xx أَو انقِطاعِ شَبَكَة
    /// «‏repeat the same /capture call at least once, with the same
    /// PayPal-Request-Id header as before». وبِدونِه قَد يُلتَقَطُ
    /// المَبلَغُ <b>مَرَّتَين</b>.</para>
    ///
    /// <para><b>ولا يُمَدَّدُ شَيءٌ مِن هُنا</b>: نَجاحُ الالتِقاطِ
    /// إثباتٌ صَحيحٌ لكِنَّه <b>لا يُستَعمَلُ لِلتَمديد</b> — مِفتاحُ
    /// مَرَّة-واحِدَةٍ عِندَنا <c>event_id</c> لا <c>capture_id</c>،
    /// فَكاتِبانِ بِمِفتاحَينِ لا يَرتَطِمانِ يُمَدِّدانِ مَرَّتَين
    /// لِدَفعَةٍ واحِدَة. التَمديدُ يَقَع عِندَ
    /// <c>PAYMENT.CAPTURE.COMPLETED</c> وَحدَه.</para>
    /// </summary>
    public async Task<PayPalCaptureResult> CaptureOrderAsync(
        ProviderCall call, string orderId, string idempotencyKey, CancellationToken ct = default)
    {
        using var msg = await AuthorizedAsync(HttpMethod.Post, CapturePathFor(orderId), ct);
        msg.Headers.Add(RequestIdHeader, idempotencyKey);
        msg.Headers.Add(PreferHeader, PreferRepresentation);
        msg.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        using var resp = await SendAsync(Counted(call.Keyed(idempotencyKey)), msg, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
            _logger.LogError("[PayPal] فَشِل الالتِقاط {Status}: {Body}", resp.StatusCode, body);
            return new PayPalCaptureResult("", "", null,
                $"PayPal فَشِل التِقاطُ الطَلَب: {(int)resp.StatusCode} — {Describe(body)}");
        }

        var dto = Deserialize<CapturedOrderDto>(body);
        var capture = dto?.purchase_units?.FirstOrDefault()?.payments?.captures?.FirstOrDefault();

        // ورَدٌّ ناجِحٌ بِلا مُعَرِّفِ التِقاطٍ **لَيسَ فَشَلاً**: الرَأسُ
        // `Prefer` مُرسَلٌ لكِنّ نَصَّ المُواصَفَةِ يُناقِض أَمثِلَتَها،
        // والالتِقاطُ نَفسُه وَقَع. تَصِلُ الرِسالَةُ بِمُعَرِّفِه.
        return new PayPalCaptureResult(
            capture?.id ?? "", capture?.status ?? dto?.status ?? "",
            capture?.seller_receivable_breakdown?.net_amount?.value,
            FailureReason: null);
    }

    /// <summary>أَوَّلُ رابِطٍ رَمزُه في
    /// <see cref="PayPalOrderPolicy.ApproveRels"/> — <b>لا اسمٌ
    /// واحِد</b>.</summary>
    private static string? LinkFrom(LinkDto[]? links)
        => links is null
            ? null
            : PayPalOrderPolicy.ApproveRels
                .Select(rel => links.FirstOrDefault(
                    l => string.Equals(l.rel, rel, StringComparison.OrdinalIgnoreCase))?.href)
                .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

    /// <summary><b>يُلغي التَجديدَ عِندَ PayPal.</b> ولا يُطفِئ مَتجَراً:
    /// الإخفاءُ عِندَنا مُشتَقٌّ مِن الوَقتِ وَحدَه، فَمَن أَلغى في
    /// مُنتَصَفِ شَهرِه يُكمِلُه (‏ADR-003 §٢-ج).</summary>
    public async Task<bool> CancelSubscriptionAsync(
        string subscriptionId, CancellationToken ct = default)
    {
        using var msg = await AuthorizedAsync(
            HttpMethod.Post, $"{SubscriptionsPath}/{subscriptionId}/cancel", ct);
        msg.Content = JsonContent.Create(new { reason = "cancelled by Wasayel platform admin" });

        using var resp = await SendAsync(Helper(ProviderHelperReasons.UncalledMember), msg, ct);
        if (resp.IsSuccessStatusCode) return true;

        if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
        _logger.LogError("[PayPal] فَشِل إلغاءُ الاشتِراك {Status}", resp.StatusCode);
        return false;
    }

    /// <summary>
    /// <para><b>عَمَلِيَّةُ خَصمٍ واحِدَةٌ مَقروءَةٌ مِن PayPal.</b>
    /// <paramref name="paymentId"/> هُوَ مُعَرِّفُ الـcapture.</para>
    ///
    /// <para><b>والضَريبَةُ صِفرٌ هُنا، ويُقالُ لِماذا</b>: ‏Moyasar
    /// يَشتَقُّ ‏15٪ لِأَنّ البائِعَ سُعوديٌّ والعُملَةُ ريال. وهُنا
    /// الدافِعُ قَد يَكونُ خارِجَ المَملَكَة والعُملَةُ لَيسَت
    /// بِالضَرورَةِ ريالاً، وتَسجيلُ وَسايِل الضَريبيُّ لَيسَ في هذا
    /// المِلَفّ. فَاشتِقاقُ ‏15٪ هُنا <b>رَقَمٌ مُخترَع على فاتورَة</b>
    /// (القاعِدَة ١٦) — والصِفرُ مَعَ <c>SellerVatNumber</c> فارِغاً
    /// يَقول «لَم يُحتَسَب»، ولا يَدَّعي «لا ضَريبَة».</para>
    /// </summary>
    public async Task<Invoice?> GetInvoiceAsync(string paymentId, CancellationToken ct = default)
    {
        using var msg = await AuthorizedAsync(HttpMethod.Get, $"{CapturesPath}/{paymentId}", ct);
        using var resp = await SendAsync(Helper(ProviderHelperReasons.UncalledMember), msg, ct);
        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
            return null;
        }

        var dto = Deserialize<CaptureDto>(await resp.Content.ReadAsStringAsync(ct));
        if (dto is null || string.IsNullOrWhiteSpace(dto.id)) return null;

        var total = decimal.TryParse(dto.amount?.value,
            System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0m;

        return new Invoice(
            dto.id, $"PP-{dto.id}", total, 0m, total,
            "Wasayel", "", dto.create_time ?? default, "");
    }

    // ═══ التَحَقُّقُ مِن تَوقيعِ الرِسالَة ════════════════════════════

    /// <summary>
    /// <para><b>يَسأَل PayPal: أَأَنتِ مَن أَرسَلَ هذا؟</b> ويُرجِع
    /// <c>false</c> عِندَ أَيّ شَكّ — <b>فَشَلٌ مُغلَق</b>: غِيابُ
    /// <c>WebhookId</c>، رَأسٌ ناقِص، رَدٌّ غَيرُ ناجِح، حَقلٌ
    /// مَفقودٌ في الرَدّ، أَو عُطلُ شَبَكَة. كُلُّها «لا».</para>
    ///
    /// <para><b>والجِسمُ يُدرَج بِبايتاتِه لا بِإعادَةِ تَسَلسُل</b>:
    /// <c>webhook_event</c> يُبنى بِلَصقِ النَصِّ الوارِدِ كَما وَصَل
    /// داخِلَ الطَلَب. وإعادَةُ تَسَلسُلِه (فَكٌّ ثُمَّ كِتابَة) تُبَدِّل
    /// تَرتيبَ الحُقولِ وتَنسيقَ الأَرقام، وذاكَ يُفشِل تَحَقُّقاً
    /// صَحيحاً — <b>وفَشَلُ تَحَقُّقٍ صَحيحٍ يَبدو هُجوماً</b>.</para>
    /// </summary>
    public async Task<bool> VerifyWebhookSignatureAsync(
        ProviderCall call, PayPalWebhookHeaders headers, string rawBody, CancellationToken ct = default)
    {
        if (!PayPalEnvironment.CanVerifyWebhooks(_opts))
        {
            _logger.LogError("[PayPal] لا {Key} — تُرفَض الرِسالَةُ بِلا قِراءَة.",
                PayPalEnvironment.WebhookIdKey);
            return false;
        }
        if (!headers.IsComplete)
        {
            _logger.LogWarning("[PayPal] رَأسُ تَوقيعٍ ناقِص — تُرفَض الرِسالَة.");
            return false;
        }
        if (string.IsNullOrWhiteSpace(rawBody)) return false;

        var payload =
            "{" +
            $"\"auth_algo\":{Json(headers.AuthAlgo)}," +
            $"\"cert_url\":{Json(headers.CertUrl)}," +
            $"\"transmission_id\":{Json(headers.TransmissionId)}," +
            $"\"transmission_sig\":{Json(headers.TransmissionSig)}," +
            $"\"transmission_time\":{Json(headers.TransmissionTime)}," +
            $"\"webhook_id\":{Json(_opts.WebhookId)}," +
            $"\"webhook_event\":{rawBody}" +
            "}";

        try
        {
            using var msg = await AuthorizedAsync(HttpMethod.Post, VerifySignaturePath, ct);
            msg.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var resp = await SendAsync(Counted(call), msg, ct);
            if (!resp.IsSuccessStatusCode)
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized) _tokens.Invalidate();
                _logger.LogWarning("[PayPal] تَحَقُّقُ التَوقيعِ رَدَّ {Status}", resp.StatusCode);
                return false;
            }

            var dto = Deserialize<VerificationDto>(await resp.Content.ReadAsStringAsync(ct));
            var ok = string.Equals(dto?.verification_status,
                PayPalBillingPolicy.VerificationSuccess, StringComparison.Ordinal);
            if (!ok) _logger.LogWarning("[PayPal] تَوقيعٌ غَيرُ صالِح — تُرفَض الرِسالَة.");
            return ok;
        }
        catch (Exception ex)
        {
            // عُطلُ شَبَكَةٍ عِندَ التَحَقُّقِ **لَيسَ قَبولاً**. ورَميٌ
            // هُنا كانَ سَيُخرِج ‏500 فَتُعيدُ PayPal الإرسالَ — وهذا
            // هُوَ الاتِّجاهُ الصَحيحُ لِلفَشَل، لكِنّ النُقطَةَ تَقولُه
            // بِرَمزٍ بَدَلَ أَثَرِ استِثناء.
            _logger.LogError(ex, "[PayPal] تَعَذَّرَ التَحَقُّقُ مِن التَوقيع.");
            return false;
        }
    }

    // ═══ ما لا يُنَفَّذ — يُسَمّي بَديلَه ═════════════════════════════

    private const string NotForShoppers =
        "PayPal في وَسايِل لِاشتِراكِ المُستَأجِرِ في المَنَصَّة وَحدَه " +
        "(‏ADR-003 §٢-ب). لِمَدفوعاتِ مُشتَري المَتجَر استَعمِل " +
        "Moyasar أَو Noon — وهُما مُنَفَّذانِ بِجِوارِ هذا المِلَفّ.";

    public Task<PaymentResult> AuthorizeAsync(
        PaymentRequest req, string idempotencyKey, CancellationToken ct = default)
        => throw new NotSupportedException("PayPal: لا حَجزَ هُنا. " + NotForShoppers);

    public Task<PaymentResult> CaptureAsync(
        string paymentId, decimal? amount = null, CancellationToken ct = default)
        => throw new NotSupportedException("PayPal: لا خَصمَ يَدَوِيّاً هُنا. " + NotForShoppers);

    public Task<PaymentResult> RefundAsync(
        string paymentId, decimal amount, string reason, CancellationToken ct = default)
        => throw new NotSupportedException(
            "PayPal: لا استِردادَ مِن الكود — يُرَدُّ الاشتِراكُ مِن لَوحَةِ PayPal " +
            "بِيَدِ المالِك، فَالاستِردادُ قَرارٌ ماليٌّ لا خُطوَةُ برنامَج. " + NotForShoppers);

    // ═══ أَدَوات ══════════════════════════════════════════════════════

    /// <summary>مُهلَةٌ ثانِيَةٌ إلى جانِبِ <c>HttpClient.Timeout</c>:
    /// الأولى تَحرُس النِداءَ، وهذِه تَربِطُه بِرَمزِ الطَلَب فَيَنقَطِع
    /// مَعَه. نَفسُ شَكلِ <c>BrevoEmailChannel</c>.</summary>
    /// <remarks>‏(‏2026-11-12، W13-6·١٤ — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه) <b>والنِداءُ يَمُرُّ بِالمُستَدعي</b>: <paramref name="send"/> مَعدودٌ (<see cref="Counted"/>)
    /// أَو مُساعِد (<see cref="Helper"/>)، والمُهلَةُ بِحَرفِها.</remarks>
    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, HttpRequestMessage msg, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PayPalEnvironment.Timeout(_opts.TimeoutSeconds));
        return await send(msg, cts.Token);
    }

    /// <summary>النِداءُ المَعدود — مَوسوماً بِاسمِ العُدَّة.</summary>
    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Counted(ProviderCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var stamped = call.By(ProviderNames.PayPal);
        return (msg, ct) => _http.SendAsync(stamped, msg, ct);
    }

    /// <summary>النِداءُ المُساعِد بِسَبَبِه مِن القائِمَةِ المُغلَقَة.</summary>
    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Helper(string reason)
    {
        var helper = new ProviderHelper(ProviderNames.PayPal, reason);
        return (msg, ct) => _http.SendHelperAsync(helper, msg, ct);
    }

    private static string Json(string s) => JsonSerializer.Serialize(s);

    private static T? Deserialize<T>(string body) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(body); }
        catch { return null; }
    }

    // ─── DTOs — أَسماءُ PayPal حَرفاً، فَلا خَريطَةَ تُنسى ────────────
#pragma warning disable IDE1006 // أَسماءُ الواجِهَةِ الخارِجِيَّة snake_case
    private sealed record TokenDto(string access_token, int expires_in);
    private sealed record LinkDto(string? rel, string? href);
    private sealed record BillingInfoDto(DateTime? next_billing_time);
    private sealed record SubscriptionDto(
        string? id, string? status, LinkDto[]? links, BillingInfoDto? billing_info);
    private sealed record AmountDto(string? currency_code, string? value);
    private sealed record CaptureDto(string? id, AmountDto? amount, DateTime? create_time);
    private sealed record VerificationDto(string? verification_status);

    /// <summary>مُنتَجُ الكاتالوجِ وخُطَّةُ الفَوتَرَةِ يَرُدّانِ
    /// حُقولاً كَثيرَة، و<b>المَقروءُ مِنهُما واحِد</b>: المُعَرِّف.
    /// وقِراءَةُ ما لا يُستَعمَل تَجعَل تَغييرَ حَقلٍ عِندَ PayPal
    /// كَسراً عِندَنا.</summary>
    private sealed record CatalogIdDto(string? id);

    private sealed record ErrorDetailDto(string? issue, string? description);
    private sealed record ErrorDto(string? name, string? message, ErrorDetailDto[]? details);

    // ─── Orders v2 — والمَقروءُ أَقَلُّ ما يَكفي ─────────────────────
    private sealed record OrderDto(string? id, string? status, LinkDto[]? links);
    private sealed record NetAmountDto(string? currency_code, string? value);
    private sealed record ReceivableDto(NetAmountDto? net_amount);
    private sealed record CaptureItemDto(
        string? id, string? status, AmountDto? amount, ReceivableDto? seller_receivable_breakdown);
    private sealed record PaymentsDto(CaptureItemDto[]? captures);
    private sealed record PurchaseUnitDto(PaymentsDto? payments);
    private sealed record CapturedOrderDto(
        string? id, string? status, PurchaseUnitDto[]? purchase_units);
#pragma warning restore IDE1006
}
