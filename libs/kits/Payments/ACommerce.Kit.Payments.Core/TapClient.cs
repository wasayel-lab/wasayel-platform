using System.Net.Http.Headers;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Logging;

namespace ACommerce.Kit.Payments;

public sealed class TapClient : IStoreGateway
{
    private const string BaseUrl = "https://api.tap.company/v2";

    private readonly ProviderHttp<TapClient> _http;
    private readonly ILogger<TapClient> _log;

    public TapClient(ProviderHttp<TapClient> http, ILogger<TapClient> log)
    {
        _http = http;
        _log = log;
    }

    public string Engine => ProviderNames.Tap;
    public bool EchoesMetadata => false;

    public async Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default)
    {
        const string operation = "create charge";
        var secretKey = credentials.Value("secret_key");
        if (secretKey is null)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!MoyasarClient.IsSendable(draft))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        var reference = StoreGatewayJson.NewReference();
        var payload = new
        {
            amount = StoreGatewayJson.Major(draft.Amount),
            currency = MoyasarClient.Currency,
            customer = new
            {
                first_name = "Customer",
                email = "buyer@example.com"
            },
            source = new { id = "src_all" },
            redirect = new { url = draft.SuccessUrl },
            description = StoreGatewayJson.Clip(draft.Description, 250),
            reference = new
            {
                transaction = reference,
                order = reference
            },
            metadata = draft.Metadata
        };

        using var request = StoreGatewayHttp.JsonPost(BaseUrl + "/charges", payload,
            msg => msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secretKey));
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => Read(root, requireUrl: true, operation), ct);
    }

    public async Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
    {
        const string operation = "retrieve charge";
        var secretKey = credentials.Value("secret_key");
        if (secretKey is null)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!StoreGatewayJson.IsSafeId(invoiceId))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        using var request = StoreGatewayHttp.Get(
            BaseUrl + "/charges/" + Uri.EscapeDataString(invoiceId),
            msg => msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secretKey));
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => Read(root, requireUrl: false, operation), ct);
    }

    public Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
        => Task.FromResult(StoreGatewayFails.Fail<MoyasarInvoice>(
            _log, "cancel charge", MoyasarFailures.Refused, null));

    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Counted(ProviderCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var stamped = call.By(ProviderNames.Tap);
        return (msg, ct) => _http.SendAsync(stamped, msg, ct);
    }

    private MoyasarResult<MoyasarInvoice> Read(JsonElement root, bool requireUrl, string operation)
    {
        var id = StoreGatewayJson.Text(root, "id");
        var status = StoreGatewayJson.Text(root, "status");
        var currency = StoreGatewayJson.Text(root, "currency");
        if (id is null || !StoreGatewayJson.IsSafeId(id) || status is null || currency is null
            || !StoreGatewayJson.TryProperty(root, "amount", out var amountElement)
            || StoreGatewayJson.MinorFromMajor(amountElement) is not { } amount
            || amount < 0)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "charge");

        var url = RootUrl(root);
        if (requireUrl && (url is null || !StoreGatewayJson.IsAbsoluteWeb(url)))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "transaction.url");

        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, Normalize(status), amount, currency.ToUpperInvariant(), url,
                StoreGatewayJson.Metadata(root)));
    }

    private static string? RootUrl(JsonElement root)
    {
        var transaction = StoreGatewayJson.Obj(root, "transaction");
        var url = transaction is { } t ? StoreGatewayJson.Text(t, "url") : null;
        return url is not null && StoreGatewayJson.IsAbsoluteWeb(url) ? url : null;
    }

    private static string Normalize(string status)
    {
        var value = status.Trim().ToUpperInvariant();
        return value switch
        {
            "CAPTURED" => MoyasarClient.PaidStatus,
            "CANCELLED" or "ABANDONED" => MoyasarClient.CanceledStatus,
            "EXPIRED" or "TIMEDOUT" => MoyasarClient.ExpiredStatus,
            "VOID" => "voided",
            "REFUNDED" => "refunded",
            _ => MoyasarClient.OpenStatus
        };
    }
}
