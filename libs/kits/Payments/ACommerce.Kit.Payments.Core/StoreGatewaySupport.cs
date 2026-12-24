using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace ACommerce.Kit.Payments;

internal static class StoreGatewayHttp
{
    public static async Task<MoyasarResult<T>> SendAsync<T>(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        HttpRequestMessage request,
        ILogger log,
        string operation,
        Func<JsonElement, MoyasarResult<T>> read,
        CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(MoyasarClient.TimeoutSeconds));
        HttpResponseMessage response;
        try
        {
            response = await send(request, cts.Token);
        }
        catch (HttpRequestException)
        {
            return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Unreachable, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Unreachable, null);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status >= 500) return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Unreachable, status);
            if (status == MoyasarFailures.RateLimitedStatus) return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.RateLimited, status);
            if (!response.IsSuccessStatusCode) return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Refused, status);

            var text = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(text))
                return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Unreadable, status);

            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Unreadable, status);
                return read(doc.RootElement.Clone());
            }
            catch (JsonException)
            {
                return StoreGatewayFails.Fail<T>(log, operation, MoyasarFailures.Unreadable, status);
            }
        }
    }

    public static HttpRequestMessage JsonPost(string url, object payload, Action<HttpRequestMessage>? authorize = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        authorize?.Invoke(request);
        return request;
    }

    public static HttpRequestMessage Get(string url, Action<HttpRequestMessage>? authorize = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        authorize?.Invoke(request);
        return request;
    }
}

internal static class StoreGatewayFails
{
    public static MoyasarResult<T> Fail<T>(ILogger log, string operation, string code, int? httpStatus)
    {
        log.LogWarning("[gateway] {Operation} ← {Code} (HTTP {Status})", operation, code, httpStatus?.ToString() ?? "—");
        return MoyasarResult<T>.Fail(MoyasarFailures.Describe(code, httpStatus));
    }

    public static MoyasarResult<T> Unreadable<T>(ILogger log, string operation, string field)
    {
        log.LogWarning("[gateway] {Operation} ← {Code} (لا «{Field}» في الرَدّ)", operation, MoyasarFailures.Unreadable, field);
        return MoyasarResult<T>.Fail(MoyasarFailures.Describe(MoyasarFailures.Unreadable, null));
    }
}

internal static class StoreGatewayJson
{
    public static string? Text(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object
           && root.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String
           && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    public static JsonElement? Obj(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object
           && root.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    public static bool TryProperty(JsonElement root, string name, out JsonElement value)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value)) return true;
        value = default;
        return false;
    }

    public static string? IdText(JsonElement root, string name)
    {
        if (!TryProperty(root, name, out var value)) return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static bool TryLong(JsonElement value, out long number)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out number)) return true;
        if (value.ValueKind == JsonValueKind.String
            && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            return true;
        number = 0;
        return false;
    }

    public static bool TryDecimal(JsonElement value, out decimal number)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out number)) return true;
        if (value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out number))
            return true;
        number = 0;
        return false;
    }

    public static long? MinorFromMajor(JsonElement value)
    {
        if (!TryDecimal(value, out var major)) return null;
        return FromMajor(major);
    }

    public static long? MinorFromInteger(JsonElement value)
        => TryLong(value, out var number) ? number : null;

    public static long? FromMajor(decimal major)
    {
        var minor = major * 100m;
        if (minor != decimal.Truncate(minor) || minor < 0 || minor > long.MaxValue) return null;
        return (long)minor;
    }

    public static decimal Major(long minor) => minor / 100m;

    public static bool IsAbsoluteWeb(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    public static bool IsSafeId(string? id)
    {
        if (id is not { Length: > 0 and <= 200 }) return false;
        for (var i = 0; i < id.Length; i++)
        {
            var c = id[i];
            var letterOrDigit = char.IsLetterOrDigit(c) && c < 128;
            if (i == 0 ? !letterOrDigit : !(letterOrDigit || c is '.' or '_' or ':' or '-')) return false;
        }
        return true;
    }

    public static string Clip(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max];
    }

    public static IReadOnlyDictionary<string, string> Metadata(JsonElement root)
    {
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Obj(root, "metadata") is not { } source) return metadata;
        foreach (var property in source.EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 } value)
                metadata[property.Name] = value;
        return metadata;
    }

    public static string? FirstNonEmpty(IReadOnlyDictionary<string, string> values)
        => values.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    public static string NewReference() => "W" + Guid.NewGuid().ToString("N");
}
