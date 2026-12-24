using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Logging;

namespace ACommerce.Kit.Payments;

public sealed class PayFortClient : IStoreGateway
{
    private const string LiveBaseUrl = "https://paymentservices.payfort.com/FortAPI/paymentApi";
    private const string SandboxBaseUrl = "https://sbpaymentservices.payfort.com/FortAPI/paymentApi";

    private readonly ProviderHttp<PayFortClient> _http;
    private readonly ILogger<PayFortClient> _log;

    public PayFortClient(ProviderHttp<PayFortClient> http, ILogger<PayFortClient> log)
    {
        _http = http;
        _log = log;
    }

    public string Engine => ProviderNames.PayFort;
    public bool EchoesMetadata => false;

    public async Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default)
    {
        const string operation = "generate payment link";
        if (Connect(credentials) is not { } connection)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!MoyasarClient.IsSendable(draft))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        var reference = StoreGatewayJson.NewReference();
        var fields = SignedFields(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["service_command"] = "PAYMENT_LINK",
            ["access_code"] = connection.AccessCode,
            ["merchant_identifier"] = connection.MerchantIdentifier,
            ["merchant_reference"] = reference,
            ["amount"] = draft.Amount.ToString(CultureInfo.InvariantCulture),
            ["currency"] = MoyasarClient.Currency,
            ["language"] = "ar",
            ["customer_email"] = "buyer@example.com",
            ["request_expiry_date"] = Expiry(draft.ExpiresAt ?? DateTimeOffset.UtcNow.AddHours(24)),
            ["notification_type"] = "NONE",
            ["link_command"] = "PURCHASE",
            ["order_description"] = StoreGatewayJson.Clip(draft.Description, 150),
            ["return_url"] = draft.SuccessUrl
        }, connection.RequestPhrase);

        using var request = StoreGatewayHttp.JsonPost(connection.BaseUrl, fields);
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => ReadCreated(root, reference, draft, connection.ResponsePhrase, operation), ct);
    }

    public async Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
    {
        const string operation = "check payment link";
        if (Connect(credentials) is not { } connection)
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.NotConfigured, null);
        if (!StoreGatewayJson.IsSafeId(invoiceId))
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Invalid, null);

        var fields = SignedFields(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["query_command"] = "CHECK_PAYMENT_LINK_STATUS",
            ["access_code"] = connection.AccessCode,
            ["merchant_identifier"] = connection.MerchantIdentifier,
            ["merchant_reference"] = invoiceId
        }, connection.RequestPhrase);

        using var request = StoreGatewayHttp.JsonPost(connection.BaseUrl, fields);
        return await StoreGatewayHttp.SendAsync(Counted(call), request, _log, operation,
            root => ReadFetched(root, invoiceId, connection.ResponsePhrase, operation), ct);
    }

    public Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
        => Task.FromResult(StoreGatewayFails.Fail<MoyasarInvoice>(
            _log, "cancel payment link", MoyasarFailures.Refused, null));

    private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Counted(ProviderCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var stamped = call.By(ProviderNames.PayFort);
        return (msg, ct) => _http.SendAsync(stamped, msg, ct);
    }

    private MoyasarResult<MoyasarInvoice> ReadCreated(
        JsonElement root, string reference, MoyasarInvoiceDraft draft, string responsePhrase, string operation)
    {
        if (root.ValueKind != JsonValueKind.Object || !ResponseSigned(root, responsePhrase))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "signature");

        var code = StoreGatewayJson.Text(root, "response_code");
        var status = StoreGatewayJson.Text(root, "status");
        if (code is null || status is null)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "response_code");
        if (code != "46000" || status != "20")
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Refused, null);

        var link = StoreGatewayJson.Text(root, "payment_link");
        var linkId = StoreGatewayJson.IdText(root, "payment_link_id");
        var echoed = StoreGatewayJson.Text(root, "merchant_reference") ?? reference;
        if (link is null || !StoreGatewayJson.IsAbsoluteWeb(link) || linkId is null || !StoreGatewayJson.IsSafeId(echoed))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "payment_link");

        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(echoed, MoyasarClient.OpenStatus, draft.Amount, MoyasarClient.Currency, link, NoMetadata()));
    }

    private MoyasarResult<MoyasarInvoice> ReadFetched(
        JsonElement root, string fallbackId, string responsePhrase, string operation)
    {
        if (root.ValueKind != JsonValueKind.Object || !ResponseSigned(root, responsePhrase))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "signature");

        var code = StoreGatewayJson.Text(root, "response_code");
        if (code is not null && code != "20000")
            return StoreGatewayFails.Fail<MoyasarInvoice>(_log, operation, MoyasarFailures.Refused, null);

        var linkStatus = StoreGatewayJson.Text(root, "payment_link_status");
        var currency = StoreGatewayJson.Text(root, "currency");
        if (linkStatus is null || currency is null
            || !StoreGatewayJson.TryProperty(root, "amount", out var amountElement)
            || StoreGatewayJson.MinorFromInteger(amountElement) is not { } amount)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "payment_link_status");
        if (amount < 0)
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "amount");

        var id = StoreGatewayJson.Text(root, "merchant_reference") ?? fallbackId;
        if (!StoreGatewayJson.IsSafeId(id))
            return StoreGatewayFails.Unreadable<MoyasarInvoice>(_log, operation, "merchant_reference");

        return MoyasarResult<MoyasarInvoice>.Success(
            new MoyasarInvoice(id, Normalize(linkStatus), amount, currency.ToUpperInvariant(), null, NoMetadata()));
    }

    private static Dictionary<string, string> SignedFields(Dictionary<string, string> fields, string phrase)
    {
        fields["signature"] = Sign(fields, phrase);
        return fields;
    }

    private static string Sign(IEnumerable<KeyValuePair<string, string>> fields, string phrase)
    {
        var payload = string.Concat(fields
            .Where(p => !string.Equals(p.Key, "signature", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={p.Value}"));
        return Hex(phrase + payload + phrase);
    }

    private static bool ResponseSigned(JsonElement root, string phrase)
    {
        var signature = StoreGatewayJson.Text(root, "signature");
        if (signature is null) return false;
        var fields = new List<KeyValuePair<string, string>>();
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("signature", StringComparison.OrdinalIgnoreCase)) continue;
            var value = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? "",
                JsonValueKind.Number => property.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };
            if (value is not null) fields.Add(new(property.Name, value));
        }
        return string.Equals(Sign(fields, phrase), signature.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string Hex(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string Expiry(DateTimeOffset expiresAt)
        => expiresAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Normalize(string status)
    {
        var value = status.Trim().ToLowerInvariant();
        return value switch
        {
            "paid" => MoyasarClient.PaidStatus,
            "expired" => MoyasarClient.ExpiredStatus,
            "closed" => MoyasarClient.CanceledStatus,
            _ => MoyasarClient.OpenStatus
        };
    }

    private static Connection? Connect(StoreGatewayCredentials credentials)
    {
        var accessCode = credentials.Value("access_code");
        var merchantIdentifier = credentials.Value("merchant_identifier");
        var requestPhrase = credentials.Value("sha_request_phrase");
        var responsePhrase = credentials.Value("sha_response_phrase");
        if (accessCode is null || merchantIdentifier is null || requestPhrase is null || responsePhrase is null)
            return null;
        var sandbox = string.Equals(credentials.Value("environment"), "sandbox", StringComparison.OrdinalIgnoreCase);
        return new Connection(
            sandbox ? SandboxBaseUrl : LiveBaseUrl, accessCode, merchantIdentifier, requestPhrase, responsePhrase);
    }

    private static IReadOnlyDictionary<string, string> NoMetadata()
        => new Dictionary<string, string>(StringComparer.Ordinal);

    private sealed record Connection(
        string BaseUrl, string AccessCode, string MerchantIdentifier, string RequestPhrase, string ResponsePhrase);
}
