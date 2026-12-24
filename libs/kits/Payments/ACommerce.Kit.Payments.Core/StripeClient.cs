using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Logging;

namespace ACommerce.Kit.Payments;

public sealed class StripeClient : IStoreGateway
{
    private const string BaseUrl = "https://api.stripe.com/v1";

    private readonly ProviderHttp<StripeClient> _http;
    private readonly ILogger<StripeClient> _log;

    public StripeClient(ProviderHttp<StripeClient> http, ILogger<StripeClient> log)
    {
        _http = http;
        _log = log;
    }

    public string Engine => ProviderNames.Stripe;
    public bool EchoesMetadata => true;

    public async Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default)
    {
        const string operation = "create checkout session";
        var secretKey = credentials.Value("secret_key");
        if (secretKey is null)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!MoyasarClient.IsSendable(draft))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        var fields = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"),
            new("line_items[0][price_data][currency]", "sar"),
            new("line_items[0][price_data][product_data][name]", StoreGatewayJson.Clip(draft.Description, 250)),
            new("line_items[0][price_data][unit_amount]", draft.Amount.ToString(CultureInfo.InvariantCulture)),
            new("line_items[0][quantity]", "1"),
            new("success_url", draft.SuccessUrl),
            new("cancel_url", draft.BackUrl),
            new("locale", "ar"),
            new("expires_at", StripeExpiry(draft.ExpiresAt).ToString(CultureInfo.InvariantCulture))
        };
        foreach (var pair in draft.Metadata)
            fields.Add(new($"metadata[{pair.Key}]", pair.Value));

        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + "/checkout/sessions")
        {
            Content = new FormUrlEncodedContent(fields)
        };
        Authorize(request, secretKey);
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => Read(root, requireUrl: true, operation), ct);
    }

    public async Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
    {
        const string operation = "retrieve checkout session";
        var secretKey = credentials.Value("secret_key");
        if (secretKey is null)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!StoreGatewayJson.IsSafeId(invoiceId))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        using var request = new HttpRequestMessage(
            HttpMethod.Get, BaseUrl + "/checkout/sessions/" + Uri.EscapeDataString(invoiceId));
        Authorize(request, secretKey);
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => Read(root, requireUrl: false, operation), ct);
    }

    public async Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
    {
        const string operation = "expire checkout session";
        var secretKey = credentials.Value("secret_key");
        if (secretKey is null)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!StoreGatewayJson.IsSafeId(invoiceId))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        using var request = new HttpRequestMessage(
            HttpMethod.Post, BaseUrl + "/checkout/sessions/" + Uri.EscapeDataString(invoiceId) + "/expire");
        Authorize(request, secretKey);
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => ReadExpired(root, invoiceId, operation), ct);
    }

    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Counted(ProviderCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var stamped = call.By(ProviderNames.Stripe);
        return (msg, ct) => _http.SendAsync(stamped, msg, ct);
    }

    private static void Authorize(HttpRequestMessage request, string secretKey)
        => request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(secretKey + ":")));

    private MoyasarResult<MoyasarInvoice> Read(JsonElement root, bool requireUrl, string operation)
    {
        var id = StoreGatewayJson.Text(root, "id");
        var status = StoreGatewayJson.Text(root, "status");
        var paymentStatus = StoreGatewayJson.Text(root, "payment_status");
        var currency = StoreGatewayJson.Text(root, "currency");
        if (id is null || !StoreGatewayJson.IsSafeId(id) || status is null || paymentStatus is null || currency is null
            || !StoreGatewayJson.TryProperty(root, "amount_total", out var amountElement)
            || StoreGatewayJson.MinorFromInteger(amountElement) is not { } amount
            || amount < 0)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "session");

        var url = StoreGatewayJson.Text(root, "url");
        if (requireUrl && (url is null || !StoreGatewayJson.IsAbsoluteWeb(url)))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "url");

        var normalized = string.Equals(paymentStatus, "paid", StringComparison.OrdinalIgnoreCase)
            ? MoyasarClient.PaidStatus
            : string.Equals(status, "expired", StringComparison.OrdinalIgnoreCase)
                ? MoyasarClient.ExpiredStatus
                : MoyasarClient.OpenStatus;
        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, normalized, amount, currency.ToUpperInvariant(), url, StoreGatewayJson.Metadata(root)));
    }

    private MoyasarResult<MoyasarInvoice> ReadExpired(JsonElement root, string fallbackId, string operation)
    {
        var id = StoreGatewayJson.Text(root, "id") ?? fallbackId;
        var status = StoreGatewayJson.Text(root, "status");
        if (id is null || !StoreGatewayJson.IsSafeId(id) || status is null)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "session");
        if (!string.Equals(status, "expired", StringComparison.OrdinalIgnoreCase))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Refused, null);

        var amount = StoreGatewayJson.TryProperty(root, "amount_total", out var amountElement)
                     && StoreGatewayJson.MinorFromInteger(amountElement) is { } minor
            ? minor
            : 0L;
        var currency = StoreGatewayJson.Text(root, "currency") ?? MoyasarClient.Currency;
        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, MoyasarClient.CanceledStatus, amount, currency.ToUpperInvariant(), null,
                StoreGatewayJson.Metadata(root)));
    }

    private static long StripeExpiry(DateTimeOffset? expiresAt)
    {
        var now = DateTimeOffset.UtcNow;
        var min = now.AddMinutes(31);
        var max = now.AddHours(23).AddMinutes(59);
        var expiry = expiresAt ?? max;
        if (expiry < min) expiry = min;
        if (expiry > max) expiry = max;
        return expiry.ToUnixTimeSeconds();
    }
}
