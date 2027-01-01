using System.Text.RegularExpressions;

namespace ACommerce.Templates.Customer.Marketplace.Services;

/// <summary>نَصٌّ واحِدٌ يَحجُب تَفاصيلَ المُزَوِّدِ وَالخادِمِ عَنِ المُستَخدِمِ وَيُطعِمُ الوَكيلَ سَبَباً مُختَصَراً.</summary>
public static partial class AgentErrorPresentation
{
    public const string Generic = "تَعَذَّرَ إِكمَالُ الطَّلَبِ الآنَ. أَعِدِ المُحَاوَلَةَ بَعدَ لَحظَةٍ.";
    public const string ModelUnavailable = "خِدمَةُ الوَكيلِ غَيرُ مُتَوَفِّرَةٍ حَالِيّاً. حَاوِل لَاحِقاً.";
    public const string ToolFailed = "تَعَذَّرَ تَنفِيذُ الإِجرَاءِ. رَاجِعِ البَيَانَاتِ وَحَاوِل مَرَّةً أُخرَى.";
    public const string MalformedToolCall = "لَم يَستَوفِ الطَّلَبُ البَيَانَاتِ المَطلُوبَةَ. أَعِد صِيَاغَةَ طَلَبِكَ.";

    [GeneratedRegex(@"^(?:\s*⚠️|.*(?:tool_use_failed|Tool call validation failed|did not match schema|parameters for tool|missing properties|failed_generation)|.*(?:groq|openai|anthropic|gemini|cerebras|openrouter|ollama)\s*\([^)]*\)\s*\d{3}:|.*""error""\s*:\s*\{)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DiagnosticPattern();

    public static bool IsDiagnostic(string? text)
        => !string.IsNullOrWhiteSpace(text) && DiagnosticPattern().IsMatch(text);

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
