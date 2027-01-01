using System.Collections.Concurrent;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Configuration;

namespace ACommerce.Templates.Customer.Marketplace.Services;

// ─── ملفّات تَعريف الوُكَلاء ──────────────────────────────────────────
// المِنَصَّة تُشَغِّل أَكثَر مِن وَكيل مَنطِقيّ واحِد، ولِكُلٍّ حاجَة
// مُختَلِفَة: وَكيل التَحليل يَحتاج نَموذجاً ذَكيّاً (دِراسَة جَدوى
// كامِلَة بِـ JSON)، ووَكيل الاستوديو يَحتاج نَموذجاً أَخَفّ وأَسرَع
// (نِداء أَدَوات قَصير). قَبل هذِه الطَبَقَة كانا يَتَقاسَمان خَلفيَّةً
// واحِدَة singleton ومِفتاحاً واحِداً، وكانَت قِراءَة الإعدادات
// مُبَعثَرَة داخِل كُلّ خَلفيَّة عَلى حِدَة.
//
// الآن: **مَوضِع واحِد** يَحُلّ الإعدادات (AgentProfileResolver)،
// و**مُزَوِّد مُسَمّى** يَبني خَلفيَّة لِكُلّ مِلَفّ مُتَمايِز
// (AgentBackendProvider)، والخَلفيّات نَفسُها صارَت خيارات-صِرفَة
// لا تَعرِف IConfiguration إطلاقاً.

/// <summary>أَسماء الوُكَلاء المَنطِقيّين. الاسم هو مِفتاح قِسم الإعدادات
/// <c>Agents:{Name}:*</c>، والبِنيَة مَفتوحَة لِأَسماء قادِمَة.</summary>
public static class AgentNames
{
    /// <summary>وَكيل الاستوديو/التَصميم — نِداء أَدَوات على المُستَأجِرين.</summary>
    public const string Studio = "Studio";

    /// <summary>وَكيل التَحليل الاستثماريّ (الحاضِنَة) — دِراسَة جَدوى JSON.</summary>
    public const string Analysis = "Analysis";
}

/// <summary>
/// خيارات وَكيل واحِد بَعد الحَلّ الكامِل. كُلّ ما تَحتاجُه الخَلفيَّة
/// لِتَعمَل — بِلا IConfiguration وبِلا قِراءَة بيئَة مُتَأَخِّرَة.
/// </summary>
/// <param name="Name">اسم الوَكيل المَنطِقيّ (<see cref="AgentNames"/>).</param>
/// <param name="Provider">‏<c>anthropic | gemini | openai</c> — مُطَبَّع صَغيراً ومَقصوص المَسافات.</param>
/// <param name="BaseUrl">عُنوان مُتَوافِق OpenAI (‏GitHub Models، Groq، Ollama…) أَو null لِلافتِراضيّ.</param>
/// <param name="ApiKey">المِفتاح بَعد سُقوط الإعدادات ثُمّ البيئَة. سِلسِلَة فارِغَة = غَير مُهَيَّأ.</param>
/// <param name="Model">النَموذج الصَريح، أَو null فَيُؤخَذ افتِراضيّ الخَلفيَّة.</param>
/// <param name="ProviderLabel">تَسميَة المُزَوِّد المَعروضَة (خَلفيَّة OpenAI فَقَط)، أَو null فَتُستَنتَج.</param>
public sealed record AgentProfile(
    string Name,
    string Provider,
    string? BaseUrl,
    string ApiKey,
    string? Model,
    string? ProviderLabel);

/// <summary>وِجهَةُ نِداءٍ واحِدَة: مِلَفُّها وَخَلفِيَّتُها وَنَموذَجُها. تَتَرَتَّبُ
/// الوِجهاتُ في <see cref="IAgentBackendProvider.RoutesFor"/> فَتُجرَّبُ بِالتَرتيب
/// حَتّى تَنجَحَ واحِدَةٌ — فَلا يوقِفُ استِنزافُ حِصَّةِ مُزَوِّدٍ الوَكيلَ كُلَّه.</summary>
public sealed record AgentBackendRoute(
    AgentProfile Profile,
    IAgentBackend Backend,
    string Model);

/// <summary>
/// قاعِدَة السُقوط الوَحيدَة في المِنَصَّة لِإعدادات الوُكَلاء:
/// <code>Agents:{Name}:{Key}  ←  Agent:{Key} (القَديم)  ←  مُتَغَيِّر البيئَة</code>
/// أَوَّل قيمَة **غَير فارِغَة** في السِلسِلَة تَفوز؛ القيمَة الفارِغَة أَو
/// المَسافات البيضاء تُعامَل كَغائِبَة (‏<c>appsettings.json</c> يَشحَن
/// <c>"ApiKey": ""</c> و<c>"Model": ""</c> كَحَشو، والمَقصود بِهِما
/// «غَير مَضبوط» لا «سِلسِلَة فارِغَة»).
/// </summary>
public static class AgentProfileResolver
{
    /// <summary>يَحُلّ مِلَفّ وَكيل مِن الإعدادات. <paramref name="env"/>
    /// لِلاختِبار فَقَط — الافتِراضيّ بيئَة العَمَليَّة الحَقيقيَّة.</summary>
    public static AgentProfile Resolve(
        IConfiguration cfg, string agentName, Func<string, string?>? env = null)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (string.IsNullOrWhiteSpace(agentName))
            throw new ArgumentException("اسم الوَكيل مَطلوب.", nameof(agentName));

        env ??= Environment.GetEnvironmentVariable;

        // مُسَمّى أَوَّلاً، ثُمّ المِفتاح القَديم المُشتَرَك.
        string? Read(string key) => FirstSet(cfg[$"Agents:{agentName}:{key}"], cfg[$"Agent:{key}"]);

        return ResolveSection(agentName, Read, env);
    }

    /// <summary>سِلسِلَةُ الوِجهاتِ المَرتَّبَة لِوَكيل: الأَساسِيَّة ثُمَّ
    /// <c>Agents:{Name}:Fallbacks:{i}:*</c> بِتَرتيبٍ عَدَديّ. وَإِذا كانَ
    /// <paramref name="reviewLane"/> صَحيحاً رُتِّبَت وِجهاتُ
    /// <c>Agents:{Name}:Reviewer:*</c> أَوَّلاً (إِن وُجِدَت) ثُمَّ السِلسِلَةُ
    /// العامَّة كَخَطٍّ أَخير.</summary>
    public static IReadOnlyList<AgentProfile> ResolveChain(
        IConfiguration cfg, string agentName, bool reviewLane = false,
        Func<string, string?>? env = null)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (string.IsNullOrWhiteSpace(agentName))
            throw new ArgumentException("اسم الوَكيل مَطلوب.", nameof(agentName));

        env ??= Environment.GetEnvironmentVariable;

        var main = new List<AgentProfile> { Resolve(cfg, agentName, env) };
        AddFallbacks(main, cfg, env, $"Agents:{agentName}:Fallbacks");

        if (!reviewLane)
            return Distinct(main);

        var reviewerPrimary = ReadSectionProfile(cfg, env, $"Agents:{agentName}:Reviewer", agentName);
        if (reviewerPrimary is null)
            return Distinct(main);

        var reviewer = new List<AgentProfile> { reviewerPrimary };
        AddFallbacks(reviewer, cfg, env, $"Agents:{agentName}:Reviewer:Fallbacks");
        reviewer.AddRange(main);
        return Distinct(reviewer);
    }

    private static AgentProfile ResolveSection(
        string agentName, Func<string, string?> read, Func<string, string?> env)
    {
        var provider = (read("Provider") ?? "anthropic").Trim().ToLowerInvariant();

        return new AgentProfile(
            Name:          agentName,
            Provider:      provider,
            BaseUrl:       read("BaseUrl"),
            ApiKey:        read("ApiKey") ?? EnvApiKey(provider, env) ?? "",
            Model:         read("Model"),
            ProviderLabel: read("ProviderLabel"));
    }

    private static void AddFallbacks(
        List<AgentProfile> list, IConfiguration cfg, Func<string, string?> env, string section)
    {
        var children = cfg.GetSection(section).GetChildren()
            .Select(c => (Child: c, Index: int.TryParse(c.Key, out var i) ? i : int.MaxValue))
            .OrderBy(x => x.Index)
            .ThenBy(x => x.Child.Key, StringComparer.Ordinal)
            .ToList();

        foreach (var (child, _) in children)
        {
            if (!child.GetChildren().Any()) continue;
            var prefix = $"{section}:{child.Key}";
            var profile = ReadSectionProfile(cfg, env, prefix, string.Empty);
            if (profile is not null) list.Add(profile);
        }
    }

    private static AgentProfile? ReadSectionProfile(
        IConfiguration cfg, Func<string, string?> env, string prefix, string fallbackName)
    {
        var section = cfg.GetSection(prefix);
        if (!section.GetChildren().Any()) return null;

        string? Read(string key) => FirstSet(section[key], null);
        var hasAny = section.GetChildren().Any(c => !string.IsNullOrWhiteSpace(c.Value));
        if (!hasAny) return null;

        var provider = (Read("Provider") ?? "anthropic").Trim().ToLowerInvariant();
        var profileName = fallbackName.Length > 0 ? fallbackName : prefix;
        return ResolveSection(profileName, Read, env);
    }

    private static IReadOnlyList<AgentProfile> Distinct(List<AgentProfile> profiles)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<AgentProfile>(profiles.Count);
        foreach (var p in profiles)
        {
            var key = string.Join('\u001f', p.Provider, p.BaseUrl ?? "", p.ApiKey, p.Model ?? "", p.ProviderLabel ?? "");
            if (seen.Add(key)) result.Add(p);
        }
        return result;
    }

    /// <summary>سُقوط مُتَغَيِّرات البيئَة — هو نَفسُه الَّذي كانَ داخِل كُلّ
    /// خَلفيَّة، مَنقولاً إلى هُنا. يُختار بِحَسَب المُزَوِّد المَحلول، تَماماً
    /// كَما كانَ يُختار بِحَسَب صَنف الخَلفيَّة المُنشَأ.</summary>
    private static string? EnvApiKey(string provider, Func<string, string?> env) => provider switch
    {
        "gemini" => FirstSet(env("GEMINI_API_KEY"), env("GOOGLE_API_KEY")),
        "openai" => FirstSet(env("OPENAI_API_KEY"), env("GROQ_API_KEY"),
                             env("CEREBRAS_API_KEY"), env("OPENROUTER_API_KEY")),
        _        => FirstSet(env("ANTHROPIC_API_KEY")),
    };

    private static string? FirstSet(params string?[] candidates)
    {
        foreach (var c in candidates)
            if (!string.IsNullOrWhiteSpace(c)) return c;
        return null;
    }
}

/// <summary>
/// مُزَوِّد الخَلفيّات المُسَمّى. يَحُلّ المِلَفّ مَرَّةً واحِدَة لِكُلّ اسم،
/// ويُخَزِّن خَلفيَّةً واحِدَة لِكُلّ مِلَفّ **مُتَمايِز**.
/// </summary>
public interface IAgentBackendProvider
{
    /// <summary>المِلَفّ المَحلول لِهذا الوَكيل (مُخَزَّن).</summary>
    AgentProfile ProfileFor(string agentName);

    /// <summary>الخَلفيَّة الَّتي يَستَخدِمُها هذا الوَكيل (مُخَزَّنَة، ومُشتَرَكَة
    /// بَين الوُكَلاء ذَوي الإعدادات المُتَطابِقَة).</summary>
    IAgentBackend For(string agentName);

    /// <summary>النَموذج الفِعليّ: نَموذج المِلَفّ، وإن غابَ فافتِراضيّ الخَلفيَّة.</summary>
    string ModelFor(string agentName);

    /// <summary>سِلسِلَةُ الوِجهاتِ المَرتَّبَة (الأَساسِيَّة ثُمَّ البَدائِل).
    /// الافتِراضِيّ وِجهَةٌ واحِدَة حَتّى لا تَنكَسِرَ المُزَوِّداتُ البَسيطَة
    /// وَالمُحاكياتُ في الاختِبارات.</summary>
    IReadOnlyList<AgentBackendRoute> RoutesFor(string agentName, bool reviewLane = false)
        => new[]
        {
            new AgentBackendRoute(
                ProfileFor(agentName),
                For(agentName),
                ModelFor(agentName)),
        };
}

/// <inheritdoc cref="IAgentBackendProvider"/>
public sealed class AgentBackendProvider : IAgentBackendProvider
{
    private readonly IConfiguration _cfg;
    private readonly ProviderHttp<IAgentBackend> _http;
    private readonly ConcurrentDictionary<string, AgentProfile> _profiles =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<BackendKey, IAgentBackend> _backends = new();
    private readonly ConcurrentDictionary<RouteKey, IReadOnlyList<AgentBackendRoute>> _routes = new();

    /// <summary>‏(‏2026-11-12، الموجَة ١٣ W13-6·١٥ — ADR-051 §١٩؛ التَصميم §6.1) <b>والعَميلُ يُعطى لِكُلِّ خَلفِيَّة</b>: <paramref name="http"/> مِن الحاوِيَة
    /// (<c>AddProviderHttp&lt;IAgentBackend&gt;</c> في القالِب) — كانَت كُلُّ خَلفِيَّةٍ تَبني عَميلَها بِـ<c>new</c> فَلا يَمُرُّ نِداؤُها بِالمُستَدعي المَعدود.</summary>
    public AgentBackendProvider(ProviderHttp<IAgentBackend> http, IConfiguration cfg)
    {
        _http = http;
        _cfg = cfg;
    }

    public AgentProfile ProfileFor(string agentName)
        => _profiles.GetOrAdd(agentName, n => AgentProfileResolver.Resolve(_cfg, n));

    public IAgentBackend For(string agentName)
        => BackendFor(ProfileFor(agentName));

    public string ModelFor(string agentName)
        => ProfileFor(agentName).Model ?? For(agentName).DefaultModel;

    public IReadOnlyList<AgentBackendRoute> RoutesFor(string agentName, bool reviewLane = false)
        => _routes.GetOrAdd(new RouteKey(agentName, reviewLane), k =>
        {
            var profiles = AgentProfileResolver.ResolveChain(_cfg, k.AgentName, k.ReviewLane);
            var routes = new List<AgentBackendRoute>(profiles.Count);
            foreach (var profile in profiles)
            {
                var backend = BackendFor(profile);
                routes.Add(new AgentBackendRoute(
                    profile,
                    backend,
                    profile.Model ?? backend.DefaultModel));
            }
            return routes;
        });

    private IAgentBackend BackendFor(AgentProfile profile)
        => _backends.GetOrAdd(BackendKey.From(profile),
            _ => AgentBackendFactory.Create(_http, profile));

    /// <summary>
    /// هُوِيَّة الخَلفيَّة — ما يُغَيِّر **الاتِّصال** فَقَط. النَموذج ليس
    /// جُزءاً مِنها عَمداً: الخَلفيَّة لا تَحمِل نَموذجاً، بَل يُمَرَّر في
    /// كُلّ <see cref="AgentRequest"/>. فَوَكيلان بِنَفس المِفتاح والعُنوان
    /// ونَموذَجَين مُختَلِفَين يَتَقاسَمان <c>HttpClient</c> واحِداً — وهو
    /// حال GitHub Models المَقصود بِالضَبط.
    /// </summary>
    private sealed record BackendKey(
        string Provider, string? BaseUrl, string ApiKey, string? ProviderLabel)
    {
        public static BackendKey From(AgentProfile p)
            => new(p.Provider, p.BaseUrl, p.ApiKey, p.ProviderLabel);
    }

    private sealed record RouteKey(string AgentName, bool ReviewLane);
}
