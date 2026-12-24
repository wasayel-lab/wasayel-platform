using System.Text;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Logging;

namespace ACommerce.Kit.Payments;

public sealed class NoonClient : IStoreGateway
{
    private const string LiveBaseUrl = "https://api.sa.noonpayments.com/payment/v1";
    private const string TestBaseUrl = "https://api-test.sa.noonpayments.com/payment/v1";

    private readonly ProviderHttp<NoonClient> _http;
    private readonly ILogger<NoonClient> _log;

    public NoonClient(ProviderHttp<NoonClient> http, ILogger<NoonClient> log)
    {
        _http = http;
        _log = log;
    }

    public string Engine => ProviderNames.Noon;
    public bool EchoesMetadata => false;

    public async Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default)
    {
        const string operation = "create order";
        if (Connect(credentials) is not { } connection)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!MoyasarClient.IsSendable(draft))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        var payload = new
        {
            apiOperation = "INITIATE",
            order = new
            {
                reference = ReferenceOf(draft),
                amount = StoreGatewayJson.Major(draft.Amount),
                currency = MoyasarClient.Currency,
                name = StoreGatewayJson.Clip(draft.Description, 50),
                category = "pay",
                channel = "web"
            },
            configuration = new
            {
                returnUrl = draft.SuccessUrl,
                locale = "ar",
                paymentAction = "SALE"
            }
        };
        using var request = StoreGatewayHttp.JsonPost(connection.BaseUrl + "/order", payload,
            msg => msg.Headers.TryAddWithoutValidation("Authorization", connection.Authorization));
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => ReadCreated(root, draft, operation), ct);
    }

    public async Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
    {
        const string operation = "fetch order";
        if (Connect(credentials) is not { } connection)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!StoreGatewayJson.IsSafeId(invoiceId))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        using var request = StoreGatewayHttp.Get(
            connection.BaseUrl + "/order/" + Uri.EscapeDataString(invoiceId),
            msg => msg.Headers.TryAddWithoutValidation("Authorization", connection.Authorization));
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => ReadFetched(root, invoiceId, operation), ct);
    }

    public async Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
    {
        const string operation = "cancel order";
        if (Connect(credentials) is not { } connection)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!StoreGatewayJson.IsSafeId(invoiceId))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        using var request = StoreGatewayHttp.JsonPost(
            connection.BaseUrl + "/order/" + Uri.EscapeDataString(invoiceId),
            new { apiOperation = "REVERSE" },
            msg => msg.Headers.TryAddWithoutValidation("Authorization", connection.Authorization));
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => ReadCanceled(root, invoiceId, operation), ct);
    }

    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Counted(ProviderCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var stamped = call.By(ProviderNames.Noon);
        return (msg, ct) => _http.SendAsync(stamped, msg, ct);
    }

    private MoyasarResult<MoyasarInvoice> ReadCreated(JsonElement root, MoyasarInvoiceDraft draft, string operation)
    {
        var checkedRoot = CheckResult(root, operation);
        if (!checkedRoot.Ok) return MoyasarResult<MoyasarInvoice>.Fail(checkedRoot.Failure!);
        var result = StoreGatewayJson.Obj(root, "result");
        var order = result is { } r ? StoreGatewayJson.Obj(r, "order") : null;
        var checkout = result is { } r2 ? StoreGatewayJson.Obj(r2, "checkoutData") : null;
        var url = checkout is { } c ? StoreGatewayJson.Text(c, "postUrl") : null;
        var id = order is { } o ? StoreGatewayJson.IdText(o, "id") : null;
        if (order is null || checkout is null || id is null || !StoreGatewayJson.IsSafeId(id)
            || url is null || !StoreGatewayJson.IsAbsoluteWeb(url))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "order/checkoutData");

        var amount = StoreGatewayJson.TryProperty(order.Value, "amount", out var amountElement)
                     && StoreGatewayJson.MinorFromMajor(amountElement) is { } minor
            ? minor
            : draft.Amount;
        var currency = StoreGatewayJson.Text(order.Value, "currency") ?? MoyasarClient.Currency;
        var status = Normalize(StoreGatewayJson.Text(order.Value, "status"));
        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, status, amount, currency.ToUpperInvariant(), url, NoMetadata()));
    }

    private MoyasarResult<MoyasarInvoice> ReadFetched(JsonElement root, string fallbackId, string operation)
    {
        var checkedRoot = CheckResult(root, operation);
        if (!checkedRoot.Ok) return MoyasarResult<MoyasarInvoice>.Fail(checkedRoot.Failure!);
        var result = StoreGatewayJson.Obj(root, "result");
        var order = result is { } r ? StoreGatewayJson.Obj(r, "order") : null;
        if (order is null)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "result.order");

        var id = StoreGatewayJson.IdText(order.Value, "id") ?? fallbackId;
        var status = StoreGatewayJson.Text(order.Value, "status");
        var currency = StoreGatewayJson.Text(order.Value, "currency");
        if (id is null || !StoreGatewayJson.IsSafeId(id) || status is null || currency is null
            || !StoreGatewayJson.TryProperty(order.Value, "amount", out var amountElement)
            || StoreGatewayJson.MinorFromMajor(amountElement) is not { } amount)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "order");

        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, Normalize(status), amount, currency.ToUpperInvariant(), null, NoMetadata()));
    }

    private MoyasarResult<MoyasarInvoice> ReadCanceled(JsonElement root, string fallbackId, string operation)
    {
        var checkedRoot = CheckResult(root, operation);
        if (!checkedRoot.Ok) return MoyasarResult<MoyasarInvoice>.Fail(checkedRoot.Failure!);
        var result = StoreGatewayJson.Obj(root, "result");
        var order = result is { } r ? StoreGatewayJson.Obj(r, "order") : null;
        var id = order is { } o ? StoreGatewayJson.IdText(o, "id") ?? fallbackId : fallbackId;
        if (!StoreGatewayJson.IsSafeId(id))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "result.order.id");
        var amount = order is { } found
                     && StoreGatewayJson.TryProperty(found, "amount", out var amountElement)
                     && StoreGatewayJson.MinorFromMajor(amountElement) is { } minor
            ? minor
            : 0L;
        var currency = order is { } present
            ? StoreGatewayJson.Text(present, "currency") ?? MoyasarClient.Currency
            : MoyasarClient.Currency;
        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, MoyasarClient.CanceledStatus, amount, currency.ToUpperInvariant(), null, NoMetadata()));
    }

    private MoyasarResult<JsonElement> CheckResult(JsonElement root, string operation)
    {
        if (!StoreGatewayJson.TryProperty(root, "resultCode", out var value)
            || !StoreGatewayJson.TryLong(value, out var code))
            return StoreGatewayFails.Unreadable<JsonElement>(_log, operation, "resultCode");
        if (code != 0)
            return StoreGatewayFails.Fail<JsonElement>(_log, operation, MoyasarFailures.Refused, null);
        return MoyasarResult<JsonElement>.Success(root);
    }

    private static Connection? Connect(StoreGatewayCredentials credentials)
    {
        var businessId = credentials.Value("business_id");
        var appId = credentials.Value("app_id");
        var authKey = credentials.Value("auth_key");
        if (businessId is null || appId is null || authKey is null) return null;

        var test = string.Equals(credentials.Value("environment"), "test", StringComparison.OrdinalIgnoreCase);
        var prefix = test ? "Key_Test" : "Key_Live";
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{businessId}.{appId}:{authKey}"));
        return new Connection(test ? TestBaseUrl : LiveBaseUrl, $"{prefix} {encoded}");
    }

    private static string ReferenceOf(MoyasarInvoiceDraft draft)
    {
        var first = StoreGatewayJson.FirstNonEmpty(draft.Metadata);
        return first is not null && first.Length <= 50 && StoreGatewayJson.IsSafeId(first)
            ? first
            : StoreGatewayJson.NewReference();
    }

    private static string Normalize(string? status)
    {
        var value = status?.Trim().ToUpperInvariant();
        return value switch
        {
            "CAPTURED" or "PAYMENT_COMPLETE" => MoyasarClient.PaidStatus,
            "CANCELLED" or "REVERSED" or "FAILED" or "REJECTED" or "LOCKED" => MoyasarClient.CanceledStatus,
            "EXPIRED" => MoyasarClient.ExpiredStatus,
            "REFUNDED" => "refunded",
            _ => MoyasarClient.OpenStatus
        };
    }

    private static IReadOnlyDictionary<string, string> NoMetadata()
        => new Dictionary<string, string>(StringComparer.Ordinal);

    private sealed record Connection(string BaseUrl, string Authorization);
}
