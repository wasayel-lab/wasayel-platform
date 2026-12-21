using System.Globalization;
using System.Text.RegularExpressions;

namespace ACommerce.Kit.Tenants;

public static class CustomDomainStatuses
{
    public const string Pending = "pending";
    public const string Active = "active";
    public const string Deactivated = "deactivated";
}

public sealed record CustomDomainDnsRecord(string Type, string Name, string Value);

/// <summary>
/// رِباطُ نِطاقٍ مُخَصَّصٍ بِمَتجَرٍ واحِد — مُعَرِّفُه الاِسمُ المُضيفُ
/// المُطَبَّعُ نَفسُه، لِيَكونَ سُؤالُ الوَسيطِ بِالمُضيفِ مُباشَراً بِلا فَهرَسَة.
/// </summary>
public sealed class CustomDomainBinding
{
    public string Id { get; set; } = "";
    public string Hostname => Id;
    public string TenantSlug { get; set; } = "";
    public string Status { get; set; } = CustomDomainStatuses.Pending;
    public string? ProviderHostnameId { get; set; }
    public string? SslStatus { get; set; }
    public List<CustomDomainDnsRecord> DnsRecords { get; set; } = new();
    public string? OwnershipName { get; set; }
    public string? OwnershipValue { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public bool IsActive => Status == CustomDomainStatuses.Active;
}

public enum CustomDomainCheck { Ok, Empty, Invalid, Managed }

public static class CustomDomainPolicy
{
    public const int MaxLength = 253;
    private static readonly Regex LabelPattern = new(
        "^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] BlockedSuffixes =
    [
        "wasayel.com", "fly.dev", "hf.space", "localhost", "local",
    ];

    public static bool TryNormalize(string? raw, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var text = raw.Trim().TrimEnd('.');
        if (text.Length == 0) return false;
        if (text.Contains("://", StringComparison.Ordinal)
            || text.Contains('/') || text.Contains('\\') || text.Contains('?')
            || text.Contains('#') || text.Contains('@') || text.Contains(':')
            || text.Contains('*') || text.Any(char.IsWhiteSpace))
            return false;

        string ascii;
        try
        {
            ascii = new IdnMapping().GetAscii(text).TrimEnd('.').ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (ascii.Length == 0 || ascii.Length > MaxLength) return false;
        var labels = ascii.Split('.');
        if (labels.Length < 2) return false;
        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63 || !LabelPattern.IsMatch(label))
                return false;
        }
        var tld = labels[^1];
        if (tld.Length < 2 || tld.All(char.IsDigit))
            return false;
        normalized = ascii;
        return true;
    }

    public static CustomDomainCheck Check(string? raw, string? baseDomain, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = "";
            return CustomDomainCheck.Empty;
        }
        if (!TryNormalize(raw, out normalized))
            return CustomDomainCheck.Invalid;
        return IsManaged(normalized, baseDomain) ? CustomDomainCheck.Managed : CustomDomainCheck.Ok;
    }

    public static bool IsManaged(string host, string? baseDomain)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var lower = host.Trim().TrimEnd('.').ToLowerInvariant();
        foreach (var suffix in BlockedSuffixes)
        {
            if (lower == suffix || lower.EndsWith("." + suffix, StringComparison.Ordinal))
                return true;
        }
        if (TryNormalize(baseDomain, out var apex)
            && (lower == apex || lower.EndsWith("." + apex, StringComparison.Ordinal)))
            return true;
        return false;
    }
}
