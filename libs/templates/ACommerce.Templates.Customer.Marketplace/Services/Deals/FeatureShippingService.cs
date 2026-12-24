using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ACommerce.Platform.Providers;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Modules.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Features;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals;

public sealed record FeatureShipmentResult(
    bool Ok,
    string? TrackingNumber,
    string? TrackingUrl,
    string? LabelUrl,
    string? Error)
{
    public static FeatureShipmentResult Accepted(string? tracking, string? trackingUrl, string? label)
        => new(true, tracking, trackingUrl, label, null);

    public static FeatureShipmentResult Failed(string error) => new(false, null, null, null, error);
}

public sealed class FeatureShippingService
{
    private readonly ProviderHttp<FeatureShippingService> _http;
    private readonly ProviderVault _vault;
    private readonly CapabilityDispatcher? _dispatcher;

    public FeatureShippingService(
        ProviderHttp<FeatureShippingService> http,
        ProviderVault vault,
        CapabilityDispatcher? dispatcher = null)
    {
        _http = http;
        _vault = vault;
        _dispatcher = dispatcher;
    }

    public static bool IsReady(FeatureBindingEntry entry, ProviderVault? vault, string tenantSlug)
    {
        var definition = FeatureCatalog.FindProvider(FeatureKeys.Shipping, entry.ProviderSlug);
        if (definition is null || !entry.IsActive) return false;
        foreach (var field in definition.Fields.Where(f => f.IsRequired))
        {
            if (!entry.Values.TryGetValue(field.Code, out var stored)) return false;
            if (stored.IsSealed && vault is not { IsAvailable: true }) return false;
            var value = TenantFeatureService.Unseal(entry, field.Code, vault!, tenantSlug);
            if (string.IsNullOrWhiteSpace(value)) return false;
        }
        return true;
    }

    public async Task<FeatureShipmentResult> ShipAsync(
        string tenantSlug, Deal deal, FeatureBindingEntry entry, string city, CancellationToken ct = default)
    {
        if (!IsReady(entry, _vault, tenantSlug))
            return FeatureShipmentResult.Failed("carrier_not_ready");

        if (_dispatcher is { } dispatcher && dispatcher.CanHandle(FeatureKeys.Shipping, entry.ProviderSlug))
        {
            var call = new CapabilityCall(FeatureKeys.Shipping, entry.ProviderSlug, tenantSlug,
                CapabilityOperations.ShippingShip,
                new Dictionary<string, object?> { ["deal"] = deal, ["entry"] = entry, ["city"] = city });
            var result = await dispatcher.DispatchAsync(call, ct);
            return result.Output as FeatureShipmentResult
                   ?? FeatureShipmentResult.Failed(result.Error ?? "shipping_provider_unknown");
        }

        return await ShipViaProviderAsync(tenantSlug, deal, entry, city, ct);
    }

    internal Task<FeatureShipmentResult> ShipViaProviderAsync(
        string tenantSlug, Deal deal, FeatureBindingEntry entry, string city, CancellationToken ct = default)
        => entry.ProviderSlug switch
        {
            FeatureProviderSlugs.ShippingStandard => Task.FromResult(Manual()),
            FeatureProviderSlugs.ShippingExpress => Task.FromResult(Manual()),
            FeatureProviderSlugs.ShippingFreight => Task.FromResult(Manual()),
            FeatureProviderSlugs.ShippingAramex => ShipAramexAsync(tenantSlug, deal, entry, city, ct),
            FeatureProviderSlugs.ShippingBosta => ShipBostaAsync(tenantSlug, deal, entry, city, ct),
            FeatureProviderSlugs.ShippingDhl => ShipDhlAsync(tenantSlug, deal, entry, city, ct),
            _ => Task.FromResult(FeatureShipmentResult.Failed("shipping_provider_unknown"))
        };

    private static FeatureShipmentResult Manual() => FeatureShipmentResult.Accepted(null, null, null);

    private async Task<FeatureShipmentResult> ShipAramexAsync(
        string tenantSlug, Deal deal, FeatureBindingEntry entry, string city, CancellationToken ct)
    {
        var payload = new
        {
            ClientInfo = new
            {
                UserName = Field(entry, tenantSlug, "username"),
                Password = Field(entry, tenantSlug, "password"),
                Version = "v1.0",
                AccountNumber = Field(entry, tenantSlug, "account_number"),
                AccountPin = Field(entry, tenantSlug, "account_pin"),
                AccountEntity = Field(entry, tenantSlug, "account_entity"),
                AccountCountryCode = Field(entry, tenantSlug, "account_country")
            },
            LabelInfo = new
            {
                ReportID = 9201,
                ReportType = "URL"
            },
            Shipments = new[]
            {
                new
                {
                    Shipper = new
                    {
                        PartyAddress = new
                        {
                            Line1 = TenantAddress(tenantSlug),
                            City = city,
                            CountryCode = DealShipping.Country
                        },
                        Contact = new
                        {
                            PersonName = deal.CounterpartyName ?? tenantSlug,
                            CompanyName = deal.CounterpartyName ?? tenantSlug,
                            PhoneNumber1 = "0000000000",
                            CellPhone = "0000000000"
                        }
                    },
                    Consignee = new
                    {
                        PartyAddress = new
                        {
                            Line1 = Attribute(deal, Deal.DeliveryAddressAttribute),
                            City = city,
                            CountryCode = DealShipping.Country
                        },
                        Contact = new
                        {
                            PersonName = deal.InitiatorName,
                            CompanyName = deal.InitiatorName,
                            PhoneNumber1 = Attribute(deal, Deal.DeliveryPhoneAttribute),
                            CellPhone = Attribute(deal, Deal.DeliveryPhoneAttribute)
                        }
                    },
                    Details = new
                    {
                        ProductGroup = "DOM",
                        ProductType = "OND",
                        PaymentType = "P",
                        ActualWeight = new { Value = 1m, Unit = "KG" },
                        DescriptionOfGoods = string.IsNullOrWhiteSpace(deal.ListingTitle) ? "Order" : deal.ListingTitle,
                        GoodsOriginCountry = DealShipping.Country,
                        NumberOfPieces = 1,
                        DeclaredValue = deal.AmountSar,
                        CurrencyCode = DealShipping.Currency
                    }
                }
            }
        };

        using var request = JsonPost(
            "https://ws.aramex.net/ShippingAPI.V2/Shipping/Service_1_0.svc/json/CreateShipments", payload);
        return await SendAsync(request, provider =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.DeliveryOrderCreate, tenantSlug, deal.Id.ToString("N")).By(ProviderNames.Aramex);
            return call;
        }, "aramex", body =>
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("HasErrors", out var errors) &&
                errors.ValueKind == JsonValueKind.True)
                return FeatureShipmentResult.Failed("aramex_rejected");
            if (!root.TryGetProperty("Shipments", out var shipments) ||
                shipments.ValueKind != JsonValueKind.Array || shipments.GetArrayLength() == 0)
                return FeatureShipmentResult.Failed("aramex_no_shipment");
            var first = shipments[0];
            var tracking = FirstString(first, "TrackingNumber", "ShipmentID", "ID");
            string? label = null;
            if (first.TryGetProperty("ShipmentLabel", out var shipmentLabel) &&
                shipmentLabel.ValueKind == JsonValueKind.Object)
                label = StringProp(shipmentLabel, "LabelURL");
            return FeatureShipmentResult.Accepted(tracking, null, label);
        }, ct);
    }

    private async Task<FeatureShipmentResult> ShipBostaAsync(
        string tenantSlug, Deal deal, FeatureBindingEntry entry, string city, CancellationToken ct)
    {
        var apiKey = Field(entry, tenantSlug, "api_key");
        var locationId = Optional(entry, tenantSlug, "business_location_id");
        var payload = new
        {
            type = 10,
            specs = new
            {
                packageDetails = new
                {
                    description = string.IsNullOrWhiteSpace(deal.ListingTitle) ? "Order" : deal.ListingTitle,
                    itemsCount = 1,
                    packageWeight = 1
                }
            },
            businessLocationId = string.IsNullOrWhiteSpace(locationId) ? null : locationId,
            receiver = new
            {
                firstName = deal.InitiatorName,
                phone = Attribute(deal, Deal.DeliveryPhoneAttribute)
            },
            dropOffAddress = new
            {
                city = new { name = city },
                firstLine = Attribute(deal, Deal.DeliveryAddressAttribute)
            }
        };

        using var request = JsonPost("https://api.bosta.co/api/v2/deliveries", payload);
        request.Headers.TryAddWithoutValidation("Authorization", apiKey);
        return await SendAsync(request, _ =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.DeliveryOrderCreate, tenantSlug, deal.Id.ToString("N")).By(ProviderNames.Bosta);
            return call;
        }, "bosta", body =>
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var data = root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : root;
            var tracking = FirstString(data, "trackingNumber", "trackingNo");
            return FeatureShipmentResult.Accepted(tracking, null, null);
        }, ct);
    }

    private async Task<FeatureShipmentResult> ShipDhlAsync(
        string tenantSlug, Deal deal, FeatureBindingEntry entry, string city, CancellationToken ct)
    {
        var baseUrl = Field(entry, tenantSlug, "base_url").TrimEnd('/');
        var apiKey = Field(entry, tenantSlug, "api_key");
        var apiSecret = Field(entry, tenantSlug, "api_secret");
        var accountNumber = Field(entry, tenantSlug, "account_number");
        var payload = new
        {
            plannedShippingDateAndTime = ACommerce.Kit.Culture.CultureTime.FormatTime(DateTime.UtcNow, "yyyy-MM-dd'T'HH:mm:ss", ACommerce.Kit.Culture.CultureTime.DefaultTimeZone, System.Globalization.CultureInfo.InvariantCulture),
            pickup = new { isRequested = false },
            productCode = "P",
            accounts = new[]
            {
                new { typeCode = "shipper", number = accountNumber }
            },
            payerCountryCode = DealShipping.Country,
            customerDetails = new
            {
                shipperDetails = new
                {
                    postalAddress = new
                    {
                        postalCode = "00000",
                        cityName = city,
                        countryCode = DealShipping.Country,
                        addressLine1 = TenantAddress(tenantSlug)
                    },
                    contactInformation = new
                    {
                        phone = "0000000000",
                        companyName = deal.CounterpartyName ?? tenantSlug,
                        fullName = deal.CounterpartyName ?? tenantSlug
                    }
                },
                receiverDetails = new
                {
                    postalAddress = new
                    {
                        postalCode = "00000",
                        cityName = city,
                        countryCode = DealShipping.Country,
                        addressLine1 = Attribute(deal, Deal.DeliveryAddressAttribute)
                    },
                    contactInformation = new
                    {
                        phone = Attribute(deal, Deal.DeliveryPhoneAttribute),
                        companyName = deal.InitiatorName,
                        fullName = deal.InitiatorName
                    }
                }
            },
            content = new
            {
                packages = new[]
                {
                    new
                    {
                        weight = 1,
                        dimensions = new { length = 10, width = 10, height = 10 }
                    }
                },
                isCustomsDeclarable = false,
                description = string.IsNullOrWhiteSpace(deal.ListingTitle) ? "Order" : deal.ListingTitle,
                incoterm = "DAP",
                declaredValue = deal.AmountSar,
                declaredValueCurrency = DealShipping.Currency
            }
        };

        using var request = JsonPost($"{baseUrl}/shipments", payload);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{apiKey}:{apiSecret}")));
        return await SendAsync(request, _ =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.DeliveryOrderCreate, tenantSlug, deal.Id.ToString("N")).By(ProviderNames.Dhl);
            return call;
        }, "dhl", body =>
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var tracking = StringProp(root, "shipmentTrackingNumber");
            if (tracking is null && root.TryGetProperty("packages", out var packages) &&
                packages.ValueKind == JsonValueKind.Array && packages.GetArrayLength() > 0)
                tracking = StringProp(packages[0], "trackingNumber");
            return FeatureShipmentResult.Accepted(tracking, null, null);
        }, ct);
    }

    private async Task<FeatureShipmentResult> SendAsync(
        HttpRequestMessage request,
        Func<string, ProviderCall> buildCall,
        string provider,
        Func<string, FeatureShipmentResult> parse,
        CancellationToken ct)
    {
        try
        {
            var call = buildCall(provider);
            using var response = await _http.SendAsync(call, request, ct);
            if (!response.IsSuccessStatusCode)
                return FeatureShipmentResult.Failed($"{provider}_http_{(int)response.StatusCode}");
            var body = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(body))
                return FeatureShipmentResult.Failed($"{provider}_empty_response");
            return parse(body);
        }
        catch (JsonException)
        {
            return FeatureShipmentResult.Failed($"{provider}_invalid_response");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FeatureShipmentResult.Failed($"{provider}_{ex.GetType().Name}");
        }
    }

    private static HttpRequestMessage JsonPost(string url, object payload)
        => new(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private string Field(FeatureBindingEntry entry, string tenantSlug, string code)
        => Optional(entry, tenantSlug, code) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"feature_field_missing:{code}");

    private string? Optional(FeatureBindingEntry entry, string tenantSlug, string code)
        => TenantFeatureService.Unseal(entry, code, _vault, tenantSlug);

    private static string? Attribute(Deal deal, string key)
        => deal.Attributes.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : "";

    private static string TenantAddress(string tenantSlug) => tenantSlug;

    private static string? StringProp(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? FirstString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            var value = StringProp(element, name);
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }
}
