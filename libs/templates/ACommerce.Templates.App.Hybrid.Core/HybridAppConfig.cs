using System.Text.Json;
using System.Text.Json.Serialization;

namespace ACommerce.Templates.App.Hybrid.Core;

public static class HybridAppModes
{
    public const string Platform = "platform";
    public const string Store = "store";

    public static string Normalize(string? mode)
        => string.Equals(mode?.Trim(), Platform, StringComparison.OrdinalIgnoreCase)
            ? Platform
            : Store;
}

public static class HybridHomeLayouts
{
    public const string Showcase = "showcase";
    public const string Catalog = "catalog";
    public const string Agent = "agent";
    public const string Minimal = "minimal";

    public static readonly string[] All = [Showcase, Catalog, Agent, Minimal];

    public static bool IsValid(string? layout)
        => All.Contains(layout?.Trim().ToLowerInvariant(), StringComparer.Ordinal);

    public static string DefaultFor(string mode)
        => HybridAppModes.Normalize(mode) == HybridAppModes.Platform ? Agent : Showcase;

    public static string Normalize(string? layout, string mode)
    {
        var value = layout?.Trim().ToLowerInvariant();
        return IsValid(value) ? value! : DefaultFor(mode);
    }
}

/// <summary>إعدادات قالب تطبيق الجوال المركّب — يصل من الخادم أو من ملف التطبيق المدمج.</summary>
public sealed class HybridAppConfig
{
    public int SchemaVersion { get; set; } = 1;
    public string Mode { get; set; } = HybridAppModes.Store;
    public string StoreSlug { get; set; } = "";
    public string AppName { get; set; } = "";
    public string Tagline { get; set; } = "";
    public string BrandColor { get; set; } = "#198754";
    public string AccentColor { get; set; } = "#E8833A";
    public string City { get; set; } = "";
    public string BaseUrl { get; set; } = "https://wasayel.com";
    public string WebUrl { get; set; } = "";
    public string SupportUrl { get; set; } = "";
    public string LogoText { get; set; } = "";
    public HybridFeatures Features { get; set; } = new();
    public HybridHomeConfig Home { get; set; } = new();
    public HybridAgentConfig Agent { get; set; } = new();
}

public sealed class HybridFeatures
{
    public bool ExploreEnabled { get; set; } = true;
    public bool AgentEnabled { get; set; }
    public bool NotificationsEnabled { get; set; } = true;
    public bool ComplaintsEnabled { get; set; } = true;
    public bool SettingsEnabled { get; set; } = true;
}

public sealed class HybridHomeConfig
{
    public string Layout { get; set; } = HybridHomeLayouts.Showcase;
    public string Headline { get; set; } = "";
    public string Subheadline { get; set; } = "";
    public string PrimaryCta { get; set; } = "";
    public string SecondaryCta { get; set; } = "";
}

public sealed class HybridAgentConfig
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Welcome { get; set; } = "";
    public string Placeholder { get; set; } = "";
    public string Endpoint { get; set; } = "";
}

public sealed class HybridBuildOptions
{
    public string Mode { get; set; } = HybridAppModes.Platform;
    public string ApiBaseUrl { get; set; } = "https://wasayel.com";
    public string StoreSlug { get; set; } = "";
    public string ConfigUrl { get; set; } = "";
    public string ApplicationId { get; set; } = "";
    public HybridAppConfig? Fallback { get; set; }

    public string? ResolveConfigUrl()
    {
        var baseUrl = (string.IsNullOrWhiteSpace(ApiBaseUrl) ? "https://wasayel.com" : ApiBaseUrl.Trim()).TrimEnd('/');
        var explicitUrl = ConfigUrl?.Trim();
        if (!string.IsNullOrEmpty(explicitUrl))
        {
            if (Uri.TryCreate(explicitUrl, UriKind.Absolute, out var absolute)
                && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
                return absolute.ToString();
            if (explicitUrl.StartsWith('/')) return baseUrl + explicitUrl;
        }

        var mode = HybridAppModes.Normalize(Mode);
        if (mode == HybridAppModes.Platform) return baseUrl + "/api/mobile/app/config";

        var slug = StoreSlug?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(slug)) return null;
        return $"{baseUrl}/api/{Uri.EscapeDataString(slug)}/app/config";
    }
}

public static class HybridAppConfigDefaults
{
    public static HybridAppConfig Platform()
        => new()
        {
            Mode = HybridAppModes.Platform,
            AppName = "وسايل",
            Tagline = "منصة إنشاء متاجر إلكترونية متعددة البائعين جاهزة للإنتاج",
            BrandColor = "#198754",
            AccentColor = "#E8833A",
            BaseUrl = "https://wasayel.com",
            LogoText = "و",
            Features = new HybridFeatures
            {
                ExploreEnabled = false,
                AgentEnabled = true,
                NotificationsEnabled = true,
                ComplaintsEnabled = true,
                SettingsEnabled = true,
            },
            Home = new HybridHomeConfig
            {
                Layout = HybridHomeLayouts.Agent,
                Headline = "متجرك متعدد البائعين جاهز في دقائق",
                Subheadline = "تحدّث إلى الوكيل الذكي ليصمّم متجرك ويجهّزه للإنتاج",
                PrimaryCta = "ابدأ مع الوكيل",
                SecondaryCta = "الإعدادات",
            },
            Agent = new HybridAgentConfig
            {
                Title = "الوكيل الذكي",
                Subtitle = "مساعدك لبناء متجرك وإدارته",
                Welcome = "مرحباً بك في وسايل. أخبرني عن متجرك وسأبدأ بتجهيزه.",
                Placeholder = "اكتب رسالتك للوكيل…",
            },
        };

    public static HybridAppConfig StoreMode()
        => new()
        {
            Mode = HybridAppModes.Store,
            AppName = "متجري",
            Tagline = "تسوّق من بائعين موثوقين في مكان واحد",
            BrandColor = "#198754",
            AccentColor = "#E8833A",
            BaseUrl = "https://wasayel.com",
            LogoText = "م",
            Features = new HybridFeatures
            {
                ExploreEnabled = true,
                AgentEnabled = false,
                NotificationsEnabled = true,
                ComplaintsEnabled = true,
                SettingsEnabled = true,
            },
            Home = new HybridHomeConfig
            {
                Layout = HybridHomeLayouts.Showcase,
                Headline = "متجري",
                Subheadline = "تسوّق من بائعين موثوقين في مكان واحد",
                PrimaryCta = "تصفّح المتجر",
                SecondaryCta = "الإعدادات",
            },
            Agent = new HybridAgentConfig
            {
                Title = "وكيل المتجر",
                Subtitle = "مساعد التسوّق والطلب",
                Welcome = "مرحباً بك! اسألني عن المنتجات أو البائعين.",
                Placeholder = "اكتب سؤالك…",
            },
        };

    public static HybridAppConfig ForMode(string? mode)
        => HybridAppModes.Normalize(mode) == HybridAppModes.Platform ? Platform() : StoreMode();
}

public static class HybridAppConfigNormalizer
{
    private static readonly System.Text.RegularExpressions.Regex HexColor =
        new("^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string Clean(string? value, int maxLength)
    {
        var text = (value ?? "").Trim();
        return text.Length <= maxLength ? text : text[..maxLength].TrimEnd();
    }

    public static string NormalizeColor(string? value, string fallback)
    {
        var color = value?.Trim();
        if (string.IsNullOrEmpty(color) || !HexColor.IsMatch(color)) return fallback;
        if (color.Length == 4)
            color = $"#{color[1]}{color[1]}{color[2]}{color[2]}{color[3]}{color[3]}";
        return color.ToLowerInvariant();
    }

    public static string TrimUrl(string? value, string fallback)
    {
        var url = value?.Trim();
        if (string.IsNullOrEmpty(url)) return fallback;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return fallback;
        return url.TrimEnd('/');
    }

    public static HybridAppConfig Normalize(HybridAppConfig? config)
    {
        var cfg = config ?? HybridAppConfigDefaults.StoreMode();
        cfg.Mode = HybridAppModes.Normalize(cfg.Mode);
        cfg.SchemaVersion = cfg.SchemaVersion < 1 ? 1 : cfg.SchemaVersion;
        cfg.StoreSlug = Clean(cfg.StoreSlug, 64).ToLowerInvariant();
        cfg.Features ??= new HybridFeatures();
        cfg.Home ??= new HybridHomeConfig();
        cfg.Agent ??= new HybridAgentConfig();

        cfg.BaseUrl = TrimUrl(cfg.BaseUrl, "https://wasayel.com");
        cfg.AppName = Clean(cfg.AppName, 80);
        if (cfg.AppName.Length == 0)
            cfg.AppName = cfg.Mode == HybridAppModes.Platform ? "وسايل" : "متجري";

        cfg.Tagline = Clean(cfg.Tagline, 240);
        cfg.City = Clean(cfg.City, 80);
        cfg.BrandColor = NormalizeColor(cfg.BrandColor, "#198754");
        cfg.AccentColor = NormalizeColor(cfg.AccentColor, "#E8833A");

        var defaultWeb = cfg.Mode == HybridAppModes.Platform
            ? cfg.BaseUrl + "/"
            : string.IsNullOrEmpty(cfg.StoreSlug) ? cfg.BaseUrl + "/" : $"{cfg.BaseUrl}/{cfg.StoreSlug}/";
        cfg.WebUrl = TrimUrl(cfg.WebUrl, defaultWeb);
        var defaultSupport = cfg.Mode == HybridAppModes.Platform
            ? cfg.BaseUrl + "/complaints"
            : cfg.WebUrl.TrimEnd('/') + "/support";
        cfg.SupportUrl = TrimUrl(cfg.SupportUrl, defaultSupport);

        cfg.LogoText = Clean(cfg.LogoText, 4);
        if (cfg.LogoText.Length == 0)
        {
            var first = cfg.AppName.EnumerateRunes().FirstOrDefault();
            cfg.LogoText = first.ToString();
            if (string.IsNullOrEmpty(cfg.LogoText)) cfg.LogoText = "و";
        }

        cfg.Home.Layout = HybridHomeLayouts.Normalize(cfg.Home.Layout, cfg.Mode);
        cfg.Home.Headline = Clean(cfg.Home.Headline, 140);
        if (cfg.Home.Headline.Length == 0) cfg.Home.Headline = cfg.AppName;
        cfg.Home.Subheadline = Clean(cfg.Home.Subheadline, 300);
        if (cfg.Home.Subheadline.Length == 0) cfg.Home.Subheadline = cfg.Tagline;

        cfg.Home.PrimaryCta = Clean(cfg.Home.PrimaryCta, 48);
        if (cfg.Home.PrimaryCta.Length == 0)
            cfg.Home.PrimaryCta = cfg.Features.ExploreEnabled ? "تصفّح المتجر"
                : cfg.Features.AgentEnabled ? "ابدأ مع الوكيل"
                : "اكتشف المزيد";
        cfg.Home.SecondaryCta = Clean(cfg.Home.SecondaryCta, 48);
        if (cfg.Home.SecondaryCta.Length == 0)
            cfg.Home.SecondaryCta = cfg.Features.AgentEnabled && cfg.Features.ExploreEnabled
                ? "اسأل الوكيل"
                : cfg.Features.SettingsEnabled ? "الإعدادات" : "";

        cfg.Agent.Title = Clean(cfg.Agent.Title, 80);
        if (cfg.Agent.Title.Length == 0) cfg.Agent.Title = cfg.Mode == HybridAppModes.Platform ? "الوكيل الذكي" : "وكيل المتجر";
        cfg.Agent.Subtitle = Clean(cfg.Agent.Subtitle, 180);
        if (cfg.Agent.Subtitle.Length == 0) cfg.Agent.Subtitle = cfg.Mode == HybridAppModes.Platform ? "مساعدك لبناء متجرك وإدارته" : "مساعد التسوّق والطلب";
        cfg.Agent.Welcome = Clean(cfg.Agent.Welcome, 400);
        if (cfg.Agent.Welcome.Length == 0) cfg.Agent.Welcome = $"مرحباً بك في {cfg.AppName}. كيف أقدر أساعدك؟";
        cfg.Agent.Placeholder = Clean(cfg.Agent.Placeholder, 120);
        if (cfg.Agent.Placeholder.Length == 0) cfg.Agent.Placeholder = "اكتب رسالتك…";
        cfg.Agent.Endpoint = Clean(cfg.Agent.Endpoint, 300);

        return cfg;
    }
}

public static class HybridAppConfigJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    public static string Serialize(HybridAppConfig config)
        => JsonSerializer.Serialize(HybridAppConfigNormalizer.Normalize(config), Options);

    public static HybridAppConfig Deserialize(string? json, HybridAppConfig? fallback = null)
    {
        var baseline = HybridAppConfigNormalizer.Normalize(fallback ?? HybridAppConfigDefaults.StoreMode());
        if (string.IsNullOrWhiteSpace(json)) return baseline;
        try
        {
            var parsed = JsonSerializer.Deserialize<HybridAppConfig>(json, Options);
            return parsed is null ? baseline : HybridAppConfigNormalizer.Normalize(parsed);
        }
        catch (JsonException)
        {
            return baseline;
        }
    }
}
