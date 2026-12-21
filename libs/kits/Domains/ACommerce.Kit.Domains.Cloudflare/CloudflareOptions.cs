namespace ACommerce.Kit.Domains.Cloudflare;

public sealed class CloudflareOptions
{
    public string ApiToken { get; set; } = "";
    public string ZoneId { get; set; } = "";
    public string FallbackOrigin { get; set; } = "";
    public int TimeoutSeconds { get; set; } = CloudflareEnvironment.DefaultTimeoutSeconds;
}

public static class CloudflareEnvironment
{
    public const string SectionKey = "Domains:Cloudflare";
    public const string ApiTokenKey = "Domains:Cloudflare:ApiToken";
    public const string ZoneIdKey = "Domains:Cloudflare:ZoneId";
    public const string FallbackOriginKey = "Domains:Cloudflare:FallbackOrigin";
    public const string BaseUrl = "https://api.cloudflare.com/client/v4";
    public const int DefaultTimeoutSeconds = 15;
    public const string DvHttp = "http";
    public const string DvType = "dv";
    public const string MinTlsVersion = "1.2";

    public static bool IsConfigured(CloudflareOptions? options)
        => options is not null
           && !string.IsNullOrWhiteSpace(options.ApiToken)
           && !string.IsNullOrWhiteSpace(options.ZoneId);

    public static TimeSpan Timeout(int seconds)
        => TimeSpan.FromSeconds(seconds > 0 ? seconds : DefaultTimeoutSeconds);

    public static string CnameTarget(CloudflareOptions? options)
        => string.IsNullOrWhiteSpace(options?.FallbackOrigin)
            ? ""
            : options!.FallbackOrigin.Trim().TrimEnd('.').ToLowerInvariant();
}

public sealed record CloudflareDnsRecord(string Type, string Name, string Value);

public sealed record CloudflareCustomHostname(
    string Id,
    string Hostname,
    string Status,
    string SslStatus,
    IReadOnlyList<CloudflareDnsRecord> ValidationRecords,
    CloudflareDnsRecord? OwnershipRecord);

public sealed record CloudflareHostnameResult(
    bool Ok,
    int StatusCode,
    string? Error,
    CloudflareCustomHostname? Hostname)
{
    public static CloudflareHostnameResult Fail(int status, string error)
        => new(false, status, error, null);
}

public sealed record CloudflareActionResult(bool Ok, int StatusCode, string? Error);
