using System.Net.Http.Json;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;

namespace ACommerce.Templates.Customer.Marketplace.Services;

// ─── أَنواع مُحَايِدَة عَن المُزَوِّد ────────────────────────────────────
// AgentService يُنتِج هذه الأَنواع، الـ Backend يُحَوِّلها إلى شَكل API
// الخاصّ بِالمُزَوِّد. هَدَفُها: تَبديل المُزَوِّد بِتَغيير سَطر إعدادات
// واحِد بِدون لَمس مَنطِق الأَدَوات أَو المُحادَثَة.

public sealed record AgentRequest(
    string SystemPrompt,
    IReadOnlyList<AgentMessage> Messages,
    IReadOnlyList<AgentToolDef> Tools,
    string Model,
    int MaxTokens,
    // مَن يَنتَظِرُ هذا النِداء — ومِنه وَحدَه مُهلَتُه (<see cref="AgentCallBound"/>). الافتِراضُ
    // المُتَصَفِّح: مُنادٍ جَديدٌ لا يُعلِنُ شَيئاً يَبقى تَحتَ أَقصَرِ المُهلَتَين.
    AgentCallWait Wait = AgentCallWait.Browser);

public sealed record AgentMessage(
    string Role,                    // "user" | "assistant"
    string? Text,
    AgentToolCallOut? ToolCall,     // assistant مَع نِداء أَداة
    AgentToolResult? ToolResult);   // user مَع نَتيجَة أَداة

public sealed record AgentToolCallOut(string Id, string Name, string InputJson);
public sealed record AgentToolResult(string ToolCallId, string ToolName, string Content);
public sealed record AgentToolDef(string Name, string Description, string InputSchemaJson);
/// <summary>
/// <para><b>استِهلاكُ نِداءٍ واحِد — أَربَعَةُ عَدّاداتٍ
/// <u>مُتَبايِنَة</u>.</b> «مُتَبايِنَة» شَرطٌ في الوَحدَةِ لا وَصفٌ
/// لَها: <c>InputTokens</c> هُنا <b>لا يَشمَل</b> ما قُرِئَ مِنَ
/// الكاشِ ولا ما كُتِبَ فيه، فَمَجموعُ ما دَخَلَ هو
/// <c>Input + CacheWrite + CacheRead</c>.</para>
///
/// <para><b>ولِماذا أَربَعَةٌ لا رَقمانِ</b>: الكاشُ يُفَوتَرُ
/// بِسِعرَينِ مُختَلِفَينِ عَنِ المُدخَلِ العادِيّ — كِتابَتُه أَغلى
/// وقِراءَتُه أَرخَصُ بِكَثير. وجَمعُ الثَلاثَةِ في رَقَمٍ واحِدٍ
/// يَمحو أَثَرَ <c>cache_control</c> الَّذي فُعِّلَ لِأَجلِه، فَلا
/// يُعرَفُ أَنَفَعَ أَم ضَرّ.</para>
///
/// <para><b>والتَطبيعُ يَقَعُ في كُلِّ خَلفِيَّةٍ على حِدَة</b>: مِن
/// المُزَوِّدينَ الثَلاثَةِ <b>واحِدٌ فَقَط</b> (أَنثروبيك) يَرُدُّ
/// الأَربَعَةَ مُتَبايِنَةً أَصلاً؛ والآخَرانِ يَضُمّانِ المُخَزَّنَ
/// داخِلَ عَدَدِ المُدخَل — فَيُطرَح، وإلّا حُسِبَ مَرَّتَين.</para>
/// </summary>
public sealed record AgentUsage(
    int InputTokens, int OutputTokens, int CacheWriteTokens, int CacheReadTokens);

/// <param name="Usage">‏<c>null</c> إن لَم يَحمِل الرَدُّ استِهلاكاً
/// مَقروءاً (‏خَطَأُ HTTP، أَو استِثناءُ شَبَكَة). و<c>null</c> لا
/// أَصفار: «لَم يُقَس» غَيرُ «لَم يُنفَق».</param>
public sealed record AgentBackendResponse(
    string? Text, AgentToolCallOut? ToolCall, string? Error, AgentUsage? Usage = null);

/// <summary>قِراءَةُ عَدَدٍ صَحيحٍ غَيرِ سالِبٍ مِن كائِنِ الاستِهلاك —
/// الحَقلُ الغائِبُ صِفر، لِأَنّ المُزَوِّدينَ يُسقِطونَ حُقولَ الكاشِ
/// حينَ لا كاش.</summary>
internal static class UsageJson
{
    public static int NonNegative(JsonElement obj, string key)
        => obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
           && v.TryGetInt32(out var n) && n > 0 ? n : 0;
}

public interface IAgentBackend
{
    string ProviderName { get; }
    string DefaultModel { get; }
    bool IsConfigured { get; }

    /// <summary>
    /// العُنوان الَّذي **سَيُنادى فِعلاً** — مَقروءاً مِن
    /// <c>HttpClient.BaseAddress</c> نَفسِه لا مُعاداً بِناؤُه مِن الإعدادات.
    /// وُجِدَ لِسَطرِ الإقلاع: مُزَوِّدٌ مَحلولٌ خَطَأً يُرسِلُ المِفتاحَ إلى
    /// خادِمٍ لا يَعرِفُه فَيَرُدّ ‏401، وتُقرَأ المُصادَقَةُ حِصَّةً نافِدَة.
    /// </summary>
    string Endpoint { get; }

    Task<AgentBackendResponse> CallAsync(AgentRequest req, CancellationToken ct);

    // ─── النِداءُ المَعدود (‏2026-11-12، الموجَة ١٣ W13-6·١٥ — ADR-051 §١٩؛ التَصميم §6.1–§6.2) ─────────────────────────────────────────
    // **`ProviderCall` أَوَّلَ الوُسَطاء**: المُنادي يَحمِلُ المَتجَرَ (`ModelCalls.Platform`)، والخَلفِيَّةُ تَسِمُه بِاسمِها وتُرسِلُه بِمُستَدعيها المَعدود — فَكُلُّ
    // مُنادٍ في `libs/` و`apps/` يُنادي هذا لا أَخاه أَعلاه (يَحرُسُه `MeterTestSeamTests`، G6c). **والأَخُ بِلا `ProviderCall` يَبقى لِسَبَبٍ مَقيس** (القاعِدَة ٣):
    // خَلفِيّاتُ الاختِبارِ المُزَيَّفَةُ تُنَفِّذُه — ومِنها مِلَفُّ تَوصيفٍ مِن مَوجَةٍ سابِقَة (`SessionCircuitTests.ProbeAgentBackends`) — فَلِهذا تَنفيذٌ افتِراضِيٌّ يُمَرِّرُ
    // إلَيه، والخَلفِيّاتُ الثَلاثُ الَّتي تُغادِرُ العَمَلِيَّةَ تُنَفِّذُه هِيَ وتَعُدّ (نَسَقُ `IOtpChannel`، W13-6·١١).
    /// <summary>نِداءُ النَموذَجِ المَعدود — يُقبَلُ حينَ يُقرَأُ استِهلاكُه مِن الجَواب (التَصميم §6.2: «model → usage measured»).</summary>
    Task<AgentBackendResponse> CallAsync(ProviderCall call, AgentRequest req, CancellationToken ct) => CallAsync(req, ct);
}

/// <summary>
/// <para><b>نِداءاتُ النَموذَجِ المَعدودَة</b> (‏2026-11-12، الموجَة ١٣ W13-6·١٥ — ADR-051 §١٩): وَحدَتُها <c>model.call</c> ومُعَرِّفُها جَديدٌ لِكُلِّ نِداء (كُلُّ نِداءٍ
/// تَوكِناتُه). <b>والمَتجَرُ المَنَصَّة</b>: المُنادونَ اليَومَ وَكيلُ التَصميمِ في الاستوديو (<c>AgentService</c>) وتَحليلُ الحاضِنَةِ لِمُشرِفِ المَنَصَّة
/// (<c>FeasibilityAnalysisService</c>) — لا مَتجَرَ يُنادي نَموذَجاً.</para>
/// </summary>
public static class ModelCalls
{
    /// <summary>نِداءٌ عَلى مُستَوى المَنَصَّة — المُزَوِّدُ تَسِمُه الخَلفِيَّة.</summary>
    public static ProviderCall Platform() => ProviderCall.ForChannel(OutboundUnits.ModelCall, MeterSentinels.Platform, ProviderCall.FreshRequestId());

    /// <summary>نِداءُ الأَخِ بِلا <c>ProviderCall</c> — مَتجَرُه غَيرُ مَعروف (<c>_unresolved</c>) فَيُعَدُّ ويُرى ولا يَضيع (نَسَقُ <c>TwilioSmsChannel</c>).</summary>
    internal static ProviderCall Unresolved() => ProviderCall.ForChannel(OutboundUnits.ModelCall, MeterSentinels.Unresolved, ProviderCall.FreshRequestId());

    /// <summary>
    /// <para><b>القَبولُ مِن الاستِهلاكِ لا مِن الحالَة</b> (التَصميم §6.2): جَوابٌ يُقرَأُ مِنه استِهلاكٌ مَقبولٌ — ولَو جاءَ مَعَ خَطَأ، فَالتَوكِناتُ أُنفِقَت — وما سِواه
    /// مِن ‏4xx مَرفوض، وما بَقِيَ مَجهول (‏2xx بِلا استِهلاكٍ مَقروءٍ لا يُثبِتُ إنفاقاً، و5xx لا يَقولُ شَيئاً). و<c>ModelCallRecord</c> لا يَتَغَيَّر: هذا حُكمُ الدَفتَرِ وَحدَه.</para>
    /// </summary>
    public static ProviderAcceptance Accepted(ModelAnswer answer, Func<JsonElement, AgentUsage?> usage)
    {
        try
        {
            using var doc = JsonDocument.Parse(answer.Json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && usage(doc.RootElement) is not null)
                return new ProviderAcceptance(ProviderOutcome.Accepted);
        }
        catch (JsonException) { }
        return answer.Status is >= 400 and <= 499 ? new ProviderAcceptance(ProviderOutcome.Refused) : new ProviderAcceptance(ProviderOutcome.Unknown);
    }
}

/// <summary>جَوابُ النَموذَجِ مَقروءاً قَبلَ أَن يُطوى: حالَتُه وجِسمُه — يَقرَؤُه القَبولُ (<see cref="ModelCalls.Accepted"/>) ثُمَّ الخَلفِيَّةُ كَما كانَت تَقرَأُ الجَواب.</summary>
public sealed record ModelAnswer(int Status, string Json)
{
    public bool IsSuccessStatusCode => Status is >= 200 and <= 299;
}


// ─── صَوتُ الخَطَأ — يَقولُ الخادِمَ لا الصَنف ────────────────────────
//
// **العِلَّةُ المَقيسَة (‏2026-08-31)**: الشاشَةُ قالَت
// `OpenAI 401: {"message":"Invalid API Key","code":"invalid_api_key"}`
// وذلكَ الجِسمُ **جِسمُ Groq** لا جِسمُ OpenAI. البادِئَةُ كانَت
// حَرفِيَّةً مَكتوبَةً في ثَلاثِ خَلفِيّاتٍ سَبعَ مَرّات — أَي اسمَ
// **الصَنفِ الَّذي سَأَل** لا اسمَ **الخادِمِ الَّذي رَدّ**؛ و
// `OpenAIBackend` وَحدَه يَخدِمُ Groq وCerebras وOpenRouter وOllama.
//
// ‏`82200f1f` عالَجَ الطَرَفَ الأَوَّلَ (سَطرُ الإقلاع) — وذاكَ
// يُقرَأُ في سِجِلِّ الحاوِيَة، ولا يَبلُغُه مَن يَرى الشاشَة. وهذِه
// تُعالِجُ الطَرَفَ الثاني: **الرِسالَةُ نَفسُها تَحمِلُ المُزَوِّدَ
// والعُنوانَ**، فَيُقرَأُ التَشخيصُ حَيثُ يَقَعُ العَطَب.
//
// **ولا مِفتاحَ فيها ولا جُزءٌ مِنه** — تَسميَةٌ وعُنوانٌ ورَمزٌ
// وجِسمُ الخادِمِ مَقصوصاً، لا غَير.
public static class AgentErrorText
{
    /// <summary>«‏groq (https://api.groq.com/openai/)» — التَسميَةُ
    /// والعُنوانُ الفِعلِيّ.</summary>
    public static string Where(string providerName, string endpoint)
        => $"{providerName} ({endpoint})";

    /// <summary>رَدٌّ غَيرُ ناجِح: تَسميَةٌ وعُنوانٌ ورَمزٌ وجِسم.</summary>
    public static string Http(string providerName, string endpoint, int status, string body)
        => $"{Where(providerName, endpoint)} {status}: {body}";

    /// <summary>استِثناءٌ في النِداء — والعُنوانُ هُنا أَهَمُّ ما يُقال
    /// (‏مَنفَذٌ مَقفولٌ أَو مُضيفٌ لا يُحَلّ).</summary>
    public static string Exception(string providerName, string endpoint, string message)
        => $"{Where(providerName, endpoint)} exception: {message}";

    /// <summary>رَدٌّ ناجِحٌ بِشَكلٍ لا يُقرَأ.</summary>
    public static string Malformed(string providerName, string endpoint, string what)
        => $"{Where(providerName, endpoint)}: {what}";

    /// <summary>انقَضَت مُهلَةُ النِداءِ قَبلَ الجَواب — ويُسَمّي المُهلَةَ ورَقمَها ومَوضِعَها، فَيُقرَأُ «النَموذَجُ أَبطَأُ مِن
    /// مُهلَتِه» لا «المِفتاحُ مَرفوض» (‏2026-10-24، S15 K). <b>ولا كَلِمَةَ فيه مِن كَلِماتِ الحِصَّةِ</b> الَّتي يَقرَؤُها
    /// <c>FeasibilityAnalysisService.FormatError</c> (‏<c>429</c>، <c>quota</c>، <c>rate</c>) — وإلّا قُرِئَت المُهلَةُ حِصَّةً نافِدَة.</summary>
    public static string Timeout(string providerName, string endpoint, AgentCallWait wait)
        => $"{Where(providerName, endpoint)} timeout: no answer within {(int)AgentCallBound.For(wait).TotalSeconds} seconds "
         + $"(AgentCallBound.{wait}, AgentBackends.cs)";
}

// ─── مُهلَةُ النِداء — مِن الطَلَبِ لا مِن العَميل (‏2026-10-24، تَيّارُ S15 البَند K) ────────────
//
// **العِلَّةُ المَقيسَة** (RELEASE-READINESS §٣.١، وتَوصيفُها `AnalysisCallBoundTests`): كانَت المُهلَةُ `HttpClient.Timeout`
// ‏60 ثانِيَة في الخَلفِيّاتِ الثَلاث، واحِدَةً لِكُلِّ نِداء — فَجَوابُ التَحليلِ (‏`MaxTokens: 8000`) يُقطَعُ بِرَقَمِ مُحادَثَةِ الاستوديو
// (‏2048) الَّتي يَنتَظِرُها مُتَصَفِّح. وبَديلٌ يُجيبُ بَعدَ 65 ثانِيَة ← «فَشِلَ التَّحليل» بِنَصِّ المُهلَةِ بَعدَ 120 ثانِيَة.
//
// **ولِماذا في الطَلَبِ لا في العَميل**: الوَكيلانِ بِإعداداتٍ مُتَطابِقَةٍ يَتَقاسَمانِ خَلفِيَّةً واحِدَة (`AgentBackendProvider`،
// `IdenticalProfiles_ShareOneBackendInstance`)، وعَميلا Anthropic وGemini ساكِنانِ مُشتَرَكان — فَمُهلَةٌ عَلى العَميلِ إمّا تُطيلُ
// المُحادَثَة أَو تُقصِرُ التَحليل. فَالعَميلُ بِلا مُهلَة (`InfiniteTimeSpan`)، وكُلُّ نِداءٍ يَبدَأُ مُهلَتَه مِن `AgentRequest.Wait`.

/// <summary>مَن يَنتَظِرُ النِداء — مُعجَمٌ مُغلَق (القاعِدَة ٤)، والمُهلَةُ مِنه لا مِن رَقَمٍ يُمَرِّرُه المُنادي.</summary>
public enum AgentCallWait
{
    /// <summary>مُتَصَفِّحٌ يَنتَظِرُ في الطَلَبِ نَفسِه — مُحادَثَةُ وَكيلِ الاستوديو والمُشرِف (<c>AgentService</c>).</summary>
    Browser = 0,

    /// <summary>لا طَلَبَ يَنتَظِر: يُطلَقُ بِـ<c>Task.Run</c> ويُرَدُّ الطَلَبُ فَوراً — تَحليلُ الجَدوى وإعادَةُ تَوليدِ قِسم.</summary>
    Background = 1,
}

/// <summary>
/// <para><b>مُهلَتا النِداء</b>. <see cref="Browser"/> رَقَمُ اليَومِ بِحَرفِه — لا يَطولُ طَلَبٌ يَنتَظِرُه مُتَصَفِّح.</para>
///
/// <para><b>و<see cref="Background"/> مُشتَقٌّ لا مَقيس</b> (القاعِدَة ١٦): جَوابٌ كامِلٌ بِـ<c>MaxTokens: 8000</c> في
/// <c>RunAnalysisAsync</c> عَلى مُعَدَّلِ تَوليدٍ <b>مَفروضٍ مُتَحَفِّظاً</b> <see cref="AssumedTokensPerSecond"/> تَوكِناً في الثانِيَة
/// ← ‏400 ثانِيَة، وفَوقَها <see cref="FirstTokenAllowanceSeconds"/> لِقِراءَةِ المُدخَلِ وأَوَّلِ تَوكِنٍ والشَبَكَة ← ‏420. والمُعَدَّلُ
/// فَرضٌ لا رَقَمَ مَقيساً في المُستَودَع؛ وأَوَّلُ جَولَةٍ بِمِفتاحٍ تَقيسُه (تَوكِناتُ الخَرجِ في <c>ModelCallRecord</c> عَلى زَمَنِ
/// السَطرِ «اكتَمَلَ بَعدَ N ثانِيَة») — «ج» S12·٥.</para>
///
/// <para><b>ومَن يَقرَأُ <see cref="Background"/> غَيرَ النِداء</b>: <c>FeasibilityAnalysisService.StaleAfter</c> (مُحاوَلَتانِ × هذا ×
/// ضِعف)، و<c>scripts/rewalk-launch-journey.sh</c> الَّذي يَقرَأُ سَطرَه بِحَرفِه لِيَحسُبَ نافِذَةَ الانتِظار.</para>
/// </summary>
public static class AgentCallBound
{
    /// <summary>مُتَصَفِّحٌ يَنتَظِر — رَقَمُ <c>HttpClient.Timeout</c> قَبلَ هذا البَند.</summary>
    public static readonly TimeSpan Browser = TimeSpan.FromSeconds(60);

    /// <summary>في الخَلفِيَّة — <c>8000 / AssumedTokensPerSecond + FirstTokenAllowanceSeconds</c>.</summary>
    public static readonly TimeSpan Background = TimeSpan.FromSeconds(420);

    /// <summary>مُعَدَّلُ التَوليدِ المَفروضُ مُتَحَفِّظاً — فَرضٌ لا قياس.</summary>
    public const int AssumedTokensPerSecond = 20;

    /// <summary>هامِشُ قِراءَةِ المُدخَلِ وأَوَّلِ تَوكِنٍ والشَبَكَة — فَرضٌ لا قياس.</summary>
    public const int FirstTokenAllowanceSeconds = 20;

    /// <summary>مُهلَةُ نِداءٍ مِن مُنتَظِرِه. ما لا يُعرَفُ مِن المُعجَمِ يَأخُذُ أَقصَرَهُما.</summary>
    public static TimeSpan For(AgentCallWait wait) => wait == AgentCallWait.Background ? Background : Browser;

    /// <summary>يَبدَأُ مُهلَةَ نِداءٍ مَربوطَةً بِإلغاءِ المُنادي.</summary>
    public static CancellationTokenSource Start(AgentCallWait wait, CancellationToken caller)
        => Start(For(wait), caller);

    /// <inheritdoc cref="Start(AgentCallWait, CancellationToken)"/>
    public static CancellationTokenSource Start(TimeSpan bound, CancellationToken caller)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(caller);
        cts.CancelAfter(bound);
        return cts;
    }

    /// <summary>أَهذا الاستِثناءُ انقِضاءُ المُهلَة؟ — نَعَم إن أُلغِيَ النِداءُ والمُهلَةُ هي الَّتي أَلغَتهُ لا المُنادي.</summary>
    public static bool Expired(Exception ex, CancellationTokenSource bound, CancellationToken caller)
        => ex is OperationCanceledException && bound.IsCancellationRequested && !caller.IsCancellationRequested;
}
// ─── Factory ─────────────────────────────────────────────────────────
// الخَلفيّات خيارات-صِرفَة: تَأخُذ <see cref="AgentProfile"/> مَحلولاً ولا
// تَقرَأ إعدادات ولا بيئَة بِنَفسِها. كُلّ الحَلّ في AgentProfileResolver،
// والاختِيار المُسَمّى في AgentBackendProvider.
// ‏(‏2026-11-12، W13-6·١٥ — ADR-051 §١٩ — يُلحَقُ ولا يُعادُ حَرفٌ فَوقَه): **والعَميلُ يُعطى ولا يُبنى** — `ProviderHttp<IAgentBackend>` مِن الحاوِيَةِ
// (`AddProviderHttp<IAgentBackend>` في القالِب، بِلا مُهلَةِ عَميل: المُهلَةُ مِن الطَلَب)، والطَلَبُ بِعُنوانٍ مُطلَقٍ مِن مِلَفِّ الوَكيل.
public static class AgentBackendFactory
{
    public static IAgentBackend Create(ProviderHttp<IAgentBackend> http, AgentProfile profile) => profile.Provider switch
    {
        "gemini" => new GeminiBackend(http, profile),
        "openai" => new OpenAIBackend(http, profile),
        _        => new AnthropicBackend(http, profile)
    };
}

// ─── Anthropic (مَع prompt caching) ──────────────────────────────────
public sealed class AnthropicBackend : IAgentBackend
{
    private readonly string _apiKey;
    // ‏(‏2026-11-12، W13-6·١٥): العُنوانُ الَّذي كانَ `BaseAddress` لِعَميلٍ ساكِن — والعَميلُ صارَ `ProviderHttp` يُعطى، والمُهلَةُ مِن الطَلَب (AgentCallBound).
    private static readonly Uri BaseUri = new("https://api.anthropic.com/");
    private readonly ProviderHttp<IAgentBackend> _http;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public AnthropicBackend(ProviderHttp<IAgentBackend> http, AgentProfile profile)
    {
        _http = http;
        _apiKey = profile.ApiKey;
    }

    public string ProviderName => "anthropic";
    public string DefaultModel => "claude-sonnet-4-6";
    public bool IsConfigured => !string.IsNullOrEmpty(_apiKey);
    public string Endpoint => BaseUri.ToString();

    public Task<AgentBackendResponse> CallAsync(AgentRequest req, CancellationToken ct) => CallAsync(ModelCalls.Unresolved(), req, ct);

    public async Task<AgentBackendResponse> CallAsync(ProviderCall call, AgentRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        // ── Prompt caching ──
        // نَضَع cache_control عَلى آخِر أَداة → يُخَزَّن قِسم tools كامِلاً.
        // وَنَضَع cache_control عَلى system block → يُخَزَّن system+tools.
        // النَتيجَة: ≈80% خَصم عَلى التوكنز المَقروءَة لِكُلّ نِداء بَعد الأَوَّل.
        var toolsArr = req.Tools.Select((t, i) =>
        {
            var obj = new Dictionary<string, object?>
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["input_schema"] = JsonSerializer.Deserialize<JsonElement>(t.InputSchemaJson)
            };
            if (i == req.Tools.Count - 1)
                obj["cache_control"] = new { type = "ephemeral" };
            return (object)obj;
        }).ToArray();

        var systemBlocks = new object[]
        {
            new
            {
                type = "text",
                text = req.SystemPrompt,
                cache_control = new { type = "ephemeral" }
            }
        };

        var messages = req.Messages.Select(ToAnthropicMessage).ToArray();

        var body = new
        {
            model = req.Model,
            max_tokens = req.MaxTokens,
            system = systemBlocks,
            tools = toolsArr,
            messages
        };

        using var http = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, "v1/messages"))
        {
            Content = JsonContent.Create(body, options: JsonOpts)
        };
        http.Headers.Add("x-api-key", _apiKey);
        http.Headers.Add("anthropic-version", "2023-06-01");

        using var bound = AgentCallBound.Start(req.Wait, ct);
        try
        {
            var resp = await _http.SendAsync(call.By(ProviderNames.Anthropic), http,
                async (r, _) => new ModelAnswer((int)r.StatusCode, await r.Content.ReadAsStringAsync(bound.Token)),
                a => ModelCalls.Accepted(a, ReadUsage), bound.Token);
            var json = resp.Json;
            if (!resp.IsSuccessStatusCode)
                return new AgentBackendResponse(null, null,
                    AgentErrorText.Http(ProviderName, Endpoint, resp.Status, Truncate(json, 500)));

            using var doc = JsonDocument.Parse(json);
            string? text = null;
            AgentToolCallOut? tool = null;
            foreach (var block in doc.RootElement.GetProperty("content").EnumerateArray())
            {
                var type = block.GetProperty("type").GetString();
                if (type == "text")
                    text = (text ?? "") + block.GetProperty("text").GetString();
                else if (type == "tool_use")
                    tool = new AgentToolCallOut(
                        block.GetProperty("id").GetString() ?? "",
                        block.GetProperty("name").GetString() ?? "",
                        block.GetProperty("input").GetRawText());
            }
            return new AgentBackendResponse(text, tool, null, ReadUsage(doc.RootElement));
        }
        catch (Exception ex) when (AgentCallBound.Expired(ex, bound, ct))
        {
            return new AgentBackendResponse(null, null,
                AgentErrorText.Timeout(ProviderName, Endpoint, req.Wait));
        }
        catch (Exception ex)
        {
            return new AgentBackendResponse(null, null,
                AgentErrorText.Exception(ProviderName, Endpoint, ex.Message));
        }
    }

    private static object ToAnthropicMessage(AgentMessage m)
    {
        if (m.Role == "user")
        {
            if (m.ToolResult is not null)
            {
                var blocks = new List<object>
                {
                    new
                    {
                        type = "tool_result",
                        tool_use_id = m.ToolResult.ToolCallId,
                        content = m.ToolResult.Content
                    }
                };
                if (!string.IsNullOrEmpty(m.Text))
                    blocks.Add(new { type = "text", text = m.Text });
                return new { role = "user", content = blocks.ToArray() };
            }
            return new { role = "user", content = m.Text ?? "" };
        }
        else
        {
            var blocks = new List<object>();
            if (!string.IsNullOrEmpty(m.Text))
                blocks.Add(new { type = "text", text = m.Text });
            if (m.ToolCall is not null)
                blocks.Add(new
                {
                    type = "tool_use",
                    id = m.ToolCall.Id,
                    name = m.ToolCall.Name,
                    input = JsonSerializer.Deserialize<JsonElement>(m.ToolCall.InputJson)
                });
            return new { role = "assistant", content = blocks.ToArray() };
        }
    }

    /// <summary>
    /// <para><b>شَكلُ أَنثروبيك</b>:
    /// <c>usage.{input_tokens, output_tokens, cache_creation_input_tokens,
    /// cache_read_input_tokens}</c>.</para>
    ///
    /// <para><b>وهُوَ المُزَوِّدُ الوَحيدُ الَّذي يَرُدُّ الأَربَعَةَ
    /// مُتَبايِنَةً أَصلاً</b>: <c>input_tokens</c> عِندَه <b>لا
    /// يَشمَلُ</b> المُخَزَّن، فَلا طَرحَ هُنا. ولا يُفتَرَضُ ذلك عَن
    /// غَيرِه (‏<c>No_backend_reads_another_backends_shape</c>).</para>
    ///
    /// <para>و<c>cache_creation_input_tokens</c> هو ثَمَنُ
    /// <c>cache_control</c> الَّذي يَضَعُه <see cref="CallAsync"/> على
    /// آخِرِ أَداةٍ وعلى كُتلَةِ النِظام — أَي أَنّ التَعليقَ «‏≈80%
    /// خَصم» صارَ لَه عَدّاد.</para>
    /// </summary>
    public static AgentUsage? ReadUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("usage", out var u)
            || u.ValueKind != JsonValueKind.Object
            || !u.TryGetProperty("input_tokens", out _)) return null;

        return new AgentUsage(
            UsageJson.NonNegative(u, "input_tokens"),
            UsageJson.NonNegative(u, "output_tokens"),
            UsageJson.NonNegative(u, "cache_creation_input_tokens"),
            UsageJson.NonNegative(u, "cache_read_input_tokens"));
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}

// ─── Gemini ──────────────────────────────────────────────────────────
public sealed class GeminiBackend : IAgentBackend
{
    private readonly string _apiKey;
    // ‏(‏2026-11-12، W13-6·١٥): العُنوانُ الَّذي كانَ `BaseAddress` لِعَميلٍ ساكِن — والعَميلُ صارَ `ProviderHttp` يُعطى، والمُهلَةُ مِن الطَلَب (AgentCallBound).
    private static readonly Uri BaseUri = new("https://generativelanguage.googleapis.com/");
    private readonly ProviderHttp<IAgentBackend> _http;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public GeminiBackend(ProviderHttp<IAgentBackend> http, AgentProfile profile)
    {
        _http = http;
        _apiKey = profile.ApiKey;
    }

    public string ProviderName => "gemini";
    public string DefaultModel => "gemini-2.0-flash";
    public bool IsConfigured => !string.IsNullOrEmpty(_apiKey);
    public string Endpoint => BaseUri.ToString();

    public Task<AgentBackendResponse> CallAsync(AgentRequest req, CancellationToken ct) => CallAsync(ModelCalls.Unresolved(), req, ct);

    public async Task<AgentBackendResponse> CallAsync(ProviderCall call, AgentRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        var contents = req.Messages.Select(ToGeminiContent).ToArray();
        var body = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = req.SystemPrompt } }
            },
            contents,
            tools = new[]
            {
                new
                {
                    functionDeclarations = req.Tools.Select(t => new
                    {
                        name = t.Name,
                        description = t.Description,
                        parameters = JsonSerializer.Deserialize<JsonElement>(t.InputSchemaJson)
                    }).ToArray()
                }
            },
            generationConfig = new { maxOutputTokens = req.MaxTokens }
        };

        var url = $"v1beta/models/{req.Model}:generateContent?key={Uri.EscapeDataString(_apiKey)}";

        // ‏(W13-6·١٥): الطَلَبُ الَّذي كانَ يَبنيه `PostAsJsonAsync` بِحَرفِه — ‏`JsonContent.Create` بِالخِياراتِ نَفسِها، والعُنوانُ مُطلَقاً بِالضَمِّ الَّذي يُجريه العَميل.
        using var http = new HttpRequestMessage(HttpMethod.Post, new Uri(BaseUri, new Uri(url, UriKind.RelativeOrAbsolute)))
        {
            Content = JsonContent.Create(body, options: JsonOpts)
        };

        using var bound = AgentCallBound.Start(req.Wait, ct);
        try
        {
            var resp = await _http.SendAsync(call.By(ProviderNames.Gemini), http,
                async (r, _) => new ModelAnswer((int)r.StatusCode, await r.Content.ReadAsStringAsync(bound.Token)),
                a => ModelCalls.Accepted(a, ReadUsage), bound.Token);
            var json = resp.Json;
            if (!resp.IsSuccessStatusCode)
                return new AgentBackendResponse(null, null,
                    AgentErrorText.Http(ProviderName, Endpoint, resp.Status, Truncate(json, 500)));

            using var doc = JsonDocument.Parse(json);
            string? text = null;
            AgentToolCallOut? tool = null;
            if (doc.RootElement.TryGetProperty("candidates", out var cands) &&
                cands.GetArrayLength() > 0)
            {
                var content = cands[0].GetProperty("content");
                if (content.TryGetProperty("parts", out var parts))
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var tEl) &&
                            tEl.ValueKind == JsonValueKind.String)
                            text = (text ?? "") + tEl.GetString();
                        else if (part.TryGetProperty("functionCall", out var fc))
                            tool = new AgentToolCallOut(
                                // Gemini لا يُعيد id — نُوَلِّد واحِداً لِنَستَخدِمَه
                                // داخِليّاً في الـ tool_result لاحِقاً.
                                "call_" + Guid.NewGuid().ToString("N")[..12],
                                fc.GetProperty("name").GetString() ?? "",
                                fc.GetProperty("args").GetRawText());
                    }
                }
            }
            return new AgentBackendResponse(text, tool, null, ReadUsage(doc.RootElement));
        }
        catch (Exception ex) when (AgentCallBound.Expired(ex, bound, ct))
        {
            return new AgentBackendResponse(null, null,
                AgentErrorText.Timeout(ProviderName, Endpoint, req.Wait));
        }
        catch (Exception ex)
        {
            return new AgentBackendResponse(null, null,
                AgentErrorText.Exception(ProviderName, Endpoint, ex.Message));
        }
    }

    private static object ToGeminiContent(AgentMessage m)
    {
        var role = m.Role == "assistant" ? "model" : "user";
        var parts = new List<object>();
        if (!string.IsNullOrEmpty(m.Text)) parts.Add(new { text = m.Text });
        if (m.ToolCall is not null)
            parts.Add(new
            {
                functionCall = new
                {
                    name = m.ToolCall.Name,
                    args = JsonSerializer.Deserialize<JsonElement>(m.ToolCall.InputJson)
                }
            });
        if (m.ToolResult is not null)
            parts.Add(new
            {
                functionResponse = new
                {
                    name = m.ToolResult.ToolName,
                    response = new { content = m.ToolResult.Content }
                }
            });
        return new { role, parts = parts.ToArray() };
    }

    /// <summary>
    /// <para><b>شَكلُ جيميناي</b>:
    /// <c>usageMetadata.{promptTokenCount, candidatesTokenCount,
    /// cachedContentTokenCount}</c> — اسمٌ آخَرُ ومَعجَمٌ آخَر.</para>
    ///
    /// <para><b>و<c>promptTokenCount</c> يَشمَلُ المُخَزَّن</b> (خِلافُ
    /// أَنثروبيك حَرفاً) — فَلَو خُزِّنَ كَما وَرَدَ لَحُسِبَتِ
    /// التوكناتُ المُخَزَّنَةُ <b>مَرَّتَين</b>: بِسِعرِ المُدخَلِ
    /// وبِسِعرِ القِراءَة. والوَحدَةُ المُعلَنَةُ
    /// (<see cref="AgentUsage"/>) أَربَعَةٌ مُتَبايِنَة، فَيُطرَح.</para>
    ///
    /// <para><b>ولا كِتابَةَ كاشٍ تُعَدُّ هُنا</b>: كاشُ جيميناي
    /// (<c>cachedContents</c>) يُنشَأُ بِنِداءٍ مُستَقِلٍّ ويُفَوتَرُ
    /// بِالتَخزينِ لا بِالكِتابَة، و<see cref="CallAsync"/> لا يُنشِئُه
    /// أَصلاً. فَصِفرٌ هُنا <b>مَقيسٌ لا مُهمَل</b>.</para>
    /// </summary>
    public static AgentUsage? ReadUsage(JsonElement root)
    {
        // ويَشتَرِطُ المِفتاحَ الداخِليَّ كَجارَيه: `usageMetadata`
        // فارِغٌ لَيسَ «أَصفاراً مَقيسَة» بَل «لَم يُقَس» — والعَقدُ
        // واحِدٌ في الثَلاث، فَلا يَنفَرِدُ واحِدٌ بِجَوابٍ آخَر.
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("usageMetadata", out var u)
            || u.ValueKind != JsonValueKind.Object
            || !u.TryGetProperty("promptTokenCount", out _)) return null;

        var prompt = UsageJson.NonNegative(u, "promptTokenCount");
        var cached = UsageJson.NonNegative(u, "cachedContentTokenCount");

        // **وتوكناتُ التَفكيرِ تُفَوتَرُ مُخرَجاً** ولا تَدخُلُ في
        // `candidatesTokenCount`: النَموذَجُ الافتِراضِيُّ اليَومَ
        // (`gemini-2.0-flash`) لا يُوَلِّدُها فَالحَقلُ غائِبٌ وقيمَتُه
        // صِفر، لكِنّ النَموذَجَ يُضبَطُ بِـ`Agents:{Name}:Model` وأَيُّ
        // نَموذَجٍ مِن سِلسِلَةِ ‏2.5 يُفَوتِرُها — فَإسقاطُها يُنقِصُ
        // الفاتورَةَ صامِتاً.
        var thoughts = UsageJson.NonNegative(u, "thoughtsTokenCount");

        // و`toolUsePromptTokenCount` مُدخَلٌ خارِجَ
        // `promptTokenCount` (المَجموعُ عِندَ جوجل =
        // ‏prompt + candidates + thoughts + toolUsePrompt) — فَيُضاف
        // ولا يُطرَح.
        var toolUse = UsageJson.NonNegative(u, "toolUsePromptTokenCount");

        return new AgentUsage(
            Math.Max(0, prompt - cached) + toolUse,
            UsageJson.NonNegative(u, "candidatesTokenCount") + thoughts,
            0,
            cached);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}

// ─── OpenAI (وَمُتَوافِقاتُه: GitHub Models, Groq, Cerebras, OpenRouter, Ollama…) ───
// أَيّ مُزَوِّد يَتَكَلَّم Chat Completions API يَعمَل بِتَبديل
// BaseUrl في مِلَفّ الوَكيل فَقَط (‏Agents:{Name}:BaseUrl أَو Agent:BaseUrl
// القَديم). أَمثِلَة في docs/LLM-ALTERNATIVES.md و docs/AGENT-TOOLS.md §1.
public sealed class OpenAIBackend : IAgentBackend
{
    private readonly string _apiKey;
    private readonly string _providerName;
    // ‏(‏2026-11-12، W13-6·١٥): العُنوانُ الَّذي كانَ `BaseAddress` لِعَميلٍ يُبنى لِكُلِّ مِلَفّ — والعَميلُ صارَ `ProviderHttp` يُعطى، والمُهلَةُ مِن الطَلَب (AgentCallBound).
    private readonly Uri _base;
    private readonly ProviderHttp<IAgentBackend> _http;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public OpenAIBackend(ProviderHttp<IAgentBackend> http, AgentProfile profile)
    {
        _http = http;
        _apiKey = profile.ApiKey;
        var baseUrl = (profile.BaseUrl ?? "https://api.openai.com/").TrimEnd('/') + "/";
        _base = new Uri(baseUrl);
        _providerName = (profile.ProviderLabel ?? InferProvider(baseUrl)).ToLowerInvariant();
    }

    /// <summary>العُنوان الفِعليّ — لِلتَحَقُّق ولِتَمييز الخَلفيّات في السِجِلّ.</summary>
    public string BaseUrl => _base.ToString();

    /// <inheritdoc/>
    public string Endpoint => BaseUrl;

    private static string InferProvider(string baseUrl)
    {
        if (baseUrl.Contains("groq"))       return "groq";
        if (baseUrl.Contains("cerebras"))   return "cerebras";
        if (baseUrl.Contains("openrouter")) return "openrouter";
        if (baseUrl.Contains("11434") || baseUrl.Contains("localhost")) return "ollama";
        return "openai";
    }

    public string ProviderName => _providerName;
    public string DefaultModel => "gpt-4o";
    public bool IsConfigured => !string.IsNullOrEmpty(_apiKey) || _providerName == "ollama";

    public Task<AgentBackendResponse> CallAsync(AgentRequest req, CancellationToken ct) => CallAsync(ModelCalls.Unresolved(), req, ct);

    public async Task<AgentBackendResponse> CallAsync(ProviderCall call, AgentRequest req, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        // OpenAI يُخَزِّن prefixes تلقائيّاً (>1024 token) — لا config مَطلوب.
        var messages = new List<object>
        {
            new { role = "system", content = req.SystemPrompt }
        };
        foreach (var m in req.Messages) messages.Add(ToOpenAIMessage(m));

        var body = new Dictionary<string, object?>
        {
            ["model"] = req.Model,
            ["messages"] = messages.ToArray(),
            ["tools"] = req.Tools.Select(t => new
            {
                type = "function",
                function = new
                {
                    name = t.Name,
                    description = t.Description,
                    parameters = JsonSerializer.Deserialize<JsonElement>(t.InputSchemaJson)
                }
            }).ToArray(),
            ["max_completion_tokens"] = req.MaxTokens
        };
        if (req.Model.Contains("gpt-oss", StringComparison.OrdinalIgnoreCase))
            body["reasoning_effort"] = "low";

        using var http = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, "v1/chat/completions"))
        {
            Content = JsonContent.Create(body, options: JsonOpts)
        };
        http.Headers.Add("Authorization", "Bearer " + _apiKey);

        using var bound = AgentCallBound.Start(req.Wait, ct);
        try
        {
            var resp = await _http.SendAsync(call.By(ProviderNames.OpenAiCompatible), http,
                async (r, _) => new ModelAnswer((int)r.StatusCode, await r.Content.ReadAsStringAsync(bound.Token)),
                a => ModelCalls.Accepted(a, ReadUsage), bound.Token);
            var json = resp.Json;
            if (!resp.IsSuccessStatusCode)
                return new AgentBackendResponse(null, null,
                    AgentErrorText.Http(ProviderName, Endpoint, resp.Status, Truncate(json, 500)));

            using var doc = JsonDocument.Parse(json);
            var choices = doc.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0)
                return new AgentBackendResponse(null, null,
                    AgentErrorText.Malformed(ProviderName, Endpoint, "no choices"));
            var choice = choices[0];
            var msg = choice.GetProperty("message");
            var finishReason = choice.TryGetProperty("finish_reason", out var fr) &&
                               fr.ValueKind == JsonValueKind.String ? fr.GetString() : null;

            string? text = msg.TryGetProperty("content", out var c) &&
                           c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            AgentToolCallOut? tool = null;
            if (msg.TryGetProperty("tool_calls", out var tc) &&
                tc.ValueKind == JsonValueKind.Array && tc.GetArrayLength() > 0)
            {
                var first = tc[0];
                var fn = first.GetProperty("function");
                tool = new AgentToolCallOut(
                    first.GetProperty("id").GetString() ?? "",
                    fn.GetProperty("name").GetString() ?? "",
                    fn.GetProperty("arguments").GetString() ?? "{}");
            }
            if (tool is null && (string.IsNullOrWhiteSpace(text)
                || string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase)))
                return new AgentBackendResponse(null, null,
                    AgentErrorText.Malformed(ProviderName, Endpoint,
                        $"incomplete response (finish_reason={finishReason ?? "empty"})"));
            return new AgentBackendResponse(text, tool, null, ReadUsage(doc.RootElement));
        }
        catch (Exception ex) when (AgentCallBound.Expired(ex, bound, ct))
        {
            return new AgentBackendResponse(null, null,
                AgentErrorText.Timeout(ProviderName, Endpoint, req.Wait));
        }
        catch (Exception ex)
        {
            return new AgentBackendResponse(null, null,
                AgentErrorText.Exception(ProviderName, Endpoint, ex.Message));
        }
    }

    private static object ToOpenAIMessage(AgentMessage m)
    {
        if (m.Role == "assistant")
        {
            var obj = new Dictionary<string, object?> { ["role"] = "assistant" };
            if (!string.IsNullOrEmpty(m.Text)) obj["content"] = m.Text;
            if (m.ToolCall is not null)
                obj["tool_calls"] = new[]
                {
                    new
                    {
                        id = m.ToolCall.Id,
                        type = "function",
                        function = new
                        {
                            name = m.ToolCall.Name,
                            arguments = m.ToolCall.InputJson
                        }
                    }
                };
            return obj;
        }
        else
        {
            if (m.ToolResult is not null)
                return new
                {
                    role = "tool",
                    tool_call_id = m.ToolResult.ToolCallId,
                    content = m.ToolResult.Content
                };
            return new { role = "user", content = m.Text ?? "" };
        }
    }

    /// <summary>
    /// <para><b>شَكلُ OpenAI ومُتَوافِقاتِه</b>:
    /// <c>usage.{prompt_tokens, completion_tokens,
    /// prompt_tokens_details.cached_tokens}</c>.</para>
    ///
    /// <para><b>ويَتَقاسَمُ الاسمَ <c>usage</c> مَعَ أَنثروبيك
    /// ويُخالِفُه في المَعجَمِ كُلِّه</b> — فَالقارِئُ يَنظُرُ في
    /// المِفتاحِ الداخِليِّ لا في الاسمِ الخارِجيّ، ويُقاسُ ذلك
    /// بِإعطاءِ كُلِّ قارِئٍ جِسمَ الآخَر.</para>
    ///
    /// <para><b>و<c>prompt_tokens</c> يَشمَلُ المُخَزَّن</b> كَما عِندَ
    /// جيميناي — فَيُطرَح. والتَخزينُ هُنا <b>تِلقائيٌّ بِلا
    /// إعداد</b> (‏prefix &gt; 1024 توكن) كَما يَقولُ تَعليقُ
    /// <see cref="CallAsync"/>، فَلا عَدّادَ كِتابَةٍ يَرُدُّه
    /// المُزَوِّدُ ولا كِتابَةَ تُفَوتَر.</para>
    /// </summary>
    public static AgentUsage? ReadUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("usage", out var u)
            || u.ValueKind != JsonValueKind.Object
            || !u.TryGetProperty("prompt_tokens", out _)) return null;

        var cached = u.TryGetProperty("prompt_tokens_details", out var d)
                     && d.ValueKind == JsonValueKind.Object
            ? UsageJson.NonNegative(d, "cached_tokens") : 0;

        return new AgentUsage(
            Math.Max(0, UsageJson.NonNegative(u, "prompt_tokens") - cached),
            UsageJson.NonNegative(u, "completion_tokens"),
            0,
            cached);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
