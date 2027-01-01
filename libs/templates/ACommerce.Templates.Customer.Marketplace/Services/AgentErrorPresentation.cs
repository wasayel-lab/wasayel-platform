using System.Text.RegularExpressions;

namespace ACommerce.Templates.Customer.Marketplace.Services;

/// <summary>نَصٌّ واحِدٌ يَحجُب تَفاصيلَ المُزَوِّدِ وَالخادِمِ عَنِ المُستَخدِمِ وَيُطعِمُ الوَكيلَ سَبَباً مُختَصَراً.</summary>
public static partial class AgentErrorPresentation
{
    public const string Generic = "تَعَذَّرَ إِكمَالُ الطَّلَبِ الآنَ. أَعِدِ المُحَاوَلَةَ بَعدَ لَحظَةٍ.";
    public const string ModelUnavailable = "خِدمَةُ الوَكيلِ غَيرُ مُتَوَفِّرَةٍ حَالِيّاً. حَاوِل لَاحِقاً.";
    public const string ToolFailed = "تَعَذَّرَ تَنفِيذُ الإِجرَاءِ. رَاجِعِ البَيَانَاتِ وَحَاوِل مَرَّةً أُخرَى.";
    public const string MalformedToolCall = "لَم يَستَوفِ الطَّلَبُ البَيَانَاتِ المَطلُوبَةَ. أَعِد صِيَاغَةَ طَلَبِكَ.";
    public const string Busy = "خِدمَةُ الوَكيلِ مُزدَحِمَةٌ حَالِيّاً. أَعِدِ المُحَاوَلَةَ بَعدَ لَحظَةٍ.";
    public const string Timeout = "اِستَغرَقَ رَدُّ الوَكيلِ وَقتاً أَطوَلَ مِنَ المُعتادِ. أَعِدِ المُحَاوَلَةَ بَعدَ لَحظَةٍ.";
    public const string Incomplete = "لَم يَصِل رَدٌّ مُكتَمِلٌ مِنَ الوَكيلِ. أَعِدِ المُحَاوَلَةَ بَعدَ لَحظَةٍ.";
    public const string RequestTooLong = "طَلَبُكَ أَطوَلُ مِنَ الحَدِّ المَسموحِ. اِختَصِر رِسالَتَكَ أَوِ اِبدَأ مُحاوَلَةً أُخرَى.";

    [GeneratedRegex(@"^(?:\s*⚠️|.*(?:tool_use_failed|Tool call validation failed|did not match schema|parameters for tool|missing properties|failed_generation)|.*(?:groq|openai|anthropic|gemini|cerebras|openrouter|ollama)\s*\([^)]*\)\s*\d{3}:|.*""error""\s*:\s*\{)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DiagnosticPattern();

    public static bool IsDiagnostic(string? text)
        => !string.IsNullOrWhiteSpace(text) && DiagnosticPattern().IsMatch(text);

    public static bool IsFailureText(string? text)
        => text is Generic or ModelUnavailable or ToolFailed or MalformedToolCall
            or Busy or Timeout or Incomplete or RequestTooLong;

    /// <summary>سَبَبٌ عَرَبِيٌّ آمِنٌ لِلمُستَخدِمِ مِن تَشخيصٍ خامٍ — التَفاصيلُ الخامُّ تَبقى في سِجِلِّ الخادِمِ فَقَط.</summary>
    public static string ReasonFor(string? diagnostic)
    {
        if (string.IsNullOrWhiteSpace(diagnostic)) return Generic;
        var d = diagnostic;
        bool Has(params string[] parts) => parts.Any(p => d.Contains(p, StringComparison.OrdinalIgnoreCase));
        if (Has("timeout:", "timed out", "no answer within")) return Timeout;
        if (Has("429", "rate limit", "rate_limit", "too many requests", "quota", "tokens per minute"))
            return Busy;
        if (Has("empty response", "incomplete response", "no choices")) return Incomplete;
        if (Has("413", "request too large", "context_length", "too many tokens", "maximum context"))
            return RequestTooLong;
        if (Has("tool_use_failed", "tool call validation", "did not match schema", "parameters for tool", "missing properties", "failed_generation"))
            return MalformedToolCall;
        if (Has("401", "403", "500", "502", "503", "504", "unauthorized", "invalid api key", "unavailable", "exception:"))
            return ModelUnavailable;
        return Generic;
    }

    public static string Clean(string? text, string fallback = Generic)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        if (IsDiagnostic(text)
            || text.Contains("Exception:", StringComparison.OrdinalIgnoreCase)
            || text.Contains("System.", StringComparison.Ordinal)
            || text.Contains("رُفِضَت الحُمولَة", StringComparison.Ordinal)
            || text.Contains("JSON تالِف:", StringComparison.Ordinal)
            || text.Contains("خَطَأ في تَنفيذ الأَداة:", StringComparison.Ordinal)
            || text.Contains("تَعَذَّرَت قِراءَة التَعريف:", StringComparison.Ordinal)
            || text.Contains("لا يوجَد مِفتاح", StringComparison.Ordinal)
            || text.Contains("فَشِلَ نِداءُ النَموذَج", StringComparison.Ordinal))
            return fallback;
        return text;
    }
}
