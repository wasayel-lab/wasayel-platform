using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Options;

namespace ACommerce.Kit.Domains.Cloudflare;

public sealed class CloudflareDomainsProvider
{
    private readonly CloudflareOptions _opts;
    private readonly ProviderHttp<CloudflareDomainsProvider> _http;
    private readonly string _baseUrl;

    public CloudflareDomainsProvider(
        IOptions<CloudflareOptions> options, ProviderHttp<CloudflareDomainsProvider> http)
    {
        _opts = options.Value;
        _http = http;
        _baseUrl = $"{CloudflareEnvironment.BaseUrl}/zones/{Uri.EscapeDataString(_opts.ZoneId.Trim())}/custom_hostnames";
    }

    public async Task<CloudflareHostnameResult> CreateCustomHostnameAsync(
        ProviderCall call, string hostname, CancellationToken ct = default)
    {
        var body = new Dictionary<string, object>
        {
            ["hostname"] = hostname,
            ["ssl"] = new Dictionary<string, object>
            {
                ["method"] = CloudflareEnvironment.DvHttp,
                ["type"] = CloudflareEnvironment.DvType,
                ["settings"] = new Dictionary<string, object>
                {
                    ["min_tls_version"] = CloudflareEnvironment.MinTlsVersion,
                },
            },
        };
        if (!string.IsNullOrWhiteSpace(_opts.FallbackOrigin))
            body["custom_origin_server"] = _opts.FallbackOrigin.Trim();
        using var msg = Request(HttpMethod.Post, _baseUrl, body);
        return await SendHostnameAsync(call, msg, ct);
    }

    public async Task<CloudflareHostnameResult> GetCustomHostnameAsync(
        ProviderCall call, string hostname, CancellationToken ct = default)
    {
        var path = $"{_baseUrl}?hostname={Uri.EscapeDataString(hostname)}";
        using var msg = Request(HttpMethod.Get, path, null);
        return await SendHostnameAsync(call, msg, ct);
    }

    public async Task<CloudflareActionResult> DeleteCustomHostnameAsync(
        ProviderCall call, string customHostnameId, CancellationToken ct = default)
    {
        var path = $"{_baseUrl}/{Uri.EscapeDataString(customHostnameId)}";
        using var msg = Request(HttpMethod.Delete, path, null);
        using var response = await _http.SendAsync(call.By(ProviderNames.Cloudflare), msg, ct);
        if (!response.IsSuccessStatusCode)
            return new(false, (int)response.StatusCode, await ErrorOfAsync(response, ct));
        return new(true, (int)response.StatusCode, null);
    }

    public async Task<CloudflareActionResult> SetFallbackOriginAsync(
        ProviderCall call, string origin, CancellationToken ct = default)
    {
        using var msg = Request(HttpMethod.Put, $"{_baseUrl}/fallback_origin",
            new Dictionary<string, object> { ["origin"] = origin });
        using var response = await _http.SendAsync(call.By(ProviderNames.Cloudflare), msg, ct);
        if (!response.IsSuccessStatusCode)
            return new(false, (int)response.StatusCode, await ErrorOfAsync(response, ct));
        return new(true, (int)response.StatusCode, null);
    }

    private HttpRequestMessage Request(HttpMethod method, string url, Dictionary<string, object>? body)
    {
        var msg = new HttpRequestMessage(method, url);
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opts.ApiToken.Trim());
        msg.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
            msg.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return msg;
    }

    private async Task<CloudflareHostnameResult> SendHostnameAsync(
        ProviderCall call, HttpRequestMessage msg, CancellationToken ct)
    {
        using var response = await _http.SendAsync(call.By(ProviderNames.Cloudflare), msg, ct);
        JsonDocument doc;
        try
        {
            doc = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        }
        catch (JsonException)
        {
            return CloudflareHostnameResult.Fail(
                (int)response.StatusCode, "cloudflare returned an unreadable response");
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (!response.IsSuccessStatusCode || !Success(root))
                return CloudflareHostnameResult.Fail((int)response.StatusCode, ErrorOf(root) ?? "cloudflare refused the request");

            if (root.TryGetProperty("result", out var result))
            {
                if (result.ValueKind == JsonValueKind.Array)
                {
                    if (result.GetArrayLength() == 0)
                        return CloudflareHostnameResult.Fail(404, "custom hostname not found");
                    return new(true, (int)response.StatusCode, null, ParseHostname(result[0]));
                }
                if (result.ValueKind == JsonValueKind.Object)
                    return new(true, (int)response.StatusCode, null, ParseHostname(result));
            }
            return CloudflareHostnameResult.Fail((int)response.StatusCode, "cloudflare response has no result");
        }
    }

    private static CloudflareCustomHostname ParseHostname(JsonElement element)
    {
        var id = Text(element, "id");
        var hostname = Text(element, "hostname");
        var status = Text(element, "status");
        var sslStatus = "";
        if (element.TryGetProperty("ssl", out var ssl) && ssl.ValueKind == JsonValueKind.Object)
            sslStatus = Text(ssl, "status");

        var records = new List<CloudflareDnsRecord>();
        if (ssl.ValueKind == JsonValueKind.Object
            && ssl.TryGetProperty("validation_records", out var vals)
            && vals.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in vals.EnumerateArray())
            {
                var txtName = Text(item, "txt_name");
                var txtValue = Text(item, "txt_value");
                if (!string.IsNullOrWhiteSpace(txtName))
                    records.Add(new("TXT", txtName, txtValue));
            }
        }

        CloudflareDnsRecord? ownership = null;
        if (element.TryGetProperty("ownership_verification", out var own)
            && own.ValueKind == JsonValueKind.Object)
        {
            var name = Text(own, "name");
            if (!string.IsNullOrWhiteSpace(name))
                ownership = new(TextUpper(own, "type", "TXT"), name, Text(own, "value"));
        }

        return new CloudflareCustomHostname(id, hostname, status, sslStatus, records, ownership);
    }

    private static string Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static string TextUpper(JsonElement element, string name, string fallback)
    {
        var text = Text(element, name);
        return string.IsNullOrWhiteSpace(text) ? fallback : text.ToUpperInvariant();
    }

    private static bool Success(JsonElement root)
        => root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;

    private static string? ErrorOf(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Array)
            return "cloudflare refused the request";
        foreach (var item in errors.EnumerateArray())
        {
            var message = Text(item, "message");
            var code = item.TryGetProperty("code", out var c) && c.TryGetInt32(out var n)
                ? n.ToString()
                : "";
            if (!string.IsNullOrWhiteSpace(message))
                return string.IsNullOrWhiteSpace(code) ? message : $"{code}: {message}";
        }
        return "cloudflare refused the request";
    }

    private static async Task<string?> ErrorOfAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return ErrorOf(doc.RootElement);
        }
        catch (JsonException)
        {
            return $"cloudflare returned {(int)response.StatusCode}";
        }
    }
}
