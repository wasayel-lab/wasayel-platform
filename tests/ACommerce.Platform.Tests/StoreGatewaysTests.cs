using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ACommerce.Kit.Payments;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Providers;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Providers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;
using static ACommerce.Platform.Tests.TenantGatewayEndpointsTests;

namespace ACommerce.Platform.Tests;

public class StoreGatewaysTests(ITestOutputHelper output)
{
    private static readonly Guid DealId = Guid.Parse("11111111-2222-4333-8444-555555555555");
    private static readonly ProviderCall CreateCall = ProviderCall.ForChannel(OutboundUnits.PaymentGatewayInvoiceCreate, Slug, "create-1");
    private static readonly ProviderCall FetchCall = ProviderCall.ForChannel(OutboundUnits.PaymentGatewayInvoiceFetch, Slug, "fetch-1");
    private static readonly ProviderCall CancelCall = ProviderCall.ForChannel(OutboundUnits.PaymentGatewayInvoiceCancel, Slug, "cancel-1");

    private static L Arabic => new(new HttpContextAccessor());

    private static MoyasarInvoiceDraft Draft()
        => new(15000, "مَتجَر — طَلَبُ سَلَّة", "https://store.example/pay/return?deal=1",
            "https://store.example/pay/return?deal=1",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["deal_1"] = DealId.ToString("N") });

    private static StoreGatewayCredentials Creds(params (string Key, string Value)[] pairs)
        => new(pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));

    private static string BasicOf(string key) => Convert.ToBase64String(Encoding.UTF8.GetBytes(key + ":"));

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static Dictionary<string, string> Form(string body)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            fields[Uri.UnescapeDataString(pair[0].Replace('+', ' '))] = pair.Length == 2
                ? Uri.UnescapeDataString(pair[1].Replace('+', ' '))
                : "";
        }
        return fields;
    }

    private static Dictionary<string, string> JsonTextFields(string body)
    {
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.ValueKind switch
            {
                JsonValueKind.String => p.Value.GetString() ?? "",
                _ => p.Value.GetRawText()
            }, StringComparer.Ordinal);
    }

    private static string PayFortSign(IEnumerable<KeyValuePair<string, string>> fields, string phrase)
    {
        var payload = string.Concat(fields
            .Where(p => !string.Equals(p.Key, "signature", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={p.Value}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(phrase + payload + phrase))).ToLowerInvariant();
    }

    private static string PayFortResponse(Dictionary<string, string> fields, string phrase)
    {
        fields["signature"] = PayFortSign(fields, phrase);
        return Json(fields);
    }

    // ═══ Noon ═════════════════════════════════════════════════════════════════

    [Fact]
    public async Task Noon_creates_fetches_and_cancels_orders_with_key_header_and_sa_endpoints()
    {
        var handler = new MoyasarScriptedHandler()
            .Then(HttpStatusCode.OK, Json(new
            {
                resultCode = 0,
                result = new
                {
                    order = new { id = "order-123", status = "INITIATED", amount = 150.00m, currency = "SAR" },
                    checkoutData = new { postUrl = "https://checkout.noonpayments.com/abc" }
                }
            }))
            .Then(HttpStatusCode.OK, Json(new
            {
                resultCode = 0,
                result = new { order = new { id = "order-123", status = "CAPTURED", amount = 150.00m, currency = "SAR" } }
            }))
            .Then(HttpStatusCode.OK, Json(new
            {
                resultCode = 0,
                result = new { order = new { id = "order-123", status = "REVERSED", amount = 150.00m, currency = "SAR" } }
            }));
        var client = new NoonClient(new HttpClient(handler), NullLogger<NoonClient>.Instance);
        var creds = Creds(("business_id", "biz-1"), ("app_id", "app-1"), ("auth_key", "noon-secret"), ("environment", "test"));
        var expectedAuth = "Key_Test " + Convert.ToBase64String(Encoding.UTF8.GetBytes("biz-1.app-1:noon-secret"));

        var created = await client.CreateInvoiceAsync(CreateCall, creds, Draft());
        Assert.True(created.Ok, created.Failure?.Code);
        Assert.Equal(("order-123", MoyasarClient.OpenStatus, 15000L, "SAR", "https://checkout.noonpayments.com/abc"),
            (created.Value!.Id, created.Value.Status, created.Value.Amount, created.Value.Currency, created.Value.Url));
        Assert.Empty(created.Value.Metadata);

        var create = handler.Requests[0];
        Assert.Equal((HttpMethod.Post, "https://api-test.sa.noonpayments.com/payment/v1/order"),
            (create.Method, create.RequestUri!.ToString()));
        Assert.Equal(expectedAuth, create.Headers.GetValues("Authorization").Single());
        using (var body = JsonDocument.Parse(handler.Bodies[0]!))
        {
            var root = body.RootElement;
            Assert.Equal("INITIATE", root.GetProperty("apiOperation").GetString());
            Assert.Equal(DealId.ToString("N"), root.GetProperty("order").GetProperty("reference").GetString());
            Assert.Equal(150.00m, root.GetProperty("order").GetProperty("amount").GetDecimal());
            Assert.Equal("SAR", root.GetProperty("order").GetProperty("currency").GetString());
            Assert.True(root.GetProperty("order").GetProperty("name").GetString()!.Length <= 50);
            Assert.Equal("pay", root.GetProperty("order").GetProperty("category").GetString());
            Assert.Equal("web", root.GetProperty("order").GetProperty("channel").GetString());
            Assert.Equal("https://store.example/pay/return?deal=1", root.GetProperty("configuration").GetProperty("returnUrl").GetString());
            Assert.Equal("ar", root.GetProperty("configuration").GetProperty("locale").GetString());
            Assert.Equal("SALE", root.GetProperty("configuration").GetProperty("paymentAction").GetString());
        }

        var fetched = await client.FetchInvoiceAsync(FetchCall, creds, "order-123");
        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal((MoyasarClient.PaidStatus, 15000L, "SAR"),
            (fetched.Value!.Status, fetched.Value.Amount, fetched.Value.Currency));
        var fetch = handler.Requests[1];
        Assert.Equal((HttpMethod.Get, "https://api-test.sa.noonpayments.com/payment/v1/order/order-123"),
            (fetch.Method, fetch.RequestUri!.ToString()));
        Assert.Equal(expectedAuth, fetch.Headers.GetValues("Authorization").Single());

        var canceled = await client.CancelInvoiceAsync(CancelCall, creds, "order-123");
        Assert.True(canceled.Ok, canceled.Failure?.Code);
        Assert.Equal(MoyasarClient.CanceledStatus, canceled.Value!.Status);
        var cancel = handler.Requests[2];
        Assert.Equal((HttpMethod.Post, "https://api-test.sa.noonpayments.com/payment/v1/order/order-123"),
            (cancel.Method, cancel.RequestUri!.ToString()));
        Assert.Equal(expectedAuth, cancel.Headers.GetValues("Authorization").Single());
        using (var body = JsonDocument.Parse(handler.Bodies[2]!))
            Assert.Equal("REVERSE", body.RootElement.GetProperty("apiOperation").GetString());
    }

    [Fact]
    public async Task Noon_defaults_to_live_region_and_live_key_prefix()
    {
        var handler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, Json(new
        {
            resultCode = 0,
            result = new
            {
                order = new { id = "order-live", status = "INITIATED", amount = 150.00m, currency = "SAR" },
                checkoutData = new { postUrl = "https://checkout.noonpayments.com/live" }
            }
        }));
        var client = new NoonClient(new HttpClient(handler), NullLogger<NoonClient>.Instance);
        var creds = Creds(("business_id", "biz-1"), ("app_id", "app-1"), ("auth_key", "noon-secret"));

        var created = await client.CreateInvoiceAsync(CreateCall, creds, Draft());

        Assert.True(created.Ok, created.Failure?.Code);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.sa.noonpayments.com/payment/v1/order", request.RequestUri!.ToString());
        Assert.Equal("Key_Live " + Convert.ToBase64String(Encoding.UTF8.GetBytes("biz-1.app-1:noon-secret")),
            request.Headers.GetValues("Authorization").Single());
    }

    [Theory]
    [InlineData("CAPTURED", MoyasarClient.PaidStatus)]
    [InlineData("PAYMENT_COMPLETE", MoyasarClient.PaidStatus)]
    [InlineData("CANCELLED", MoyasarClient.CanceledStatus)]
    [InlineData("REVERSED", MoyasarClient.CanceledStatus)]
    [InlineData("FAILED", MoyasarClient.CanceledStatus)]
    [InlineData("REJECTED", MoyasarClient.CanceledStatus)]
    [InlineData("LOCKED", MoyasarClient.CanceledStatus)]
    [InlineData("EXPIRED", MoyasarClient.ExpiredStatus)]
    [InlineData("REFUNDED", "refunded")]
    [InlineData("INITIATED", MoyasarClient.OpenStatus)]
    public async Task Noon_fetch_normalizes_order_statuses(string noonStatus, string expected)
    {
        var handler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, Json(new
        {
            resultCode = 0,
            result = new { order = new { id = "order-123", status = noonStatus, amount = 150.00m, currency = "SAR" } }
        }));
        var client = new NoonClient(new HttpClient(handler), NullLogger<NoonClient>.Instance);

        var fetched = await client.FetchInvoiceAsync(FetchCall, NoonCreds(), "order-123");

        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal(expected, fetched.Value!.Status);
    }

    [Fact]
    public async Task Noon_refuses_a_non_zero_result_code_and_unreadable_shapes()
    {
        var refusedHandler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK,
            """{"resultCode":1001,"resultMessage":"Invalid credentials"}""");
        var refused = await new NoonClient(new HttpClient(refusedHandler), NullLogger<NoonClient>.Instance)
            .FetchInvoiceAsync(FetchCall, NoonCreds(), "order-123");
        Assert.Equal(MoyasarFailures.Refused, refused.Failure!.Code);

        var unreadableHandler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, """{"resultCode":0,"result":{}}""");
        var unreadable = await new NoonClient(new HttpClient(unreadableHandler), NullLogger<NoonClient>.Instance)
            .FetchInvoiceAsync(FetchCall, NoonCreds(), "order-123");
        Assert.Equal(MoyasarFailures.Unreadable, unreadable.Failure!.Code);
    }

    private static StoreGatewayCredentials NoonCreds()
        => Creds(("business_id", "biz-1"), ("app_id", "app-1"), ("auth_key", "noon-secret"));

    // ═══ PayFort / Amazon Payment Services ═════════════════════════════════════

    private static StoreGatewayCredentials PayFortCreds(string environment = "sandbox")
        => Creds(("access_code", "access-1"), ("merchant_identifier", "merch-1"),
            ("sha_request_phrase", "req-phrase-1"), ("sha_response_phrase", "resp-phrase-1"),
            ("environment", environment));

    [Fact]
    public async Task PayFort_signs_payment_link_create_and_fetch_and_validates_response_signature()
    {
        const string requestPhrase = "req-phrase-1";
        const string responsePhrase = "resp-phrase-1";
        const string referenceId = "Wref123456";
        var createdBody = PayFortResponse(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payment_link"] = "https://pay.payfort.com/abc",
            ["payment_link_id"] = "987654",
            ["response_code"] = "46000",
            ["status"] = "20"
        }, responsePhrase);
        var fetchedBody = PayFortResponse(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payment_link_status"] = "Paid",
            ["merchant_reference"] = referenceId,
            ["payment_link_id"] = "987654",
            ["amount"] = "15000",
            ["currency"] = "SAR",
            ["response_code"] = "20000",
            ["status"] = "20"
        }, responsePhrase);
        var handler = new MoyasarScriptedHandler()
            .Then(HttpStatusCode.OK, createdBody)
            .Then(HttpStatusCode.OK, fetchedBody);
        var client = new PayFortClient(new HttpClient(handler), NullLogger<PayFortClient>.Instance);

        var created = await client.CreateInvoiceAsync(CreateCall, PayFortCreds(), Draft());
        Assert.True(created.Ok, created.Failure?.Code);
        Assert.Equal(MoyasarClient.OpenStatus, created.Value!.Status);
        Assert.Equal("https://pay.payfort.com/abc", created.Value.Url);
        Assert.Equal(15000L, created.Value.Amount);
        Assert.Empty(created.Value.Metadata);

        var create = handler.Requests[0];
        Assert.Equal((HttpMethod.Post, "https://sbpaymentservices.payfort.com/FortAPI/paymentApi"),
            (create.Method, create.RequestUri!.ToString()));
        var createFields = JsonTextFields(handler.Bodies[0]!);
        Assert.Equal(PayFortSign(createFields, requestPhrase), createFields["signature"]);
        Assert.Equal("PAYMENT_LINK", createFields["service_command"]);
        Assert.Equal("access-1", createFields["access_code"]);
        Assert.Equal("merch-1", createFields["merchant_identifier"]);
        Assert.Equal("15000", createFields["amount"]);
        Assert.Equal("SAR", createFields["currency"]);
        Assert.Equal("ar", createFields["language"]);
        Assert.Equal("NONE", createFields["notification_type"]);
        Assert.Equal("PURCHASE", createFields["link_command"]);
        Assert.Equal("https://store.example/pay/return?deal=1", createFields["return_url"]);
        Assert.False(string.IsNullOrWhiteSpace(createFields["customer_email"]));
        Assert.True(DateTimeOffset.TryParse(createFields["request_expiry_date"], out _));
        Assert.Equal(createFields["merchant_reference"], created.Value.Id);

        var fetched = await client.FetchInvoiceAsync(FetchCall, PayFortCreds(), referenceId);
        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal((MoyasarClient.PaidStatus, 15000L, "SAR"),
            (fetched.Value!.Status, fetched.Value.Amount, fetched.Value.Currency));
        var fetchFields = JsonTextFields(handler.Bodies[1]!);
        Assert.Equal(PayFortSign(fetchFields, requestPhrase), fetchFields["signature"]);
        Assert.Equal("CHECK_PAYMENT_LINK_STATUS", fetchFields["query_command"]);
        Assert.Equal(referenceId, fetchFields["merchant_reference"]);
    }

    [Theory]
    [InlineData("Open", MoyasarClient.OpenStatus)]
    [InlineData("Paid", MoyasarClient.PaidStatus)]
    [InlineData("Expired", MoyasarClient.ExpiredStatus)]
    [InlineData("Closed", MoyasarClient.CanceledStatus)]
    public async Task PayFort_fetch_normalizes_payment_link_status(string linkStatus, string expected)
    {
        var body = PayFortResponse(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payment_link_status"] = linkStatus,
            ["merchant_reference"] = "Wref123456",
            ["payment_link_id"] = "987654",
            ["amount"] = "15000",
            ["currency"] = "SAR",
            ["response_code"] = "20000",
            ["status"] = "20"
        }, "resp-phrase-1");
        var handler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, body);
        var client = new PayFortClient(new HttpClient(handler), NullLogger<PayFortClient>.Instance);

        var fetched = await client.FetchInvoiceAsync(FetchCall, PayFortCreds(), "Wref123456");

        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal(expected, fetched.Value!.Status);
    }

    [Fact]
    public async Task PayFort_rejects_a_tampered_response_and_defaults_to_live_endpoint()
    {
        var tampered = PayFortResponse(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["payment_link"] = "https://pay.payfort.com/abc",
            ["payment_link_id"] = "987654",
            ["response_code"] = "46000",
            ["status"] = "20"
        }, "resp-phrase-1");
        tampered = tampered.Replace("https://pay.payfort.com/abc", "https://pay.payfort.com/evil", StringComparison.Ordinal);
        var tamperedHandler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, tampered);
        var rejected = await new PayFortClient(new HttpClient(tamperedHandler), NullLogger<PayFortClient>.Instance)
            .CreateInvoiceAsync(CreateCall, PayFortCreds(), Draft());
        Assert.Equal(MoyasarFailures.Unreadable, rejected.Failure!.Code);

        var liveHandler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK,
            PayFortResponse(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["payment_link"] = "https://pay.payfort.com/live",
                ["payment_link_id"] = "111222",
                ["response_code"] = "46000",
                ["status"] = "20"
            }, "resp-phrase-1"));
        var live = await new PayFortClient(new HttpClient(liveHandler), NullLogger<PayFortClient>.Instance)
            .CreateInvoiceAsync(CreateCall, PayFortCreds(environment: "live"), Draft());
        Assert.True(live.Ok, live.Failure?.Code);
        Assert.Equal("https://paymentservices.payfort.com/FortAPI/paymentApi",
            Assert.Single(liveHandler.Requests).RequestUri!.ToString());
    }

    [Fact]
    public async Task PayFort_cancel_is_refused_without_a_request()
    {
        var handler = new MoyasarScriptedHandler();
        var client = new PayFortClient(new HttpClient(handler), NullLogger<PayFortClient>.Instance);

        var canceled = await client.CancelInvoiceAsync(CancelCall, PayFortCreds(), "Wref123456");

        Assert.Equal(MoyasarFailures.Refused, canceled.Failure!.Code);
        Assert.Empty(handler.Requests);
    }

    // ═══ Stripe ════════════════════════════════════════════════════════════════

    private const string StripeKey = "sk_test_5cD409HqwpoOIDjqOPJPd";
    private static StoreGatewayCredentials StripeCreds() => Creds(("secret_key", StripeKey));

    private static string StripeSession(string status, string paymentStatus, string? url, string currency = "sar",
        long amount = 15000, IReadOnlyDictionary<string, string>? metadata = null)
        => JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = "cs_test_123",
            ["object"] = "checkout.session",
            ["status"] = status,
            ["payment_status"] = paymentStatus,
            ["url"] = url,
            ["amount_total"] = amount,
            ["currency"] = currency,
            ["metadata"] = metadata ?? new Dictionary<string, string> { ["deal_1"] = DealId.ToString("N") }
        });

    [Fact]
    public async Task Stripe_creates_retrieves_and_expires_checkout_sessions_with_form_encoding_and_basic_auth()
    {
        var handler = new MoyasarScriptedHandler()
            .Then(HttpStatusCode.OK, StripeSession("open", "unpaid", "https://checkout.stripe.com/c/pay/cs_test_123"))
            .Then(HttpStatusCode.OK, StripeSession("complete", "paid", null))
            .Then(HttpStatusCode.OK, StripeSession("expired", "unpaid", null));
        var client = new StripeClient(new HttpClient(handler), NullLogger<StripeClient>.Instance);
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var created = await client.CreateInvoiceAsync(CreateCall, StripeCreds(), Draft());
        Assert.True(created.Ok, created.Failure?.Code);
        Assert.Equal(("cs_test_123", MoyasarClient.OpenStatus, 15000L, "SAR", "https://checkout.stripe.com/c/pay/cs_test_123"),
            (created.Value!.Id, created.Value.Status, created.Value.Amount, created.Value.Currency, created.Value.Url));
        Assert.Equal(DealId.ToString("N"), created.Value.Metadata["deal_1"]);

        var create = handler.Requests[0];
        Assert.Equal((HttpMethod.Post, "https://api.stripe.com/v1/checkout/sessions"),
            (create.Method, create.RequestUri!.ToString()));
        Assert.Equal(("Basic", BasicOf(StripeKey)),
            (create.Headers.Authorization!.Scheme, create.Headers.Authorization.Parameter));
        var form = Form(handler.Bodies[0]!);
        Assert.Equal("payment", form["mode"]);
        Assert.Equal("sar", form["line_items[0][price_data][currency]"]);
        Assert.Equal("15000", form["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("1", form["line_items[0][quantity]"]);
        Assert.Equal("https://store.example/pay/return?deal=1", form["success_url"]);
        Assert.Equal("https://store.example/pay/return?deal=1", form["cancel_url"]);
        Assert.Equal(DealId.ToString("N"), form["metadata[deal_1]"]);
        Assert.Equal("ar", form["locale"]);
        var expiresAt = long.Parse(form["expires_at"], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(expiresAt, before + 31 * 60, before + 24 * 60 * 60);

        var fetched = await client.FetchInvoiceAsync(FetchCall, StripeCreds(), "cs_test_123");
        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal(MoyasarClient.PaidStatus, fetched.Value!.Status);
        Assert.Equal(15000L, fetched.Value.Amount);
        var fetch = handler.Requests[1];
        Assert.Equal((HttpMethod.Get, "https://api.stripe.com/v1/checkout/sessions/cs_test_123"),
            (fetch.Method, fetch.RequestUri!.ToString()));
        Assert.Equal(("Basic", BasicOf(StripeKey)),
            (fetch.Headers.Authorization!.Scheme, fetch.Headers.Authorization.Parameter));

        var canceled = await client.CancelInvoiceAsync(CancelCall, StripeCreds(), "cs_test_123");
        Assert.True(canceled.Ok, canceled.Failure?.Code);
        Assert.Equal((MoyasarClient.CanceledStatus, 15000L, "SAR"),
            (canceled.Value!.Status, canceled.Value.Amount, canceled.Value.Currency));
        var expire = handler.Requests[2];
        Assert.Equal((HttpMethod.Post, "https://api.stripe.com/v1/checkout/sessions/cs_test_123/expire"),
            (expire.Method, expire.RequestUri!.ToString()));
        Assert.Equal(("Basic", BasicOf(StripeKey)),
            (expire.Headers.Authorization!.Scheme, expire.Headers.Authorization.Parameter));
    }

    [Fact]
    public async Task Stripe_refuses_expire_when_the_session_is_not_expired_and_fails_closed_without_key_or_safe_id()
    {
        var open = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, StripeSession("open", "unpaid", null));
        var refused = await new StripeClient(new HttpClient(open), NullLogger<StripeClient>.Instance)
            .CancelInvoiceAsync(CancelCall, StripeCreds(), "cs_test_123");
        Assert.Equal(MoyasarFailures.Refused, refused.Failure!.Code);
        Assert.Single(open.Requests);

        var silent = new MoyasarScriptedHandler();
        var client = new StripeClient(new HttpClient(silent), NullLogger<StripeClient>.Instance);
        Assert.Equal(MoyasarFailures.NotConfigured,
            (await client.CreateInvoiceAsync(CreateCall, Creds(("secret_key", "  ")), Draft())).Failure!.Code);
        Assert.Equal(MoyasarFailures.Invalid,
            (await client.FetchInvoiceAsync(FetchCall, StripeCreds(), "../sessions")).Failure!.Code);
        Assert.Empty(silent.Requests);
    }

    // ═══ Tap ═══════════════════════════════════════════════════════════════════

    private const string TapKey = "sk_test_tap_secret";
    private static StoreGatewayCredentials TapCreds() => Creds(("secret_key", TapKey));

    private static string TapCharge(string status, string? url, decimal amount = 150.00m)
        => JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = "chg_123",
            ["status"] = status,
            ["amount"] = amount,
            ["currency"] = "SAR",
            ["transaction"] = url is null ? new Dictionary<string, object?>() : new Dictionary<string, object?> { ["url"] = url },
            ["metadata"] = new Dictionary<string, string> { ["deal_1"] = DealId.ToString("N") }
        });

    [Fact]
    public async Task Tap_creates_and_retrieves_charges_with_bearer_auth_and_major_units()
    {
        var handler = new MoyasarScriptedHandler()
            .Then(HttpStatusCode.OK, TapCharge("INITIATED", "https://tap.company/checkout/chg_123"))
            .Then(HttpStatusCode.OK, TapCharge("CAPTURED", null));
        var client = new TapClient(new HttpClient(handler), NullLogger<TapClient>.Instance);

        var created = await client.CreateInvoiceAsync(CreateCall, TapCreds(), Draft());
        Assert.True(created.Ok, created.Failure?.Code);
        Assert.Equal(("chg_123", MoyasarClient.OpenStatus, 15000L, "SAR", "https://tap.company/checkout/chg_123"),
            (created.Value!.Id, created.Value.Status, created.Value.Amount, created.Value.Currency, created.Value.Url));
        Assert.Equal(DealId.ToString("N"), created.Value.Metadata["deal_1"]);

        var create = handler.Requests[0];
        Assert.Equal((HttpMethod.Post, "https://api.tap.company/v2/charges"),
            (create.Method, create.RequestUri!.ToString()));
        Assert.Equal(("Bearer", TapKey), (create.Headers.Authorization!.Scheme, create.Headers.Authorization.Parameter));
        using (var body = JsonDocument.Parse(handler.Bodies[0]!))
        {
            var root = body.RootElement;
            Assert.Equal(150.00m, root.GetProperty("amount").GetDecimal());
            Assert.Equal("SAR", root.GetProperty("currency").GetString());
            Assert.Equal("src_all", root.GetProperty("source").GetProperty("id").GetString());
            Assert.Equal("https://store.example/pay/return?deal=1", root.GetProperty("redirect").GetProperty("url").GetString());
            Assert.Equal(DealId.ToString("N"), root.GetProperty("metadata").GetProperty("deal_1").GetString());
            var reference = root.GetProperty("reference");
            Assert.False(string.IsNullOrWhiteSpace(reference.GetProperty("transaction").GetString()));
            Assert.Equal(reference.GetProperty("transaction").GetString(), reference.GetProperty("order").GetString());
        }

        var fetched = await client.FetchInvoiceAsync(FetchCall, TapCreds(), "chg_123");
        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal(MoyasarClient.PaidStatus, fetched.Value!.Status);
        Assert.Equal(15000L, fetched.Value.Amount);
        var fetch = handler.Requests[1];
        Assert.Equal((HttpMethod.Get, "https://api.tap.company/v2/charges/chg_123"),
            (fetch.Method, fetch.RequestUri!.ToString()));
        Assert.Equal(("Bearer", TapKey), (fetch.Headers.Authorization!.Scheme, fetch.Headers.Authorization.Parameter));
    }

    [Theory]
    [InlineData("CAPTURED", MoyasarClient.PaidStatus)]
    [InlineData("CANCELLED", MoyasarClient.CanceledStatus)]
    [InlineData("ABANDONED", MoyasarClient.CanceledStatus)]
    [InlineData("EXPIRED", MoyasarClient.ExpiredStatus)]
    [InlineData("TIMEDOUT", MoyasarClient.ExpiredStatus)]
    [InlineData("VOID", "voided")]
    [InlineData("REFUNDED", "refunded")]
    [InlineData("INITIATED", MoyasarClient.OpenStatus)]
    public async Task Tap_fetch_normalizes_charge_statuses(string tapStatus, string expected)
    {
        var handler = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, TapCharge(tapStatus, null));
        var client = new TapClient(new HttpClient(handler), NullLogger<TapClient>.Instance);

        var fetched = await client.FetchInvoiceAsync(FetchCall, TapCreds(), "chg_123");

        Assert.True(fetched.Ok, fetched.Failure?.Code);
        Assert.Equal(expected, fetched.Value!.Status);
    }

    [Fact]
    public async Task Tap_create_requires_a_checkout_url_and_cancel_is_refused_without_a_request()
    {
        var noUrl = new MoyasarScriptedHandler().Then(HttpStatusCode.OK, TapCharge("INITIATED", null));
        var refused = await new TapClient(new HttpClient(noUrl), NullLogger<TapClient>.Instance)
            .CreateInvoiceAsync(CreateCall, TapCreds(), Draft());
        Assert.Equal(MoyasarFailures.Unreadable, refused.Failure!.Code);

        var cancelHandler = new MoyasarScriptedHandler();
        var canceled = await new TapClient(new HttpClient(cancelHandler), NullLogger<TapClient>.Instance)
            .CancelInvoiceAsync(CancelCall, TapCreds(), "chg_123");
        Assert.Equal(MoyasarFailures.Refused, canceled.Failure!.Code);
        Assert.Empty(cancelHandler.Requests);
    }

    // ═══ المَعجَمُ المُشتَرَكُ لِلعُملاءِ الجُدُد ══════════════════════════════════

    [Fact]
    public async Task New_gateways_fail_closed_without_credentials_and_reject_unsafe_ids_without_calling()
    {
        var silent = new MoyasarScriptedHandler();
        var client = new NoonClient(new HttpClient(silent), NullLogger<NoonClient>.Instance);
        var payfort = new PayFortClient(new HttpClient(silent), NullLogger<PayFortClient>.Instance);
        var stripe = new StripeClient(new HttpClient(silent), NullLogger<StripeClient>.Instance);
        var tap = new TapClient(new HttpClient(silent), NullLogger<TapClient>.Instance);

        Assert.Equal(MoyasarFailures.NotConfigured,
            (await client.CreateInvoiceAsync(CreateCall, Creds(), Draft())).Failure!.Code);
        Assert.Equal(MoyasarFailures.NotConfigured,
            (await payfort.CreateInvoiceAsync(CreateCall, Creds(), Draft())).Failure!.Code);
        Assert.Equal(MoyasarFailures.NotConfigured,
            (await stripe.CreateInvoiceAsync(CreateCall, Creds(), Draft())).Failure!.Code);
        Assert.Equal(MoyasarFailures.NotConfigured,
            (await tap.CreateInvoiceAsync(CreateCall, Creds(), Draft())).Failure!.Code);

        Assert.Equal(MoyasarFailures.Invalid,
            (await client.FetchInvoiceAsync(FetchCall, NoonCreds(), "../order")).Failure!.Code);
        Assert.Equal(MoyasarFailures.Invalid,
            (await payfort.FetchInvoiceAsync(FetchCall, PayFortCreds(), "../ref")).Failure!.Code);
        Assert.Equal(MoyasarFailures.Invalid,
            (await stripe.FetchInvoiceAsync(FetchCall, StripeCreds(), "../session")).Failure!.Code);
        Assert.Equal(MoyasarFailures.Invalid,
            (await tap.FetchInvoiceAsync(FetchCall, TapCreds(), "../charge")).Failure!.Code);

        Assert.Empty(silent.Requests);
    }

    [Fact]
    public async Task New_gateways_share_the_429_rate_limit_mapping_and_retryable_failures()
    {
        var handler = new MoyasarScriptedHandler()
            .Then((HttpStatusCode)429, "{}").Then((HttpStatusCode)429, "{}")
            .Then((HttpStatusCode)429, "{}").Then((HttpStatusCode)429, "{}");
        Assert.Equal(MoyasarFailures.RateLimited,
            (await new NoonClient(new HttpClient(handler), NullLogger<NoonClient>.Instance)
                .FetchInvoiceAsync(FetchCall, NoonCreds(), "order-123")).Failure!.Code);
        Assert.Equal(MoyasarFailures.RateLimited,
            (await new PayFortClient(new HttpClient(handler), NullLogger<PayFortClient>.Instance)
                .FetchInvoiceAsync(FetchCall, PayFortCreds(), "Wref123456")).Failure!.Code);
        Assert.Equal(MoyasarFailures.RateLimited,
            (await new StripeClient(new HttpClient(handler), NullLogger<StripeClient>.Instance)
                .FetchInvoiceAsync(FetchCall, StripeCreds(), "cs_test_123")).Failure!.Code);
        Assert.Equal(MoyasarFailures.RateLimited,
            (await new TapClient(new HttpClient(handler), NullLogger<TapClient>.Instance)
                .FetchInvoiceAsync(FetchCall, TapCreds(), "chg_123")).Failure!.Code);
    }

    // ═══ رَبطُ مَزوِّدٍ واحِدٍ وَتَوجيهُ البَوّابَةِ ════════════════════════════════

    private static TenantProviderBinding BindingFor(ProviderVault vault, string providerSlug,
        IReadOnlyDictionary<string, string> values)
    {
        var read = ProviderBindSurface.FromForm(providerSlug,
            code => values.TryGetValue(code, out var value) ? value : null, Slug, vault);
        Assert.Null(read.RefusalCode);
        Assert.Equal(ProviderCapabilities.Payments, read.Capability);
        return new TenantProviderBinding
        {
            Id = read.Capability,
            Slug = read.Capability,
            TenantSlug = Slug,
            ProviderSlug = read.ProviderSlug,
            Status = TenantProviderBinding.StatusActive,
            Values = new Dictionary<string, StoredValue>(read.Values, StringComparer.Ordinal),
            BoundBy = "owner",
            BoundAt = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc)
        };
    }

    private static readonly IReadOnlyDictionary<string, string> NoonBindingValues =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["business_id"] = "noon-biz",
            ["app_id"] = "noon-app",
            ["auth_key"] = "noon-auth-secret",
            ["environment"] = "test"
        };

    private sealed class FakeGateway : IStoreGateway
    {
        public FakeGateway(string engine, bool echoesMetadata = false, string invoiceId = "noon-order-1")
        {
            Engine = engine;
            EchoesMetadata = echoesMetadata;
            InvoiceId = invoiceId;
        }

        public string Engine { get; }
        public bool EchoesMetadata { get; }
        public string InvoiceId { get; }
        public string FetchStatus { get; set; } = MoyasarClient.PaidStatus;
        public List<StoreGatewayCredentials> SeenCredentials { get; } = new();
        public List<MoyasarInvoiceDraft> Drafts { get; } = new();
        public List<string> Fetched { get; } = new();
        public List<string> Cancelled { get; } = new();

        public Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
            ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default)
        {
            SeenCredentials.Add(credentials);
            Drafts.Add(draft);
            return Task.FromResult(MoyasarResult<MoyasarInvoice>.Success(
                new MoyasarInvoice(InvoiceId, MoyasarClient.OpenStatus, draft.Amount, MoyasarClient.Currency,
                    "https://pay.example/" + InvoiceId, new Dictionary<string, string>())));
        }

        public Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
            ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
        {
            SeenCredentials.Add(credentials);
            Fetched.Add(invoiceId);
            return Task.FromResult(MoyasarResult<MoyasarInvoice>.Success(
                new MoyasarInvoice(invoiceId, FetchStatus, 15000, MoyasarClient.Currency, null,
                    new Dictionary<string, string>())));
        }

        public Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
            ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
        {
            SeenCredentials.Add(credentials);
            Cancelled.Add(invoiceId);
            return Task.FromResult(MoyasarResult<MoyasarInvoice>.Success(
                new MoyasarInvoice(invoiceId, MoyasarClient.CanceledStatus, 15000, MoyasarClient.Currency, null,
                    new Dictionary<string, string>())));
        }
    }

    [Fact]
    public async Task Active_payments_binding_selects_only_its_engine_and_verifies_with_local_metadata_hydration()
    {
        ProviderVault? sealedWith = null;
        var w = await PaidCart(v =>
        {
            sealedWith = v;
            return BindingFor(v, "noon_payments", NoonBindingValues);
        }, invoice: false);
        var log = new GatewayCapturingLogger();
        var noon = new FakeGateway(ProviderNames.Noon);
        var stripe = new FakeGateway(ProviderNames.Stripe, echoesMetadata: true, invoiceId: "cs_unused");
        var gateway = new GatewayPayments(w.Deals, new TenantProviderService(w.Docs.Store), sealedWith!,
            client: null, log, gateways: new IStoreGateway[] { stripe, noon });

        var opened = await gateway.OpenInvoiceAsync(Slug, new DealPayer(Buyer), w.Ids, "مَتجَرُ التَجرِبَة",
            "https://store.example/pay/return", Arabic);

        Assert.True(opened.Ok, opened.Code);
        Assert.Equal("https://pay.example/noon-order-1", opened.Url);
        Assert.Single(noon.Drafts);
        Assert.Empty(stripe.Drafts);
        Assert.Single(noon.SeenCredentials);
        Assert.Empty(stripe.SeenCredentials);
        var credentials = noon.SeenCredentials[0];
        Assert.Equal(("noon-biz", "noon-app", "noon-auth-secret", "test"),
            (credentials.Value("business_id"), credentials.Value("app_id"),
                credentials.Value("auth_key"), credentials.Value("environment")));
        Assert.Equal(GatewayPaymentProof.MetadataFor(w.Ids), noon.Drafts[0].Metadata);
        Assert.Equal(15000L, noon.Drafts[0].Amount);

        var verified = await gateway.VerifyAsync(Slug, new DealPayer(Buyer), w.Ids[0].ToString("N"), Arabic);

        Assert.True(verified.Ok, verified.Code);
        Assert.NotNull(verified.Payment);
        Assert.Equal(new[] { "noon-order-1" }, noon.Fetched);
        Assert.Empty(stripe.Fetched);
        Assert.Equal(2, verified.Payment!.DealIds.Count);
        Assert.NotEmpty(verified.Confirmed);
        output.WriteLine($"opened={opened.Url} · verified deals={verified.Payment.DealIds.Count} · confirmed={verified.Confirmed.Count}");
    }

    [Fact]
    public async Task Closer_cancels_through_the_selected_engine_only()
    {
        ProviderVault? sealedWith = null;
        var w = await PaidCart(v =>
        {
            sealedWith = v;
            return BindingFor(v, "noon_payments", NoonBindingValues);
        }, withSeller: true, invoice: true);
        var noon = new FakeGateway(ProviderNames.Noon, invoiceId: InvoiceId) { FetchStatus = MoyasarClient.OpenStatus };
        var stripe = new FakeGateway(ProviderNames.Stripe, invoiceId: InvoiceId);
        var closer = new GatewayInvoiceCloser(new TenantProviderService(w.Docs.Store), sealedWith!, client: null,
            log: new LevelCapturingCloserLogger(), gateways: new IStoreGateway[] { stripe, noon });
        var deals = new DealsService(w.Docs.Store, w.Platform, closer);
        var seller = new DealCanceller(Seller, "بائِع", IsStoreAdmin: false);

        var cancelled = await deals.CancelAsync(Slug, w.Ids[0], seller, "نَفِدَت");

        Assert.True(cancelled.Ok, cancelled.Violation?.Code);
        Assert.Equal(new[] { InvoiceId }, noon.Fetched);
        Assert.Equal(new[] { InvoiceId }, noon.Cancelled);
        Assert.Empty(stripe.Fetched);
        Assert.Empty(stripe.Cancelled);
    }

    [Fact]
    public async Task A_binding_whose_engine_is_not_registered_is_not_configured()
    {
        ProviderVault? sealedWith = null;
        var w = await PaidCart(v =>
        {
            sealedWith = v;
            return BindingFor(v, "noon_payments", NoonBindingValues);
        }, invoice: false);
        var stripe = new FakeGateway(ProviderNames.Stripe, echoesMetadata: true, invoiceId: "cs_unused");
        var gateway = new GatewayPayments(w.Deals, new TenantProviderService(w.Docs.Store), sealedWith!,
            client: null, new GatewayCapturingLogger(), gateways: new IStoreGateway[] { stripe });

        var opened = await gateway.OpenInvoiceAsync(Slug, new DealPayer(Buyer), w.Ids, "مَتجَرُ التَجرِبَة",
            "https://store.example/pay/return", Arabic);

        Assert.False(opened.Ok);
        Assert.Equal(MoyasarFailures.NotConfigured, opened.Code);
        Assert.Empty(stripe.Drafts);
        Assert.Empty(stripe.SeenCredentials);
    }
}
