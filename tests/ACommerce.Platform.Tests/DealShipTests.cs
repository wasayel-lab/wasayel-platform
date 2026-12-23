using System.Net;
using System.Text.Json;
using ACommerce.Kit.Delivery;
using ACommerce.Kit.Payments;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Api;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Shipping;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

// ═══ شَحنُ الصَفقَةِ عَبرَ OTO — البَوّابَةُ قَبلَ OTO، والانتِقالُ بِالسِياسَةِ لا حَولَها ═══════════
//
// ‏ADR-033 §٢‑هـ الخُطوَة 3 (‏2026-10-12): `POST /{slug}/deals/{id:guid}/ship` يُنشِئُ طَلَباً بِشُحنَتِه
// (`createShipment: true`) ومَبلَغِ التَحصيلِ لِصَفقَةِ نَقد، ويَكتُبُ مُعَرِّفَيه في `Deal.Refs`، ثُمَّ
// يُخرِجُ الصَفقَةَ إلى `Shipping` عَبرَ `DealsService.AdvanceAsync` بِالبائِع. يُقاسُ هُنا:
//   ١) البَوّابَةُ النَقِيَّة — لِكُلِّ رَمزٍ مِن العَشَرَةِ مُوجَبٌ وسالِب، والتَرتيب (القاعِدَتان ٤ و٦).
//   ٢) الرَمزُ لا يُحَلُّ إلّا لِـ`theme-demo` عَلى `staging` (‏ADR-033 §٢‑د والقاعِدَة ٩).
//   ٣) المَسارُ كامِلاً عَلى عالَمِ الوَثائِقِ في الذاكِرَة ومُعالِجٍ يُعيدُ رُدودَ وَثيقَةِ OTO: ما يُرسَل،
//      وما يُكتَب، وأَنّ الرَفضَ قَبلَ OTO لا يُرسِلُ طَلَباً ولا يَكتُب، وأَنّ إلغاءً أَو شَحناً يَدَوِيّاً
//      أَثناءَ نِداءِ OTO لا يُحَرِّكُ الصَفقَةَ مَرَّتَين، وأَنّ الإعادَةَ تَستَأنِفُ ولا تُنشِئُ طَلَباً ثانِياً،
//      وأَنّ طَلَباً ضاعَ رَدُّه يُتَبَنّى مِن «Order Tracking» بِمُعَرِّفِنا وَحدَه.
//   ٤) ولا «شَحنَ» حَتّى تُثبِتَ OTO الشُحنَةَ وبوليصَتَها (مُراجَعَةُ تَيّارِ S7، ‏2026-10-12): «Order Tracking» قَبلَ الانتِقال،
//      وما لا يُثبِتُه يُرَدُّ بِـ`shipment_unconfirmed` والصَفقَةُ عِندَ خُطوَتِها بِمَرجِعَيها، والاستِئنافُ يَسأَلُ مِن جَديد.
//   ٥) ولا بابَ عامٌّ يُدخِلُ «شَحن» صَفقَةً طَلَبُها عِندَ OTO (مُراجَعَةُ تَيّارِ S7 الثانِيَة، ‏2026-10-12): `AdvanceAsync` تَرُدُّ
//      بِـ`deal_awaits_carrier` ما لَم يَحمِل النِداءُ جَواباً يُثبِتُ الشُحنَة — ولا يَحمِلُه إلّا `/ship` — والصَفحَةُ والاستوديو
//      لا يَرسُمانِ زِرّاً يُرَدّ، والـAPI ‏409 بِالرَمزِ نَفسِه.

/// <summary>مُعالِجٌ يُجيبُ بِحَسَبِ المَسار — ويُنادي خُطّافاً قَبلَ الرَدِّ (إلغاءٌ أَو شَحنٌ يَدَوِيٌّ
/// «أَثناءَ نِداءِ OTO» يَصيرُ تَرتيباً حَتمِيّاً لا حَظّاً).</summary>
internal sealed class OtoRouteHandler : HttpMessageHandler
{
    public List<(string Path, string? Body)> Calls { get; } = new();
    /// <summary>فِعلُ كُلِّ طَلَبٍ بِتَرتيبِ <see cref="Calls"/> — <c>POST</c> أَو <c>PUT</c> لِتَسجيلِ الوارِد (تَيّارُ S8، ‏2026-10-12).</summary>
    public List<HttpMethod> Methods { get; } = new();
    /// <summary>رَدُّ كُلِّ مَسارٍ بِجِسمِ طَلَبِه — «Order Tracking» يُعيدُ المُعَرِّفَ الَّذي سُئِلَ عَنه
    /// كَما في مِثالِ الوَثيقَة (<c>"orderId": "OID-23331-9749"</c> في الطَلَبِ والرَدّ).</summary>
    public Dictionary<string, Func<string?, HttpResponseMessage>> Routes { get; } = new(StringComparer.Ordinal);
    public Action<string>? Before { get; set; }

    public OtoRouteHandler()
    {
        Routes[OtoClient.RefreshTokenPath] = _ => Json(HttpStatusCode.OK,
            "{\"access_token\":\"ACCESS-1\",\"success\":true,\"token_type\":\"Bearer\",\"expires_in\":\"3600\"}");
        Routes[OtoClient.CreateOrderPath] = _ => Json(HttpStatusCode.OK, "{\"success\":true,\"otoId\":540789}");
        Routes[OtoClient.OrderStatusPath] = body => Tracking(OrderIdIn(body));
        // تَسجيلُ الوارِد (‏2026-10-12): رَدّا الوَثيقَةِ بِحَرفِهِما — الإنشاءُ بِـ`id`، والتَحديثُ (جِسمٌ يَحمِلُ `id`) بِلاه.
        Routes[OtoClient.WebhookPath] = body => body is not null && JsonDocument.Parse(body).RootElement.TryGetProperty("id", out _)
            ? Json(HttpStatusCode.OK, "{\"success\": true, \"message\": \"webhook has been updated\"}")
            : Json(HttpStatusCode.OK, "{\"success\": true, \"id\": \"59\", \"message\": \"webhook has been created\"}");
        // تَسجيلُ البائِع (‏2026-10-12، الخُطوَة 8): رَدُّ «Marketplace › Register» بِمِثالِه حَرفاً.
        Routes[OtoClient.RegisterPath] = _ => Json(HttpStatusCode.OK, RegisterAnswer);
    }

    /// <summary>رَدُّ «Register» كَما في الوَثيقَة — <c>activationLink</c> و<c>refreshToken</c> بِمِثالِهِما.</summary>
    public const string RegisterAnswer =
        "{\"success\": true, \"activationLink\": \"https://login.tryoto.com/XYZ\", \"refreshToken\": \"_refreshToken_\"}";

    public static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body) };

    public static string? OrderIdIn(string? body)
        => body is null ? null : JsonDocument.Parse(body).RootElement.GetProperty("orderId").GetString();

    /// <summary>و<paramref name="label"/> <c>null</c> يُسقِطُ <c>printAWBURL</c> مِن الرَدّ — طَلَبٌ بِلا بوليصَة (مُراجَعَةُ
    /// التَيّار، ‏2026-10-12). افتِراضُه الرابِطُ الَّذي كانَ مَكتوباً هُنا بِحَرفِه، فَالمُنادونَ القائِمونَ لا يَتَحَرَّكون.</summary>
    public static HttpResponseMessage Tracking(string? orderId, string otoId = "540789", string status = "searchingDriver",
        string trackingUrl = "https://app.tryoto.com/otoflex-tracking?enc=x", string? label = "https://app.tryoto.com/print/awb?enc=y")
        => Json(HttpStatusCode.OK,
            "{\"success\":true,\"orderId\":" + JsonSerializer.Serialize(orderId) + ",\"otoId\":\"" + otoId + "\"," +
            "\"status\":" + JsonSerializer.Serialize(status) + "," +
            (label is null ? "" : "\"printAWBURL\":" + JsonSerializer.Serialize(label) + ",") +
            "\"trackingUrl\":" + JsonSerializer.Serialize(trackingUrl) + "}");

    public int CallsTo(string path) => Calls.Count(c => c.Path == path);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Calls.Add((path, body));
        Methods.Add(request.Method);
        Before?.Invoke(path);
        return Routes.TryGetValue(path, out var r) ? r(body) : Json(HttpStatusCode.NotFound, "{}");
    }
}

/// <summary>ساعَةٌ واقِفَة — نافِذَةُ تَوقيعِ الوارِدِ تُقاسُ بِطَرَفَيها لا بِساعَةِ الآلَة (تَيّارُ S8، ‏2026-10-12).</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>لوغٌ يُلتَقَطُ نَصّاً لِخِدمَةِ الشَحن — لِيُقاسَ ما يَحمِلُه سَطرُ الرَفض (‏2026-10-12، مُراجَعَةُ المَوجَة 3a).</summary>
internal sealed class ShipCapturingLogger : Microsoft.Extensions.Logging.ILogger<DealShipping>
{
    public List<string> Lines { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
}

public class DealShipTests(ITestOutputHelper output)
{
    internal const string Slug = DealShipping.DemoStore;
    internal static readonly Guid Buyer   = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    internal static readonly Guid Seller  = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid Stranger = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly Guid AppOwner = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");

    private static string RepoRoot => ThemeZeroEquivalenceTests.RepoRoot;

    private sealed class ForbiddenPaymentProvider : IPaymentProvider
    {
        private static InvalidOperationException Touched() => new("صَفقَةُ النَقدِ لا تَمَسُّ المال — نودِيَ مُزَوِّدُ الدَفع.");
        public string ProviderName => "forbidden";
        public Task<PaymentResult> AuthorizeAsync(PaymentRequest req, string idempotencyKey, CancellationToken ct = default) => throw Touched();
        public Task<PaymentResult> CaptureAsync(string paymentId, decimal? amount = null, CancellationToken ct = default) => throw Touched();
        public Task<PaymentResult> RefundAsync(string paymentId, decimal amount, string reason, CancellationToken ct = default) => throw Touched();
        public Task<SubscriptionResult> CreateSubscriptionAsync(SubscriptionRequest req, string idempotencyKey, CancellationToken ct = default) => throw Touched();
        public Task<bool> CancelSubscriptionAsync(string subscriptionId, CancellationToken ct = default) => throw Touched();
        public Task<Invoice?> GetInvoiceAsync(string paymentId, CancellationToken ct = default) => throw Touched();
    }

    // ─── صَفقَةٌ جاهِزَةٌ لِلشَحن — وكُلُّ صَفٍّ يُغَيِّرُ فيها شَيئاً واحِداً ──────────────

    private static Deal Ready() => new()
    {
        Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-705ed7eb6e2a"),
        TenantSlug = Slug,
        Pattern = "marketplace",
        InitiatorId = Buyer,
        InitiatorName = "مُشتَرٍ",
        CounterpartyId = Seller,
        CounterpartyName = "بائِع",
        ListingTitle = "سِلعَة",
        AmountSar = 150m,
        Stage = DealStage.Confirmed,
        Status = DealStatus.Active,
        Refs = new() { [DealsService.ListingOwnerRef] = Seller.ToString() },
        Attributes = new()
        {
            [CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.CashOnDelivery,
            [Deal.DeliveryAddressAttribute] = "حَيُّ المِثال، شارِعُ الاختِبار",
            [Deal.DeliveryPhoneAttribute] = "0500000000",
        },
    };

    internal static readonly DealShipper Vendor = new(Seller, "بائِع");

    private static string? Code(Deal? deal, DealShipper? by = null, bool carrierReady = true)
        => DealShipAuthorization.Validate(deal, by ?? Vendor, carrierReady)?.Code;

    private static Deal With(Action<Deal> change)
    {
        var d = Ready();
        change(d);
        return d;
    }

    // ═══ ١. البَوّابَة — لِكُلِّ رَمزٍ مُوجَبٌ وسالِب ═══════════════════════════════

    /// <summary><b>قُلِبَ بِاسمِه</b> — كانَ <c>The_lexicon_is_ten_closed_codes_and_three_are_the_accept_codes_by_value</c>: صارَ المَعجَمُ أَحَدَ عَشَرَ
    /// بِـ<c>oto_order_closed</c> (مُراجَعَةُ المَوجَة 3a، تَيّارُ S8، ‏2026-10-12)، ولا ثانِيَ عَشَر.
    /// <para><b>وقُلِبَ ثانِيَةً بِاسمِه</b> (‏2026-10-29، مُراجَعَةُ تَيّارِ S4 الأولى — إتمامُ قَرارِ المالِك د13 «ب»؛ كانَ
    /// <c>The_lexicon_is_eleven_closed_codes_and_three_are_the_accept_codes_by_value</c>): اثنا عَشَرَ بِـ<c>siblings_not_ready</c> بَعدَ الأَحَدَ عَشَر.</para>
    /// <para><b>وقُلِبَ ثالِثَةً بِاسمِه</b> (‏2026-11-05، الموجَة ١٢ G3 · ٧ — D-5؛ كانَ <c>The_lexicon_is_twelve_closed_codes_and_three_are_the_accept_codes_by_value</c>): ثَلاثَةَ عَشَرَ
    /// بِـ<c>needs_intervention</c> بَعدَ الاثنَي عَشَر — بِحَرفِ رَمزِ الوارِد.</para></summary>
    [Fact]
    public void The_lexicon_is_thirteen_closed_codes_and_three_are_the_accept_codes_by_value()
    {
        Assert.Equal(13, DealShipAuthorization.All.Count);
        Assert.Equal(13, DealShipAuthorization.All.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(DealShipAuthorization.SiblingsNotReady, DealShipAuthorization.All[^2]);
        Assert.Equal(DealShipAuthorization.ShipmentNeedsIntervention, DealShipAuthorization.All[^1]);
        Assert.Equal(OtoOrderStatusGate.Intervention, DealShipAuthorization.ShipmentNeedsIntervention);
        Assert.Equal(DealAcceptAuthorization.DealNotFound, DealShipAuthorization.DealNotFound);
        Assert.Equal(DealAcceptAuthorization.ListingOwnerMissing, DealShipAuthorization.ListingOwnerMissing);
        Assert.Equal(DealAcceptAuthorization.DealNotActive, DealShipAuthorization.DealNotActive);
        // ورَمزُ «لَيسَ المالِك» غَيرُ رَمزِ القَبول: نَصُّ ذاكَ «لا يَقبَلُ العَرضَ إلّا مالِكُ الإعلان».
        Assert.NotEqual(DealAcceptAuthorization.ActorNotListingOwner, DealShipAuthorization.ActorNotShipper);
    }

    /// <summary>السالِبُ الجامِع: صَفقَةُ نَقدٍ مُؤَكَّدَةٌ مَربوطٌ بائِعُها، بِعُنوانٍ وهاتِفٍ ورَمزِ ناقِل —
    /// تَمُرُّ لِمالِكِ إعلانِها، ومَدينَةٌ مَكتوبَةٌ تَمُرّ.</summary>
    [Fact]
    public void A_confirmed_cash_deal_passes_the_gate_for_its_listing_owner_with_a_city()
    {
        Assert.Null(Code(Ready()));
        Assert.True(DealShipAuthorization.IsAllowed(Ready(), Vendor, carrierReady: true));
        Assert.Null(DealShipAuthorization.ValidateCity("Riyadh"));
    }

    [Fact]
    public void Deal_not_found_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.DealNotFound, Code(null));
        Assert.NotEqual(DealShipAuthorization.DealNotFound, Code(Ready()));
    }

    [Fact]
    public void Listing_owner_missing_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.ListingOwnerMissing, Code(With(d => d.Refs.Clear())));
        Assert.Equal(DealShipAuthorization.ListingOwnerMissing,
            Code(With(d => d.Refs[DealsService.ListingOwnerRef] = "not-a-guid")));
        // بِالقيمَةِ لا بِالحَرف: صيغَةُ N لِلمُعَرِّفِ نَفسِه مالِكٌ — الدالَّةُ الواحِدَةُ مَعَ `/accept`.
        Assert.Null(Code(With(d => d.Refs[DealsService.ListingOwnerRef] = Seller.ToString("N"))));
    }

    [Fact]
    public void Actor_not_shipper_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.ActorNotShipper, Code(Ready(), new DealShipper(Stranger, "غَريب")));
        Assert.Equal(DealShipAuthorization.ActorNotShipper, Code(Ready(), new DealShipper(Buyer, "مُشتَرٍ")));
        Assert.Null(Code(Ready(), new DealShipper(Seller, "")));
    }

    [Fact]
    public void Deal_not_active_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.DealNotActive, Code(With(d => d.Status = DealStatus.Cancelled)));
        Assert.Equal(DealShipAuthorization.DealNotActive, Code(With(d => d.Status = DealStatus.Disputed)));
        Assert.Null(Code(With(d => d.Status = DealStatus.Active)));
    }

    [Fact]
    public void Deal_not_cash_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.DealNotCash,
            Code(With(d => d.Attributes[CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.Card)));
        Assert.Equal(DealShipAuthorization.DealNotCash,
            Code(With(d => d.Attributes.Remove(CheckoutPayMethods.AttributeKey))));
        Assert.Null(Code(With(d => d.Attributes[CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.CashOnDelivery)));
    }

    [Fact]
    public void Deal_not_ready_to_ship_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.DealNotReadyToShip, Code(With(d => d.Stage = DealStage.Booked)));
        Assert.Equal(DealShipAuthorization.DealNotReadyToShip, Code(With(d => d.Stage = DealStage.Shipping)));
        Assert.Equal(DealShipAuthorization.DealNotReadyToShip, Code(With(d => d.Stage = DealStage.Delivered)));
        Assert.Null(Code(With(d => d.Stage = DealStage.Confirmed)));
        // صَفقَةُ نَقدٍ قَديمَةٌ بَلَغَت `Paid` قَبلَ الإسقاطِ تاليها `Shipping` — تُشحَن.
        Assert.Null(Code(With(d => d.Stage = DealStage.Paid)));
    }

    /// <summary>المُحَرِّكُ يَحكُم: طَرَفٌ مُقابِلٌ غَيرُ مالِكِ الإعلانِ (عَيَّنَ المَسارُ الإداريُّ مالِكَ
    /// التَطبيق) ⇒ لا بوليصَةَ لِانتِقالٍ سَيُرَدّ.</summary>
    [Fact]
    public void Actor_cannot_ship_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.ActorCannotShip, Code(With(d => d.CounterpartyId = AppOwner)));
        Assert.Equal(DealShipAuthorization.ActorCannotShip, Code(With(d => d.CounterpartyId = null)));
        Assert.Null(Code(With(d => d.CounterpartyId = Seller)));
    }

    /// <summary><b>طَلَبٌ أَغلَقَته OTO</b> (مُراجَعَةُ المَوجَة 3a، ‏2026-10-12): مُوجَبٌ — طَلَبٌ قائِمٌ وحالُه المَكتوبُ نِهائِيّ — وسالِبٌ لِكُلِّ
    /// شَرط: حالٌ غَيرُ نِهائِيّ، ولا طَلَبَ بِلا مَرجِعِه، ولا مَكتوب؛ والتَرتيبُ (القاعِدَة ٦): الغَريبُ يُجابُ «لَستَ المالِك» لا «أُغلِق».</summary>
    [Fact]
    public void Order_closed_at_OTO_positive_and_negative()
    {
        Deal Placed(string? closed) => With(d =>
        {
            d.Refs[DealShipping.OrderRef] = "0f8fad5bd9cb469fa165705ed7eb6e2a";
            if (closed is not null) d.Refs[DealShipping.ClosedRef] = closed;
        });

        Assert.Equal(DealShipAuthorization.OrderClosedAtOto, Code(Placed("canceled")));
        Assert.Equal(DealShipAuthorization.OrderClosedAtOto, Code(Placed("shipmentCanceled"), carrierReady: false));  // قَبلَ الناقِل
        Assert.Null(Code(Placed("searchingDriver")));
        Assert.Null(Code(Placed(null)));
        Assert.Null(Code(With(d => d.Refs[DealShipping.ClosedRef] = "canceled")));                                 // بِلا طَلَب
        Assert.Equal(DealShipAuthorization.ActorNotShipper, Code(Placed("canceled"), new DealShipper(Stranger, "غَريب")));
    }

    /// <summary><b>طَلَبٌ مِن مُحاوَلَةٍ سابِقَةٍ لا يَسُدُّ الطَريق</b>: صَفقَةٌ عِندَ خُطوَةِ الشَحنِ ولَها
    /// <c>oto_order_id</c> تَمُرُّ — فَتُستَأنَفُ ولا يُنشَأُ ثانٍ — وبَعدَ الشَحنِ تُرَدُّ بِرَمزِ الخُطوَة.</summary>
    [Fact]
    public void An_order_from_an_earlier_attempt_passes_the_gate_and_marks_a_resume()
    {
        var placed = With(d => d.Refs[DealShipping.OrderRef] = "0f8fad5bd9cb469fa165705ed7eb6e2a");
        Assert.Null(Code(placed));
        Assert.True(DealShipping.IsPlaced(placed));

        Assert.False(DealShipping.IsPlaced(Ready()));
        Assert.False(DealShipping.IsPlaced(With(d => d.Refs[DealShipping.OrderRef] = " ")));
        // المِفتاحُ بِعَينِه لا أَيُّ مَرجِعٍ لِـOTO.
        Assert.False(DealShipping.IsPlaced(With(d => d.Refs[DealShipping.LabelRef] = "https://app.tryoto.com/print/awb?enc=y")));

        Assert.Equal(DealShipAuthorization.DealNotReadyToShip, Code(With(d =>
        {
            d.Refs[DealShipping.OrderRef] = "0f8fad5bd9cb469fa165705ed7eb6e2a";
            d.Stage = DealStage.Shipping;
        })));
    }

    [Fact]
    public void Carrier_unavailable_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.CarrierUnavailable, Code(Ready(), carrierReady: false));
        Assert.Null(Code(Ready(), carrierReady: true));
    }

    [Fact]
    public void Delivery_data_missing_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.DeliveryDataMissing,
            Code(With(d => d.Attributes.Remove(Deal.DeliveryAddressAttribute))));
        Assert.Equal(DealShipAuthorization.DeliveryDataMissing,
            Code(With(d => d.Attributes[Deal.DeliveryPhoneAttribute] = "   ")));
        Assert.Null(Code(Ready()));
    }

    /// <summary>‏<c>siblings_not_ready</c> مُوجِباً وسالِباً (‏2026-10-29، مُراجَعَةُ تَيّارِ S4 الأولى — إتمامُ د13 «ب»): أُختٌ عِندَ «عَرض» أَو «حَجز» تَنتَظِرُ تَأكيدَ
    /// البائِعِ فَتَرُدُّ؛ وجاهِزَةٌ («تأكيد»)، ومُلغاةٌ، ولَها طَلَبٌ عِندَ OTO، وشُحِنَت بِاليَد («شَحن» بِلا طَلَب)، ولِبائِعٍ آخَرَ — لا تَنتَظِر؛ وقائِمَةٌ فارِغَةٌ لا خَرق.</summary>
    [Fact]
    public void Siblings_not_ready_positive_and_negative()
    {
        var waiting = new Dictionary<string, Deal>
        {
            ["offered"] = With(d => { d.Id = Guid.NewGuid(); d.Stage = DealStage.Offered; }),
            ["booked"] = With(d => { d.Id = Guid.NewGuid(); d.Stage = DealStage.Booked; }),
        };
        var notWaiting = new Dictionary<string, Deal>
        {
            ["confirmed"] = Ready(),
            ["cancelled"] = With(d => { d.Stage = DealStage.Booked; d.Status = DealStatus.Cancelled; }),
            ["placed"] = With(d => { d.Stage = DealStage.Booked; d.Refs[DealShipping.OrderRef] = d.Id.ToString("N"); }),
            ["shipped_by_hand"] = With(d => d.Stage = DealStage.Shipping),
            ["other_vendor"] = With(d => { d.Stage = DealStage.Booked; d.Refs[DealsService.ListingOwnerRef] = Stranger.ToString(); }),
        };
        var held = DealShipAuthorization.WaitingSiblings(waiting.Values.Concat(notWaiting.Values), Vendor);
        output.WriteLine($"تَنتَظِر: {held.Count} مِن {waiting.Count + notWaiting.Count}");

        Assert.Equal(waiting.Values.Select(d => d.Id), held.Select(d => d.Id));
        Assert.Equal(DealShipAuthorization.SiblingsNotReady, DealShipAuthorization.ValidateGroup(held)!.Code);
        Assert.All(notWaiting, kv => Assert.Empty(DealShipAuthorization.WaitingSiblings(new[] { kv.Value }, Vendor)));
        Assert.Null(DealShipAuthorization.ValidateGroup(Array.Empty<Deal>()));
    }

    [Fact]
    public void Delivery_city_missing_positive_and_negative()
    {
        Assert.Equal(DealShipAuthorization.DeliveryCityMissing, DealShipAuthorization.ValidateCity(null)!.Code);
        Assert.Equal(DealShipAuthorization.DeliveryCityMissing, DealShipAuthorization.ValidateCity("  ")!.Code);
        Assert.Null(DealShipAuthorization.ValidateCity("الرياض"));
    }

    /// <summary>التَرتيب (القاعِدَة ٦): غَريبٌ عَلى صَفقَةِ بِطاقَةٍ غَيرِ جاهِزَةٍ بِلا ناقِلٍ يُجابُ
    /// «لَستَ المالِك» — لا يَعرِفُ حالَ صَفقَةٍ لَيسَت لَه.</summary>
    [Fact]
    public void Identity_is_answered_before_any_state_of_the_deal()
    {
        var mixed = With(d =>
        {
            d.Attributes[CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.Card;
            d.Stage = DealStage.Booked;
            d.Attributes.Remove(Deal.DeliveryAddressAttribute);
        });
        Assert.Equal(DealShipAuthorization.ActorNotShipper,
            Code(mixed, new DealShipper(Stranger, "غَريب"), carrierReady: false));
        Assert.Equal(DealShipAuthorization.DealNotCash, Code(mixed, carrierReady: false));
    }

    // ═══ ٢. الرَمزُ لِلمَتجَرِ الواحِدِ عَلى الاختِبارِ وَحدَه ═════════════════════════

    [Theory]
    [InlineData("staging", "RT-1", "theme-demo", "RT-1")]
    [InlineData(" Staging ", " RT-1 ", "theme-demo", "RT-1")]
    [InlineData("production", "RT-1", "theme-demo", null)]
    [InlineData("", "RT-1", "theme-demo", null)]
    [InlineData("staging", "", "theme-demo", null)]
    [InlineData("staging", "RT-1", "ashare", null)]
    [InlineData("staging", "RT-1", "Theme-Demo", null)]
    public void The_vendor_token_resolves_for_theme_demo_on_staging_only(
        string environment, string token, string slug, string? expected)
        => Assert.Equal(expected, DealShipping.VendorTokenFor(
            new OtoOptions { Environment = environment, RefreshToken = token }, slug));

    // ═══ ٣. المُسَوَّدَةُ والرَوابِط — دَوالُّ نَقِيَّة ═══════════════════════════════

    [Fact]
    public void The_draft_is_cash_on_delivery_for_the_deal_amount_to_the_buyer_at_the_vendor_city()
    {
        var deal = Ready();
        var draft = DealShipping.DraftFor(deal, "  Riyadh ");

        Assert.Equal(deal.Id.ToString("N"), draft.OrderId);
        Assert.Equal(OtoClient.CashOnDelivery, draft.PaymentMethod);
        Assert.Equal(150m, draft.Amount);
        Assert.Equal(150m, draft.AmountDue);
        Assert.Equal("SAR", draft.Currency);
        Assert.Equal("سِلعَة", draft.ItemDescription);
        Assert.Equal(new OtoCustomer("مُشتَرٍ", "0500000000", "حَيُّ المِثال، شارِعُ الاختِبار", "Riyadh", "SA"), draft.Customer);
    }

    [Theory]
    [InlineData("https://app.tryoto.com/print/awb?enc=y", true)]
    [InlineData("http://app.tryoto.com/print/awb?enc=y", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("www.example.com", false)]
    [InlineData("", false)]
    public void Only_absolute_https_links_are_kept_or_shown(string url, bool kept)
    {
        Assert.Equal(kept, DealShipping.IsHttps(url));
        var deal = With(d => { d.Refs[DealShipping.LabelRef] = url; d.Refs[DealShipping.TrackingRef] = url; });
        var (label, tracking) = DealShipping.LinksOf(deal);
        Assert.Equal(kept ? url : null, label);
        Assert.Equal(kept ? url : null, tracking);
    }

    // ═══ ٤. المَسارُ كامِلاً — عالَمُ الوَثائِقِ ووَثيقَةُ OTO ════════════════════════════

    /// <summary>عالَمُ الشَحن — <c>internal</c> لِأَنّ <c>OtoOrderStatusTests</c> يَبني عَلَيه وارِدَه: نُسخَتانِ مِن أَداةِ
    /// قِياسٍ تَنجَرِفان. <b>و<c>Vault</c> و<c>Providers</c> مُنذُ ‏2026-10-12</b> (تَيّارُ S8، ‏ADR-033 الخُطوَة 7): خِزانَةُ العالَمِ
    /// ومَداخِلُ بائِعيه — لِيُقرَأَ ما خُتِمَ ويُختَمَ ما يُضافُ بِالخِزانَةِ نَفسِها.</summary>
    internal sealed record World(DocWorld Docs, DealsService Deals, DealShipping Shipping, OtoRouteHandler Oto, Guid Id,
        ProviderVault Vault, TenantProviderService Providers);

    // ─── مَدخَلُ البائِعِ في العالَم (تَيّارُ S8، ‏2026-10-12؛ ‏ADR-033 الخُطوَة 7) ─────────────────────────
    //
    // الرَمزُ صارَ رَمزَ بائِعِ الصَفقَة: مَدخَلُه `delivery:{listing_owner}` بِرَمزِ تَحديثٍ وسِرِّ وارِدٍ مَختومَينِ بِخِزانَةٍ حَقيقِيَّةٍ
    // ومِفتاحِ اختِبارٍ عَشوائِيٍّ لِكُلِّ عالَم. ورَمزُ البائِعِ غَيرُ رَمزِ التَهيئَة — فَيُقاسُ في جِسمِ طَلَبِ الرَمزِ أَيُّهُما طُلِبَ بِه.

    /// <summary>رَمزُ تَحديثِ البائِعِ في مَدخَلِه.</summary>
    internal const string VendorToken = "RT-vendor-bbbb";

    /// <summary>رَمزُ التَهيئَةِ الاحتِياطيُّ لِمَتجَرِ العَرض — كَما كانَ في هذا العالَمِ قَبلَ الخُطوَة 7.</summary>
    internal const string ConfigToken = "RT-theme-demo";

    /// <summary>سِرُّ وارِدِ البائِعِ في مَدخَلِه — بِه تُوَقَّعُ إشعاراتُ الاختِبار (<c>OtoOrderStatusTests.NoticeJson</c>).</summary>
    internal const string WebhookSecret = "whsec-test-vendor-bbbb";

    /// <summary>ساعَةُ العالَم: خَتمُ مِثالِ الوَثيقَةِ نَفسُه («‏"timestamp": "1595941360328"» في قِسمِ «Webhook»)، فَإشعارُ الاختِبارِ
    /// يَحمِلُ خَتمَ الوَثيقَةِ بِحَرفِه ويَقَعُ في النافِذَة.</summary>
    internal static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1595941360328);

    internal static ProviderVault NewVault()
        => ProviderVault.FromKek(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

    /// <summary>مَدخَلُ بائِعٍ بِقيَمٍ مَختومَةٍ بِسِياقِ <c>tenant|delivery|field|listing_owner</c> — كَما تَكتُبُه خِدمَةُ السَطح.
    /// و<paramref name="secret"/> <c>null</c> يُسقِطُ سِرَّ الوارِد (تَسجيلٌ لَم يَنجَح بَعد).</summary>
    internal static TenantProviderBinding VendorEntry(ProviderVault vault, string tenant, Guid owner,
        string token = VendorToken, string? secret = WebhookSecret, string status = TenantProviderBinding.StatusActive)
    {
        var refresh = VendorShippingSurface.RefreshField!;
        var webhook = VendorShippingSurface.WebhookField!;
        var values = new Dictionary<string, StoredValue>(StringComparer.Ordinal)
        {
            [refresh] = StoredValue.Sealed(vault, CredentialKinds.SecretKey, token, VendorShippingSurface.AadFor(tenant, refresh, owner)),
        };
        if (secret is not null)
            values[webhook] = StoredValue.Sealed(vault, CredentialKinds.IssuedSecret, secret, VendorShippingSurface.AadFor(tenant, webhook, owner));
        return new TenantProviderBinding
        {
            Id = TenantProviderBinding.VendorEntryId(ProviderCapabilities.Delivery, owner),
            Slug = ProviderCapabilities.Delivery,
            TenantSlug = tenant,
            ProviderSlug = VendorShippingSurface.Definition!.Slug,
            Status = status,
            Values = values,
            BoundBy = owner.ToString("D"),
            BoundAt = DateTime.UtcNow,
            WebhookId = secret is null ? null : "59",
        };
    }

    /// <summary>
    /// <para>صَفقَةُ نَقدٍ عِندَ «تأكيد». و<paramref name="vendorEntry"/> (‏2026-10-12): افتِراضُه <c>true</c> — لِبائِعِها مَدخَلٌ
    /// مَختومٌ فَيُشحَنُ بِرَمزِه ويُتَحَقَّقُ مِن وارِدِه بِسِرِّه؛ و<c>false</c> يُبقي العالَمَ كَما كانَ قَبلَ الخُطوَة 7: رَمزُ التَهيئَةِ
    /// الاحتِياطيُّ وَحدَه بِلا سِرّ.</para>
    /// </summary>
    internal static async Task<World> ConfirmedCashDeal(string? environment = OtoEnvironment.Staging, bool vendorEntry = true)
    {
        var docs = new DocWorld();
        var deals = new DealsService(docs.Store, new ForbiddenPaymentProvider());
        var deal = await deals.StartAsync(Slug, "marketplace", Buyer, "مُشتَرٍ", null, "سِلعَة", 150m, new()
        {
            [CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.CashOnDelivery,
            [Deal.DeliveryAddressAttribute] = "حَيُّ المِثال، شارِعُ الاختِبار",
            [Deal.DeliveryPhoneAttribute] = "0500000000",
        });
        await deals.AttachRefAsync(Slug, deal.Id, DealsService.ListingOwnerRef, Seller.ToString());
        await deals.BindListingOwnerAsync(Slug, deal.Id, Seller.ToString());
        Assert.True((await deals.AcceptAsync(Slug, deal.Id, new DealAcceptor(Seller, "بائِع"))).Ok);
        Assert.True((await deals.AdvanceAsync(Slug, deal.Id, Seller, "بائِع")).Ok);
        Assert.Equal(DealStage.Confirmed, (await deals.LoadAsync(Slug, deal.Id))!.Stage);

        var vault = NewVault();
        var providers = new TenantProviderService(docs.Store);
        if (vendorEntry) docs.Put(VendorEntry(vault, Slug, Seller));

        var oto = new OtoRouteHandler();
        var options = Options.Create(new OtoOptions { Environment = environment ?? "", RefreshToken = ConfigToken });
        var client = new OtoClient(new HttpClient(oto), options, new OtoTokenCache(), NullLogger<OtoClient>.Instance);
        var shipping = new DealShipping(deals, client, options, null, providers, vault, new FixedClock(Now));
        return new World(docs, deals, shipping, oto, deal.Id, vault, providers);
    }

    [Fact]
    public async Task Shipping_creates_the_order_writes_both_ids_and_moves_the_cash_deal_to_Shipping_as_the_vendor()
    {
        var w = await ConfirmedCashDeal();

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.True(res.Ok, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Equal("https://app.tryoto.com/print/awb?enc=y", deal.Refs[DealShipping.LabelRef]);
        Assert.Equal("https://app.tryoto.com/otoflex-tracking?enc=x", deal.Refs[DealShipping.TrackingRef]);

        // الانتِقالُ بِالبائِعِ مِن المُحَرِّكِ نَفسِه — سَطرُ `advanced` واحِدٌ إلى الشَحن، فاعِلُه البائِع.
        var shipped = Assert.Single(deal.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.Equal(Seller, shipped.ActorId);
        Assert.Equal(DealStage.Confirmed, shipped.StageBefore);

        // وما أُرسِلَ إلى OTO: طَلَبٌ واحِدٌ بِشُحنَتِه ومَبلَغِ التَحصيل، ثُمَّ حالُه بِمُعَرِّفِنا.
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(w.Id.ToString("N"), OtoRouteHandler.OrderIdIn(
            Assert.Single(w.Oto.Calls, c => c.Path == OtoClient.OrderStatusPath).Body));
        var body = JsonDocument.Parse(w.Oto.Calls.Single(c => c.Path == OtoClient.CreateOrderPath).Body!).RootElement;
        Assert.True(body.GetProperty("createShipment").GetBoolean());
        Assert.Equal("cod", body.GetProperty("payment_method").GetString());
        Assert.Equal(150m, body.GetProperty("amount_due").GetDecimal());
        Assert.Equal("Riyadh", body.GetProperty("customer").GetProperty("city").GetString());
    }

    // ═══ ٤‑أ. «Create Order» طَلَبٌ لا شُحنَة — لا «شَحنَ» حَتّى تُثبِتَ OTO الشُحنَةَ وبوليصَتَها ═══════════════════
    //
    // مُراجَعَةُ تَيّارِ S7 (‏2026-10-12؛ تَوصيفُ «اليَوم» في 843badc): قِسمُ «Create Order» — «‏If you send the createShipment:
    // true parameter and the delivery company returns an error during shipment creation, you must register the shipmentError
    // webhook in order to receive and view the error details». فَتُسأَلُ OTO قَبلَ الانتِقال، ويُرَدُّ ما لا تُثبِتُه بِـ
    // `shipment_unconfirmed` والصَفقَةُ عِندَ خُطوَتِها بِمَرجِعَيها — والنَقرَةُ التالِيَةُ تَستَأنِفُ وتَسأَلُ مِن جَديد.

    /// <summary>
    /// <para><b>قُلِبَ بِاسمِه</b> — كانَ <c>Today_a_created_order_whose_shipment_OTO_has_not_created_moves_the_deal_to_Shipping_without_a_label</c>
    /// (‏<c>843badc</c>): «Create Order» يَنجَحُ بِـ<c>otoId</c>، و«Order Tracking» يُجيبُ <c>missingData</c> — «‏The order is
    /// missing required information to proceed with shipment creation» — بِلا <c>printAWBURL</c>. <b>والآن</b>: تُسأَلُ OTO
    /// والصَفقَةُ عِندَ <c>Confirmed</c>، ويُرَدُّ <c>shipment_unconfirmed</c>، والصَفقَةُ فَعّالَةٌ عِندَ خُطوَتِها بِمَرجِعَي طَلَبِها بِلا
    /// انتِقالٍ ولا بوليصَة — وبَوّابَةُ الاستِمارَةِ تُجيزُها مُستَأنَفَة (<see cref="DealShipping.IsPlaced"/>)، فَالصَفحَةُ تَرسُمُ
    /// «أَكمِل الشَّحن» بِلا مَدينَة.</para>
    /// </summary>
    [Fact]
    public async Task A_created_order_whose_shipment_OTO_has_not_created_stays_at_its_step_with_its_refs_and_answers_shipment_unconfirmed()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.OrderStatusPath] = body =>
            OtoRouteHandler.Tracking(OtoRouteHandler.OrderIdIn(body), status: "missingData", label: null);
        DealStage? stageWhenAsked = null;
        w.Oto.Before = path =>
        {
            if (path == OtoClient.OrderStatusPath) stageWhenAsked ??= w.Docs.Read<Deal>(w.Id.ToString())!.Stage;
        };

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.False(res.Ok);
        Assert.Equal(DealShipping.ShipmentUnconfirmed, res.Code);
        Assert.Equal(DealStage.Confirmed, stageWhenAsked);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (deal.Status, deal.Stage));
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Null(DealShipping.LinksOf(deal).Label);
        Assert.Null(DealShipping.LinksOf(deal).Tracking);
        Assert.DoesNotContain(deal.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.True(DealShipAuthorization.IsAllowed(deal, Vendor, carrierReady: true));
        Assert.True(DealShipping.IsPlaced(deal));
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>السالِبُ لِلرَمز</b>: شُحنَةٌ أُنشِئَت (<c>searchingDriver</c> — «‏Shipment created and waiting for delivery company
    /// to assign driver») بِبوليصَة — تُسأَلُ OTO والصَفقَةُ عِندَ <c>Confirmed</c> مَرَّةً واحِدَة، ثُمَّ تَخرُجُ إلى الشَحن،
    /// والبوليصَةُ مِن الجَوابِ نَفسِه لا مِن سُؤالٍ ثانٍ.</summary>
    [Fact]
    public async Task OTO_is_asked_about_the_shipment_before_the_deal_moves_and_the_label_comes_from_that_answer()
    {
        var w = await ConfirmedCashDeal();
        DealStage? stageWhenAsked = null;
        w.Oto.Before = path =>
        {
            if (path == OtoClient.OrderStatusPath) stageWhenAsked ??= w.Docs.Read<Deal>(w.Id.ToString())!.Stage;
        };

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.True(res.Ok, res.Code);
        Assert.Equal(DealStage.Confirmed, stageWhenAsked);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Equal("https://app.tryoto.com/print/awb?enc=y", DealShipping.LinksOf(deal).Label);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>كُلُّ حالٍ ذاهِبٍ مِن «‏List Of Statuses» يُثبِتُ الشُحنَةَ لِطَلَبِنا بِبوليصَة</b> — عَلى القائِمَةِ نَفسِها
    /// (<see cref="OtoClient.ShipmentStatuses"/>)، والعَدُّ يُقال (القاعِدَة ١٠).</summary>
    [Fact]
    public void Every_documented_forward_status_with_an_https_label_for_our_order_confirms_the_shipment()
    {
        var deal = Ready();
        var checkedStatuses = 0;
        foreach (var status in OtoClient.ShipmentStatuses)
        {
            Assert.True(DealShipping.ShipmentConfirmed(deal,
                new OtoOrderState(deal.Id.ToString("N"), "540789", status, "https://app.tryoto.com/print/awb?enc=y", null)), status);
            checkedStatuses++;
        }
        Assert.True(checkedStatuses == 18, $"أَداةٌ عَمياء: {checkedStatuses} حالاً (‏Creation 5 + Pickup 1 + Transit 11 + Delivery 1 = 18).");
    }

    /// <summary><b>حالٌ قَبلَ الشُحنَةِ أَو خارِجَها لا يُثبِتُها — ولَو بِبوليصَة</b>: صُفوفُ «Order Management» و«Warehouse
    /// Management» (طَلَبٌ بِلا شُحنَة)، والإلغاءُ والرُجوع، وحالٌ لا تَعرِفُه القائِمَة (<c>shipmentProcessing</c> مِن مِثالِ
    /// «Webhook»).</summary>
    [Theory]
    [InlineData("new")]
    [InlineData("missingData")]
    [InlineData("assignedToWarehouse")]
    [InlineData("packed")]
    [InlineData("canceled")]
    [InlineData("deleted")]
    [InlineData("shipmentCanceled")]
    [InlineData("returned")]
    [InlineData("informationUpdate")]
    [InlineData("shipmentProcessing")]
    public void A_status_before_or_outside_the_forward_shipment_does_not_confirm_it(string status)
    {
        var deal = Ready();
        Assert.False(DealShipping.ShipmentConfirmed(deal,
            new OtoOrderState(deal.Id.ToString("N"), "540789", status, "https://app.tryoto.com/print/awb?enc=y", null)));
    }

    /// <summary><b>وبِلا جَوابٍ، أَو لِطَلَبٍ آخَر، أَو بِلا بوليصَةٍ <c>https</c> — لا إثبات</b>؛ والمُوجَبُ الضابِطُ بِجِوارِها.</summary>
    [Fact]
    public void Without_an_answer_for_our_order_with_an_https_label_the_shipment_is_not_confirmed()
    {
        var deal = Ready();
        var ours = deal.Id.ToString("N");
        OtoOrderState State(string orderId, string? label) => new(orderId, "540789", "searchingDriver", label, null);

        Assert.True(DealShipping.ShipmentConfirmed(deal, State(ours, "https://app.tryoto.com/print/awb?enc=y")));
        Assert.False(DealShipping.ShipmentConfirmed(deal, null));
        Assert.False(DealShipping.ShipmentConfirmed(deal, State(ours, null)));
        Assert.False(DealShipping.ShipmentConfirmed(deal, State(ours, "http://app.tryoto.com/print/awb?enc=y")));
        Assert.False(DealShipping.ShipmentConfirmed(deal, State(ours, "javascript:alert(1)")));
        Assert.False(DealShipping.ShipmentConfirmed(deal, State("OID-23331-9749", "https://app.tryoto.com/print/awb?enc=y")));
        Assert.False(DealShipping.ShipmentConfirmed(deal, State(deal.Id.ToString(), "https://app.tryoto.com/print/awb?enc=y")));
    }

    /// <summary><b>«Order Tracking» لا يُجيبُ بَعدَ أَن أُنشِئَ الطَلَب</b> (‏503): لا يُعادُ <c>oto_unreachable</c> بَل
    /// <c>shipment_unconfirmed</c> — مَرجِعا الطَلَبِ مَكتوبانِ والصَفقَةُ عِندَ خُطوَتِها، فَالنَقرَةُ التالِيَةُ تَستَأنِف.</summary>
    [Fact]
    public async Task An_order_tracking_that_does_not_answer_after_the_order_was_created_answers_shipment_unconfirmed_and_keeps_the_refs()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.OrderStatusPath] = _ => OtoRouteHandler.Json(HttpStatusCode.ServiceUnavailable, "{}");

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(DealShipping.ShipmentUnconfirmed, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (deal.Status, deal.Stage));
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>الاستِئنافُ يَسأَلُ مِن جَديد</b>: نَقرَةٌ أولى تَلقى طَلَباً بِلا شُحنَة (<c>new</c>، بِلا بوليصَة) فَتُرَدّ؛ ونَقرَةٌ
    /// ثانِيَةٌ — بِلا مَدينَة، كَما تَرسُمُها الصَفحَةُ مُستَأنَفَة — تَلقى الشُحنَةَ قائِمَةً فَتُخرِجُ الصَفقَةَ إلى الشَحنِ بِبوليصَتِها،
    /// بِلا «Create Order» ثانٍ.</summary>
    [Fact]
    public async Task The_resume_asks_OTO_again_and_moves_once_the_shipment_and_its_label_exist()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.OrderStatusPath] = body =>
            OtoRouteHandler.Tracking(OtoRouteHandler.OrderIdIn(body), status: "new", label: null);

        var first = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");
        Assert.Equal(DealShipping.ShipmentUnconfirmed, first.Code);
        Assert.Equal(DealStage.Confirmed, (await w.Deals.LoadAsync(Slug, w.Id))!.Stage);

        w.Oto.Routes[OtoClient.OrderStatusPath] = body => OtoRouteHandler.Tracking(OtoRouteHandler.OrderIdIn(body));
        var again = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, city: null);

        Assert.True(again.Ok, again.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Equal("https://app.tryoto.com/print/awb?enc=y", DealShipping.LinksOf(deal).Label);
        Assert.Single(deal.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(2, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary>
    /// <para><b>قُلِبَ بِاسمِه</b> — كانَ <c>Today_a_resume_on_an_order_OTO_holds_in_a_terminal_state_answers_shipment_unconfirmed_every_click_and_the_door_stays</c>
    /// (‏<c>d1a6b83</c>): الحالاتُ الأَربَعُ النِهائِيَّةُ في «List Of Statuses» (‏ADR-033 §٧‑ح‑٣‑١) كانَت تُجابُ <c>shipment_unconfirmed</c> كُلَّ نَقرَةٍ والبابُ
    /// مَرسوم. <b>والآن</b> (مُراجَعَةُ المَوجَة 3a، تَيّارُ S8، ‏2026-10-12): النَقرَةُ الأولى تَسأَلُ OTO فَتُجابُ <c>oto_order_closed</c> ويُكتَبُ الحالُ في
    /// <c>oto_closed_status</c>، والثانِيَةُ تُرَدُّ عِندَ البَوّابَةِ بِلا سُؤالٍ — والبَوّابَةُ الَّتي تَرسُمُ بِها الصَفحَةُ البابَ تَرُدُّه.</para>
    /// </summary>
    [Theory]
    [InlineData("canceled")]
    [InlineData("deleted")]
    [InlineData("returned")]
    [InlineData("shipmentCanceled")]
    public async Task A_resume_on_an_order_OTO_holds_in_a_terminal_state_answers_oto_order_closed_writes_the_status_and_hides_the_door(string status)
    {
        var w = await ConfirmedCashDeal();
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OrderRef, w.Id.ToString("N"));
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OtoIdRef, "540789");
        w.Oto.Routes[OtoClient.OrderStatusPath] = body =>
            OtoRouteHandler.Tracking(OtoRouteHandler.OrderIdIn(body), status: status, label: null);

        var first = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, city: null);
        var second = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, city: null);

        Assert.Equal(DealShipAuthorization.OrderClosedAtOto, first.Code);
        Assert.Equal(status, first.OtoStatus);
        Assert.Equal(DealShipAuthorization.OrderClosedAtOto, second.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (deal.Status, deal.Stage));
        Assert.Equal(status, deal.Refs[DealShipping.ClosedRef]);
        Assert.True(DealShipping.ClosedAtOto(deal));
        Assert.False(DealShipAuthorization.IsAllowed(deal, Vendor, carrierReady: true));   // الصَفحَةُ لا تَرسُمُ «أَكمِل الشَّحن»
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.OrderStatusPath));                         // الثانِيَةُ لا تَسأَلُ OTO
    }

    /// <summary><b>والسالِبُ الخِدمِيّ</b>: حالٌ غَيرُ نِهائِيٍّ (<c>missingData</c>) يُجابُ <c>shipment_unconfirmed</c> كَما كان ولا يُكتَبُ حال؛
    /// وحالٌ نِهائِيٌّ لِطَلَبٍ غَيرِ طَلَبِنا لا يُغلِقُ صَفقَتَنا.</summary>
    [Theory]
    [InlineData("missingData", null)]
    [InlineData("canceled", "OID-23331-9749")]
    public async Task A_resume_that_is_not_our_terminal_order_neither_closes_nor_writes_a_status(string status, string? otherOrderId)
    {
        var w = await ConfirmedCashDeal();
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OrderRef, w.Id.ToString("N"));
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OtoIdRef, "540789");
        w.Oto.Routes[OtoClient.OrderStatusPath] = body =>
            OtoRouteHandler.Tracking(otherOrderId ?? OtoRouteHandler.OrderIdIn(body), status: status, label: null);

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, city: null);

        Assert.Equal(DealShipping.ShipmentUnconfirmed, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.False(deal.Refs.ContainsKey(DealShipping.ClosedRef));
        Assert.True(DealShipAuthorization.IsAllowed(deal, Vendor, carrierReady: true));
    }

    /// <summary><b>اللوغُ يَحمِلُ كَلِمَةَ حالِ OTO وَحدَها</b> (مُراجَعَةُ المَوجَة 3a، ‏2026-10-12): سَطرُ الرَفضِ بَعدَ سُؤالِها يَقولُ الرَمزَ والحال،
    /// ولا يَحمِلُ رَمزَ التَحديثِ ولا رَمزَ الوُصول.</summary>
    [Fact]
    public async Task The_refusal_after_asking_OTO_logs_the_status_word_and_never_a_token()
    {
        var w = await ConfirmedCashDeal();
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OrderRef, w.Id.ToString("N"));
        w.Oto.Routes[OtoClient.OrderStatusPath] = body =>
            OtoRouteHandler.Tracking(OtoRouteHandler.OrderIdIn(body), status: "canceled", label: null);
        var log = new ShipCapturingLogger();
        var options = Options.Create(new OtoOptions { Environment = OtoEnvironment.Staging, RefreshToken = "RT-theme-demo" });
        var shipping = new DealShipping(w.Deals,
            new OtoClient(new HttpClient(w.Oto), options, new OtoTokenCache(), NullLogger<OtoClient>.Instance), options, log);

        await shipping.ShipAsync(Slug, w.Id, Vendor, city: null);

        var line = Assert.Single(log.Lines);
        Assert.Contains(DealShipAuthorization.OrderClosedAtOto, line, StringComparison.Ordinal);
        Assert.Contains("canceled", line, StringComparison.Ordinal);
        Assert.DoesNotContain("RT-theme-demo", line, StringComparison.Ordinal);
        Assert.DoesNotContain("ACCESS-1", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_at_the_gate_sends_nothing_to_OTO_and_writes_nothing()
    {
        var w = await ConfirmedCashDeal();
        var stored = w.Docs.Stored.Count;
        var saves = w.Docs.SaveCalls;

        var stranger = await w.Shipping.ShipAsync(Slug, w.Id, new DealShipper(Stranger, "غَريب"), "Riyadh");
        var noCity   = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, " ");

        Assert.Equal(DealShipAuthorization.ActorNotShipper, stranger.Code);
        Assert.Equal(DealShipAuthorization.DeliveryCityMissing, noCity.Code);
        Assert.Empty(w.Oto.Calls);
        Assert.Equal(stored, w.Docs.Stored.Count);
        Assert.Equal(saves, w.Docs.SaveCalls);
    }

    /// <summary>بِلا بيئَةٍ مَفتوحَةٍ لا رَمزَ يُحَلّ — فَلا نِداءَ ولا كِتابَة (والاستِمارَةُ لا تُرسَمُ أَصلاً).</summary>
    [Fact]
    public async Task Without_an_open_environment_the_carrier_is_unavailable_and_nothing_leaves()
    {
        var w = await ConfirmedCashDeal(environment: OtoEnvironment.Production);
        // كانَ `CarrierReady(Slug)` — رَمزُ التَهيئَةِ لِلمَتجَر؛ والسُؤالُ صارَ لِبائِعِ الصَفقَة (تَيّارُ S8، ‏2026-10-12)، والجَوابُ هُوَ هُوَ.
        Assert.False(await w.Shipping.CarrierReadyForAsync(Slug, await w.Deals.LoadAsync(Slug, w.Id)));

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(DealShipAuthorization.CarrierUnavailable, res.Code);
        Assert.Empty(w.Oto.Calls);
    }

    [Fact]
    public async Task An_OTO_refusal_returns_its_code_and_writes_nothing_on_the_deal()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.CreateOrderPath] = _ => OtoRouteHandler.Json(HttpStatusCode.BadRequest,
            "{\"success\":false,\"otoErrorCode\":\"OTO1006\",\"otoErrorMessage\":\"Credit is not enough\"}");
        // ولا طَلَبَ بِمُعَرِّفِنا عِندَها — «‏OTO1002 — The order ID does not exist».
        w.Oto.Routes[OtoClient.OrderStatusPath] = _ => OtoRouteHandler.Json(HttpStatusCode.BadRequest,
            "{\"success\":false,\"otoErrorCode\":\"OTO1002\",\"otoErrorMessage\":\"The order ID does not exist\"}");
        var saves = w.Docs.SaveCalls;

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(OtoFailures.Refused, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Confirmed, deal.Stage);
        Assert.False(deal.Refs.ContainsKey(DealShipping.OrderRef));
        Assert.Equal(saves, w.Docs.SaveCalls);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>رَدٌّ ضاعَ بَعدَ أَن أُنشِئَ الطَلَب</b> (‏500 أَو مُهلَة)، <b>وإعادَةٌ لَقِيَت «‏OTO1063 — Order Id is
    /// already exist»</b>: الطَلَبُ هُناكَ بِمُعَرِّفِنا، فَيُتَبَنّى مِن «Order Tracking» — يُكتَبُ مَرجِعاه وتَخرُجُ
    /// الصَفقَةُ إلى الشَحن — ولا يُنشَأُ ثانٍ. وبِلا تَبَنٍّ لا تُكتَبُ مَراجِعُ أَبَداً.</summary>
    [Theory]
    [InlineData(500, "{}")]
    [InlineData(400, "{\"success\":false,\"otoErrorCode\":\"OTO1063\",\"otoErrorMessage\":\"Order Id is already exist\"}")]
    public async Task An_order_OTO_already_holds_under_our_id_is_adopted_not_recreated(int status, string body)
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.CreateOrderPath] = _ => OtoRouteHandler.Json((HttpStatusCode)status, body);

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.True(res.Ok, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.All(w.Oto.Calls.Where(c => c.Path == OtoClient.OrderStatusPath),
            c => Assert.Equal(w.Id.ToString("N"), OtoRouteHandler.OrderIdIn(c.Body)));
    }

    /// <summary>ولا يُتَبَنّى إلّا مُعَرِّفُنا: جَوابُ «Order Tracking» لِطَلَبٍ آخَرَ لا يُكتَبُ — يَبقى فَشَلُ
    /// الإنشاءِ بِرَمزِه.</summary>
    [Fact]
    public async Task An_order_tracking_answer_for_another_order_id_is_not_adopted()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.CreateOrderPath] = _ => OtoRouteHandler.Json(HttpStatusCode.InternalServerError, "{}");
        w.Oto.Routes[OtoClient.OrderStatusPath] = _ => OtoRouteHandler.Tracking("OID-23331-9749", "30514281");
        var saves = w.Docs.SaveCalls;

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(OtoFailures.Unreachable, res.Code);
        Assert.Equal(DealStage.Confirmed, (await w.Deals.LoadAsync(Slug, w.Id))!.Stage);
        Assert.Equal(saves, w.Docs.SaveCalls);
    }

    /// <summary>ولا سُؤالَ حَيثُ لَم يَبلُغ الطَلَبُ OTO: رَمزٌ مَرفوضٌ يُرَدُّ بِرَمزِه ولا يُسأَلُ عَن طَلَب.</summary>
    [Fact]
    public async Task A_refused_token_neither_creates_nor_asks_order_tracking()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.RefreshTokenPath] = _ => OtoRouteHandler.Json(HttpStatusCode.BadRequest,
            "{\"success\":false}");

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(OtoFailures.TokenRefused, res.Code);
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>وعُطلُ خادِمِ الرَمزِ «لا جَواب» لا «رَمزٌ مَرفوض»</b> (مُراجَعَةُ المَوجَة 3a، تَيّارُ S8، ‏2026-10-12): يَمُرُّ إلى سُؤالِ
    /// التَبَنّي، وسُؤالُه يَرتَدُّ عِندَ الرَمزِ نَفسِه — فَلا «Create Order» ولا «Order Tracking» يَبلُغُ OTO، ولا يُكتَبُ شَيء،
    /// والرَمزُ الَّذي يَصِلُ الصَفحَةَ «أَعِد المُحاوَلَة» لا «رَفَضَت OTO رَمزَ حِسابِ الشَّحن».</summary>
    [Fact]
    public async Task A_5xx_from_the_token_endpoint_answers_unreachable_and_neither_creates_nor_asks_order_tracking()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.RefreshTokenPath] = _ => OtoRouteHandler.Json(HttpStatusCode.ServiceUnavailable, "<html/>");
        var saves = w.Docs.SaveCalls;

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(OtoFailures.Unreachable, res.Code);
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.OrderStatusPath));
        Assert.Equal(saves, w.Docs.SaveCalls);
        Assert.Equal(DealStage.Confirmed, (await w.Deals.LoadAsync(Slug, w.Id))!.Stage);
    }

    /// <summary><b>الإعادَةُ تَستَأنِف</b>: مُحاوَلَةٌ سابِقَةٌ كَتَبَت مَرجِعَي الطَلَبِ ولَم يَقَع انتِقالُها (رُدَّ
    /// بِـ<c>deal_changed_meanwhile</c> ونَصُّه «أَعِد المُحاوَلَة») — فَالإعادَةُ تُخرِجُها إلى الشَحنِ بِلا «Create
    /// Order» ثانٍ ولا مَدينَة، وتَجلِبُ رابِطَيه بِالمُعَرِّفِ المَكتوب.</summary>
    [Fact]
    public async Task A_retry_after_a_refused_advance_resumes_without_a_second_order()
    {
        var w = await ConfirmedCashDeal();
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OrderRef, w.Id.ToString("N"));
        await w.Deals.AttachRefAsync(Slug, w.Id, DealShipping.OtoIdRef, "540789");

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, city: null);

        Assert.True(res.Ok, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal("https://app.tryoto.com/print/awb?enc=y", deal.Refs[DealShipping.LabelRef]);
        Assert.Equal(w.Id.ToString("N"), OtoRouteHandler.OrderIdIn(
            Assert.Single(w.Oto.Calls, c => c.Path == OtoClient.OrderStatusPath).Body));
    }

    /// <summary><b>إلغاءُ المُشتَري أَثناءَ نِداءِ OTO</b>: الطَلَبُ أُنشِئَ هُناكَ فَيُكتَبُ مَرجِعُه (لا بوليصَةَ
    /// ثانِيَة)، والانتِقالُ يُرَدُّ بِـ<c>deal_changed_meanwhile</c> — الصَفقَةُ مُلغاةٌ عِندَ <c>Confirmed</c>.</summary>
    [Fact]
    public async Task A_cancel_during_the_OTO_call_keeps_the_order_refs_and_does_not_move_the_deal()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Before = path =>
        {
            if (path != OtoClient.CreateOrderPath) return;
            var d = w.Docs.Read<Deal>(w.Id.ToString())!;
            d.Status = DealStatus.Cancelled;
        };

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.False(res.Ok);
        Assert.Equal(DealsService.ChangedMeanwhile, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStatus.Cancelled, deal.Status);
        Assert.Equal(DealStage.Confirmed, deal.Stage);
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>شَحنٌ يَدَوِيٌّ أَثناءَ نِداءِ OTO لا يُحَرِّكُها مَرَّتَين</b>: أَعلَنَ البائِعُ «شَحن» بِزِرِّ
    /// <c>/advance</c> بَينَ القِراءَةِ والانتِقال — فَالانتِقالُ مِن <c>Confirmed</c> يُرَدُّ ولا تَمضي إلى «تَسليم».</summary>
    [Fact]
    public async Task A_manual_ship_during_the_OTO_call_is_not_advanced_a_second_time()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Before = path =>
        {
            if (path == OtoClient.CreateOrderPath)
                Assert.True(w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع").GetAwaiter().GetResult().Ok);
        };

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(DealsService.ChangedMeanwhile, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Single(deal.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.DoesNotContain(deal.Timeline, e => e.StageAfter == DealStage.Delivered);
    }

    // ═══ ٤‑ب. كِتابَةٌ تَسبِقُ حِفظَ مَرجِعِ الطَلَب — يُعادُ الإلحاقُ ولا يَضيع (‏ADR-036 §٧ و§١٠) ═══════════════
    //
    // ‏2026-10-12، إلحاقُ المُنَسِّقِ (٢) عَلى P1-6: «تَخزينُ رَقمِ طَلَبِ OTO أَو رابِطِ البوليصَةِ في `Deal.Refs` قَد يَضيعُ
    // صامِتاً». الطَلَبُ أُنشِئَ عِندَ OTO قَبلَ أَن يُكتَبَ مَرجِعُه، فَمَرجِعٌ يَضيعُ = طَلَبٌ هُناكَ لا تَعرِفُه الصَفقَة. وإلحاقُه
    // بِـ`AttachRefAsync` الَّتي يُعادُ تَطبيقُها عِندَ التَعارُضِ مُنذُ ‏ADR-036 §٧ — وهذِه الصُفوفُ تَقيسُه عَلى مَسارِ `/ship` نَفسِه:
    // كاتِبٌ آخَرُ يَحفَظُ بَينَ تَحميلِ إلحاقِ `oto_order_id` وحِفظِه، ثُمَّ يُرَدُّ الحِفظُ كَما يَرُدُّه Marten (الخُطّافُ نَفسُه
    // الَّذي تَقيسُ بِه صُفوفُ الوارِد — مُسَلَّحاً عِندَ «Create Order»). والبُرهانُ الحَيُّ عَلى Postgres في آخِرِ المِلَفّ.

    /// <summary><b>المُوجَب</b>: كِتابَةٌ لا تَمَسُّ الشَحنَ (مَرجِعٌ يُلحَق) تَغلِبُ حِفظَ مَرجِعِ الطَلَب — فَيُعادُ الإلحاقُ عَلى ما
    /// كُتِب: تَبقى الكِتابَتان، ويُكتَبُ مَرجِعُ الطَلَبِ مَرَّةً، وتَخرُجُ الصَفقَةُ إلى الشَحنِ بِلا طَلَبٍ ثانٍ.</summary>
    [Fact]
    public async Task A_write_that_wins_the_save_of_the_order_ref_is_kept_and_the_ref_is_re_applied_so_the_deal_ships()
    {
        var w = await ConfirmedCashDeal();
        var conflicts = OtoOrderStatusTests.OthersWinTheSave(w,
            () => w.Deals.AttachRefAsync(Slug, w.Id, "probe_note", "1"), armAt: OtoClient.CreateOrderPath);

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(1, conflicts());
        Assert.True(res.Ok, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Shipping), (deal.Status, deal.Stage));
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Equal("1", deal.Refs["probe_note"]);
        Assert.Single(deal.Timeline, e => e.Action == "note" && e.Note == $"attach {DealShipping.OrderRef}={w.Id:N}");
        Assert.Single(deal.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
    }

    /// <summary><b>السالِب</b>: إلغاءُ المُشتَري يَغلِبُ حِفظَ مَرجِعِ الطَلَب — فَيُعادُ الإلحاقُ عَلى الصَفقَةِ المُلغاة: المَرجِعُ
    /// قائِمٌ (طَلَبٌ عِندَ OTO تَعرِفُه الصَفقَةُ فَيُلغى مِن لَوحَةِ البائِع)، والانتِقالُ يُرَدُّ بِـ<c>deal_changed_meanwhile</c>،
    /// ولا يُسأَلُ «Order Tracking».</summary>
    [Fact]
    public async Task A_cancel_that_wins_the_save_of_the_order_ref_keeps_the_ref_on_the_cancelled_deal_and_moves_nothing()
    {
        var w = await ConfirmedCashDeal();
        var conflicts = OtoOrderStatusTests.OthersWinTheSave(w, async () =>
            Assert.True((await w.Deals.CancelAsync(Slug, w.Id,
                new DealCanceller(Buyer, "مُشتَرٍ", IsStoreAdmin: false), "عَدَلتُ")).Ok),
            armAt: OtoClient.CreateOrderPath);

        var res = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.Equal(1, conflicts());
        Assert.False(res.Ok);
        Assert.Equal(DealsService.ChangedMeanwhile, res.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Cancelled, DealStage.Confirmed), (deal.Status, deal.Stage));
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Single(deal.Timeline, e => e.Action == "note" && e.Note == $"attach {DealShipping.OrderRef}={w.Id:N}");
        Assert.DoesNotContain(deal.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.Equal(1, w.Oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(0, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>والحَدّ</b> (‏ADR-036 §٧‑٢): ثَلاثُ خَسائِرَ تَصعَدُ بِاستِثناءِ Marten نَفسِه — لا إسقاطٌ صامِتٌ ولا رابِعَة — ولا
    /// يُكتَبُ في الصَفقَةِ شَيء؛ <b>والطَلَبُ عِندَ OTO لا يَضيع</b>: النَقرَةُ التالِيَةُ تَلقى «‏OTO1063 — Order Id is already exist»
    /// فَتَتَبَنّاه مِن «Order Tracking» بِمُعَرِّفِنا (‏<see cref="An_order_OTO_already_holds_under_our_id_is_adopted_not_recreated"/>)
    /// وتُخرِجُ الصَفقَةَ إلى الشَحن.</summary>
    [Fact]
    public async Task Three_lost_saves_of_the_order_ref_surface_Martens_exception_and_the_next_click_adopts_the_order()
    {
        var w = await ConfirmedCashDeal();
        var conflicts = OtoOrderStatusTests.OthersWinTheSave(w, () => Task.CompletedTask,
            times: int.MaxValue, armAt: OtoClient.CreateOrderPath);
        var saves = w.Docs.SaveCalls;

        await Assert.ThrowsAsync<JasperFx.ConcurrencyException>(() => w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh"));

        Assert.Equal(3, conflicts());
        Assert.Equal(saves, w.Docs.SaveCalls);
        var lost = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Confirmed, lost.Stage);
        Assert.False(lost.Refs.ContainsKey(DealShipping.OrderRef));

        w.Docs.BeforeMember = null;
        w.Oto.Routes[OtoClient.CreateOrderPath] = _ => OtoRouteHandler.Json(HttpStatusCode.BadRequest,
            "{\"success\":false,\"otoErrorCode\":\"OTO1063\",\"otoErrorMessage\":\"Order Id is already exist\"}");

        var again = await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh");

        Assert.True(again.Ok, again.Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal(DealStage.Shipping, deal.Stage);
        Assert.Equal(w.Id.ToString("N"), deal.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", deal.Refs[DealShipping.OtoIdRef]);
        Assert.Equal(2, w.Oto.CallsTo(OtoClient.CreateOrderPath));
    }

    // ═══ ٤‑ج. الأَبوابُ العامَّةُ بَعدَ «لَم تُثبِت OTO الشُحنَة» — تَوصيفُ «اليَوم» ═════════════════════════════════
    //
    // مُراجَعَةُ تَيّارِ S7 الثانِيَة (‏2026-10-12؛ البَندُ الرَئيسِيُّ عَلى f7214a0/35b104a): بَعدَ أَن تُجيبَ `/ship` بِـ`shipment_unconfirmed`
    // تَبقى الصَفقَةُ `Confirmed` بِمَرجِعَي طَلَبِها (`IsPlaced`)، فَتَرسُمُ صَفحَتُها لِلبائِعِ بابَين: «أَكمِل الشَّحن» (`canShip`) و«تَأكيد: شَحن»
    // (`canAdvance` مِن `RequiredActorToLeave`). والثاني — ومَعَه المَسارُ الإداريُّ ونُقطَةُ الـAPI، وثَلاثَتُها `DealsService.AdvanceAsync`
    // بِلا شَرطٍ مِن OTO — يُخرِجُها إلى «شَحن» بِلا سُؤالِ OTO: الحالُ نَفسُها الَّتي وَصَفَها 843badc عَطَباً (لا بوليصَةَ ولا تَتَبُّع،
    // والطَلَبُ عِندَ OTO بِلا شُحنَة). تُثَبَّتُ الثَلاثَةُ هُنا قَبلَ قَلبِها (القاعِدَة ٣، عَلى سابِقَةِ 843badc/f7214a0).
    //
    // **وقُلِبَت بِأَسمائِها** (تَوصيفُها e52ba8f): `DealShipping.AwaitsCarrier` — تاليها «شَحن» وطَلَبُها عِندَ OTO — تَسأَلُها
    // `AdvanceAsync` عَلى الصَفقَةِ الَّتي سَتُكتَب، فَتَرُدُّ بِـ`deal_awaits_carrier` قَبلَ أَيِّ كِتابَةٍ ما لَم يَحمِل النِداءُ جَواباً مِن OTO
    // يُثبِتُ الشُحنَة (`ShipmentConfirmed` نَفسُها) — ولا يَحمِلُه إلّا `/ship`؛ والصَفحَةُ (`heldByCarrier`) و`AdminPathCanMove` تَقرَآنِها
    // فَلا يُرسَمُ زِرٌّ يُرَدّ، والـAPI ‏409 بِالرَمزِ نَفسِه.

    /// <summary>صَفقَةُ نَقدٍ رَدَّت عَلَيها <c>/ship</c> بِـ<c>shipment_unconfirmed</c>: «Create Order» نَجَحَ و«Order Tracking» يُجيبُ
    /// <c>missingData</c> بِلا <c>printAWBURL</c> — فَهي فَعّالَةٌ عِندَ <c>Confirmed</c> بِمَرجِعَي طَلَبِها.</summary>
    private static async Task<World> ShipmentUnconfirmedDeal()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.OrderStatusPath] = body =>
            OtoRouteHandler.Tracking(OtoRouteHandler.OrderIdIn(body), status: "missingData", label: null);
        Assert.Equal(DealShipping.ShipmentUnconfirmed, (await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh")).Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (deal.Status, deal.Stage));
        Assert.True(DealShipping.IsPlaced(deal));
        return w;
    }

    /// <summary>
    /// <para><b>قُلِبَ بِاسمِه</b> — كانَ <c>Today_after_shipment_unconfirmed_the_member_page_also_draws_the_generic_ship_button_and_it_moves_the_deal_without_a_label</c>
    /// (‏<c>e52ba8f</c>): الصَفحَةُ تَرسُمُ لِلبائِعِ «أَكمِل الشَّحن» و«تَأكيد: شَحن» مَعاً، ونِداءُ <c>/advance</c> بِحَرفِه يُخرِجُها إلى «شَحن»
    /// بِلا سُؤالِ OTO ولا بوليصَة. <b>والآن</b>: <c>heldByCarrier</c> (<see cref="DealShipping.AwaitsCarrier"/>) يَسبِقُ فَرعَ الزِرِّ العامِّ
    /// في الصَفحَة فَلا يُرسَمُ لِلبائِعِ إلّا «أَكمِل الشَّحن»؛ ونِداءُ <c>/advance</c> بِحَرفِه — طَلَبٌ مَصنوعٌ أَو صَفحَةٌ قَديمَة — يُرَدُّ
    /// بِـ<c>deal_awaits_carrier</c> قَبلَ أَيِّ كِتابَة، ولِلرَمزِ نَصٌّ في القامُوسِ يَبلُغُ الصَفحَةَ بِـ<c>?err=</c>.</para>
    /// </summary>
    [Fact]
    public async Task After_shipment_unconfirmed_the_member_page_draws_only_the_resume_and_the_generic_advance_is_refused_with_deal_awaits_carrier()
    {
        var w = await ShipmentUnconfirmedDeal();
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        var asked = w.Oto.CallsTo(OtoClient.OrderStatusPath);
        var saves = w.Docs.SaveCalls;

        // شُروطُ الصَفحَة: الاستِمارَةُ بِبَوّابَةِ `/ship`، والفاعِلُ فاعِلُ التالي، والخُطوَةُ عِندَ OTO — فَرعُها قَبلَ الزِرِّ العامّ.
        Assert.True(DealShipAuthorization.IsAllowed(deal, Vendor, carrierReady: true));
        Assert.Equal("counterparty", DealsPolicy.RequiredActorToLeave(deal));
        Assert.Equal(Seller, deal.CounterpartyId);
        Assert.True(DealShipping.AwaitsCarrier(deal));
        var page = WriteEndpointGuardTests.StripComments(WriteEndpointGuardTests.StripMarkupComments(DealPage()));
        Assert.Contains("heldByCarrier = DealShipping.AwaitsCarrier(deal);", page, StringComparison.Ordinal);
        var accept  = page.IndexOf("@if (deal.Stage == DealStage.Offered && isListingOwner && !isInitiator)", StringComparison.Ordinal);
        var held    = page.IndexOf("else if (canAdvance && heldByCarrier)", StringComparison.Ordinal);
        var generic = page.IndexOf("else if (canAdvance && nextStage is { } ns)", StringComparison.Ordinal);
        var waiting = page.IndexOf("else if (nextStage is { } waiting)", StringComparison.Ordinal);
        Assert.True(accept > 0 && held > accept && generic > held && waiting > generic,
            $"تَرتيبُ الفُروع: accept={accept} held={held} generic={generic} waiting={waiting}");
        // وفَرعُ الخُطوَةِ المَحجوزَةِ لا يَرسُمُ شَيئاً — لا استِمارَةَ ولا شَريطَ انتِظار.
        Assert.DoesNotContain("<", page[held..generic], StringComparison.Ordinal);

        var res = await w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع", "");

        Assert.False(res.Ok);
        Assert.Equal(DealShipping.DealAwaitsCarrier, res.Code);
        Assert.Equal("deals.detail.err_deal_awaits_carrier", DealRefusalTexts.KeyFor(res.Code));
        var after = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (after.Status, after.Stage));
        Assert.True(DealShipping.IsPlaced(after));
        Assert.Null(DealShipping.LinksOf(after).Label);
        Assert.Equal(saves, w.Docs.SaveCalls);
        Assert.Equal(asked, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary>
    /// <para><b>قُلِبَ بِاسمِه</b> — كانَ <c>Today_a_held_step_whose_resume_is_refused_still_tells_the_vendor_it_is_his_turn_with_a_cta_to_an_empty_action_area</c>
    /// (‏<c>2a77321</c>): طَلَبٌ عِندَ OTO والناقِلُ غائِب، أَو طَلَبٌ أَغلَقَته OTO — البِطاقَةُ تَقولُ لِلبائِعِ «دَورُكَ الآن» بِزِرٍّ إلى مِنطَقَةِ إجراءٍ
    /// فارِغَة. <b>والآن</b> (مُراجَعَةُ المَوجَة 3a، تَيّارُ S8، البَندُ A0 (x)، ‏2026-10-12؛ ‏ADR-033 §٧‑ل): <see cref="DealShipAuthorization.HeldRefusal"/>
    /// تُجيبُ بِرَمزِ البَوّابَةِ في الحالَين، فَلا تُرسَمُ البِطاقَةُ (<c>shipHeldKey is null</c> في شَرطِها) ويُرسَمُ نَصُّ الرَمزِ في مِنطَقَةِ
    /// الإجراءِ بَعدَ استِمارَةِ الشَحنِ لا داخِلَ فَرعِ الخُطوَةِ المَحجوزَة (وهو باقٍ بِلا وَسم)، ولا يُكَرَّرُ إن قالَه شَريطُ <c>?err=</c>.</para>
    /// </summary>
    [Fact]
    public void A_held_step_whose_resume_is_refused_draws_no_turn_card_and_the_gates_own_text_in_the_action_area()
    {
        var placed = With(d => d.Refs[DealShipping.OrderRef] = d.Id.ToString("N"));
        var closed = With(d => { d.Refs[DealShipping.OrderRef] = d.Id.ToString("N"); d.Refs[DealShipping.ClosedRef] = "canceled"; });
        var checkedStates = 0;
        foreach (var (deal, carrier, code) in new[]
                 {
                     (placed, false, DealShipAuthorization.CarrierUnavailable),
                     (closed, true, DealShipAuthorization.OrderClosedAtOto),
                 })
        {
            Assert.True(DealShipping.AwaitsCarrier(deal));
            Assert.True(DealsService.CanMove(deal, Seller));
            Assert.False(DealShipAuthorization.IsAllowed(deal, Vendor, carrier));
            Assert.Equal(code, DealShipAuthorization.HeldRefusal(deal, Vendor, carrier));
            Assert.NotNull(DealRefusalTexts.KeyFor(code));
            checkedStates++;
        }
        Assert.Equal(2, checkedStates);

        var page = WriteEndpointGuardTests.StripComments(WriteEndpointGuardTests.StripMarkupComments(DealPage()));
        // والناقِلُ ناقِلُ بائِعِ الصَفقَة (تَيّارُ S8، ‏2026-10-12): كانَ `Shipping.CarrierReady(Slug)`، وصارَ المُتَغَيِّرَ الواحِدَ الَّذي يَقرَؤُه
        // `canShip` و`shipHeldKey` مَعاً — فَالفاعِلُ والناقِلُ أَنفُسُهُما كَما كانا.
        // (‏2026-10-13، G5 (ix) — ولا يُعادُ حَرفٌ فَوقَه: والمُتَغَيِّرُ الواحِدُ صارَ جاهِزِيَّةَ الناقِلِ لِلناظِر — تَفُكُّ مَدخَلَ البائِعِ لِمَن تُجيزُه البَوّابَةُ
        // وَحدَه، فَمَدخَلٌ لا يَنفَكُّ لا بابَ لَه و`shipHeldKey` يَقولُ carrier_unavailable؛ `ShipDoorUnopenableEntryTests`.)
        Assert.Contains("var carrier = await Shipping.CarrierReadyForViewerAsync(Slug, deal, new DealShipper(uid, Auth.UserName ?? \"\"));", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Shipping.CarrierReadyForAsync(", page, StringComparison.Ordinal);
        Assert.Contains(
            "shipHeldKey = DealRefusalTexts.KeyFor(DealShipAuthorization.HeldRefusal(deal, new DealShipper(uid, Auth.UserName ?? \"\"), carrier));",
            page, StringComparison.Ordinal);
        // (‏2026-10-13، G5 (xv-g) — ولا يُعادُ حَرفٌ فَوقَه: صارَ لِلشَرطِ شَطرٌ ثالِث `&& !paymentMissing` — صَفقَةُ بِطاقَةٍ بِلا مَرجِعِ دَفعٍ لا بِطاقَةَ لَها
        // أَيضاً، `DealCardWithoutPaymentTests`؛ وشَطرُ الخُطوَةِ المَحجوزَةِ بِحَرفِه، والتَرتيبُ المَقيسُ أَدناه كَما كان.)
        var card = page.IndexOf("@if (deal.Status == DealStatus.Active && shipHeldKey is null && !paymentMissing)", StringComparison.Ordinal);
        var turn = page.IndexOf("var turn = Services.Ux.DealTurnView.For(deal, mySide);", StringComparison.Ordinal);
        var cta  = page.IndexOf("href=\"#deal-action\"", StringComparison.Ordinal);
        Assert.True(card > 0 && turn > card && cta > turn, $"البِطاقَة: {card}/{turn}/{cta}");

        var ship  = page.IndexOf("@if (canShip)", StringComparison.Ordinal);
        var alert = page.IndexOf("else if (shipHeldKey is { } held && held != DealRefusalTexts.KeyFor(Err))", StringComparison.Ordinal);
        var text  = page.IndexOf("<AcAlert Variant=\"warning\" Message=\"@L[held]\" />", StringComparison.Ordinal);
        var accept = page.IndexOf("@if (deal.Stage == DealStage.Offered && isListingOwner && !isInitiator)", StringComparison.Ordinal);
        Assert.True(ship > 0 && alert > ship && text > alert && accept > text, $"مِنطَقَةُ الإجراء: {ship}/{alert}/{text}/{accept}");

        var held    = page.IndexOf("else if (canAdvance && heldByCarrier)", StringComparison.Ordinal);
        var generic = page.IndexOf("else if (canAdvance && nextStage is { } ns)", StringComparison.Ordinal);
        Assert.True(held > 0 && generic > held, $"الفَرعان: {held}/{generic}");
        Assert.DoesNotContain("<", page[held..generic], StringComparison.Ordinal);
    }

    /// <summary><b><see cref="DealShipAuthorization.HeldRefusal"/> — مُوجَبٌ وسالِبٌ لِكُلِّ شَرط</b> (مُراجَعَةُ المَوجَة 3a، ‏2026-10-12): الرَمزانِ
    /// بِحَرفِ البَوّابَة؛ والسالِب: بابٌ مَفتوح، ولا طَلَب، والمُشتَري، والغَريب، وصَفقَةٌ مُلغاة، وصَفقَةٌ عِندَ «شَحن».</summary>
    [Fact]
    public void Held_refusal_positive_and_negative()
    {
        Deal Placed(Action<Deal>? more = null) => With(d =>
        {
            d.Refs[DealShipping.OrderRef] = d.Id.ToString("N");
            more?.Invoke(d);
        });

        Assert.Equal(DealShipAuthorization.CarrierUnavailable, DealShipAuthorization.HeldRefusal(Placed(), Vendor, carrierReady: false));
        Assert.Equal(DealShipAuthorization.OrderClosedAtOto,
            DealShipAuthorization.HeldRefusal(Placed(d => d.Refs[DealShipping.ClosedRef] = "returned"), Vendor, carrierReady: false));

        Assert.Null(DealShipAuthorization.HeldRefusal(Placed(), Vendor, carrierReady: true));                              // بابُها مَفتوح
        Assert.Null(DealShipAuthorization.HeldRefusal(Ready(), Vendor, carrierReady: false));                              // لا طَلَب
        Assert.Null(DealShipAuthorization.HeldRefusal(Placed(), new DealShipper(Buyer, "مُشتَرٍ"), carrierReady: false));   // المُشتَري يَنتَظِر
        Assert.Null(DealShipAuthorization.HeldRefusal(Placed(), new DealShipper(Stranger, "غَريب"), carrierReady: false));
        Assert.Null(DealShipAuthorization.HeldRefusal(Placed(d => d.Status = DealStatus.Cancelled), Vendor, carrierReady: false));
        Assert.Null(DealShipAuthorization.HeldRefusal(Placed(d => d.Stage = DealStage.Shipping), Vendor, carrierReady: false));
    }

    /// <summary><b>عَلى الشَبَكَةِ كُلِّها</b>: <see cref="DealShipAuthorization.HeldRefusal"/> تُجيبُ بِرَمزٍ حَيثُ تَصدُقُ <c>AwaitsCarrier</c>
    /// و<c>CanMove</c> والبَوّابَةُ تَرُدُّ — لا أَكثَرَ ولا أَقَلّ — ورَمزُها رَمزُ البَوّابَةِ بِحَرفِه ولَه نَصٌّ في القامُوس؛ ويُطبَعُ ما فُحِص (القاعِدَة ١٠).</summary>
    [Fact]
    public void Held_refusal_is_exactly_a_held_step_whose_resume_the_gate_refuses()
    {
        var checkedCases = 0;
        var byCode = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var stage in Enum.GetValues<DealStage>())
        foreach (var status in Enum.GetValues<DealStatus>())
        foreach (var pay in new[] { CheckoutPayMethods.CashOnDelivery, CheckoutPayMethods.Card, null })
        foreach (var placed in new[] { false, true })
        foreach (var closed in new[] { false, true })
        foreach (var carrier in new[] { false, true })
        foreach (var actor in new[] { Seller, Buyer, Stranger })
        {
            var deal = With(d =>
            {
                d.Stage = stage;
                d.Status = status;
                if (pay is null) d.Attributes.Remove(CheckoutPayMethods.AttributeKey);
                else d.Attributes[CheckoutPayMethods.AttributeKey] = pay;
                if (placed) d.Refs[DealShipping.OrderRef] = d.Id.ToString("N");
                if (closed) d.Refs[DealShipping.ClosedRef] = "canceled";
            });
            var by = new DealShipper(actor, "");
            var expected = DealShipping.AwaitsCarrier(deal) && DealsService.CanMove(deal, actor)
                ? DealShipAuthorization.Validate(deal, by, carrier)?.Code
                : null;
            var code = DealShipAuthorization.HeldRefusal(deal, by, carrier);
            Assert.Equal(expected, code);
            if (code is not null)
            {
                Assert.NotNull(DealRefusalTexts.KeyFor(code));
                byCode[code] = byCode.GetValueOrDefault(code) + 1;
            }
            checkedCases++;
        }
        var line = $"فُحِصَ {checkedCases} حالَة: خُطوَةٌ مَحجوزَةٌ بِلا بابٍ {byCode.Values.Sum()} — " +
                   string.Join("، ", byCode.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} {kv.Value}"));
        output.WriteLine(line);
        Assert.True(checkedCases >= 2000, $"أَداةٌ عَمياء: {checkedCases} حالَة (‏8 × 4 × 3 × 2 × 2 × 2 × 3 = 2304).");
        // البائِعُ وَحدَه، فَعّالَةً بِطَلَبٍ وتاليها «شَحن»: النَقدُ عِندَ Confirmed وPaid — بِلا ناقِلٍ وطَلَبٌ مَفتوح (2)، ومُغلَقٌ بِناقِلٍ وبِلاه (4)؛
        // وصَفقَةُ بِطاقَةٍ (أَو بِلا طَريقَة) عِندَ Paid بِطَلَبٍ عِندَ OTO — لا تَقَعُ (`/ship` تَرُدُّ غَيرَ النَقدِ قَبلَ OTO) والشَبَكَةُ تَصنَعُها —
        // رَمزُ البَوّابَةِ نَفسُه `deal_not_cash` (2 × 4 = 8).
        Assert.Equal(2, byCode.GetValueOrDefault(DealShipAuthorization.CarrierUnavailable));
        Assert.Equal(4, byCode.GetValueOrDefault(DealShipAuthorization.OrderClosedAtOto));
        Assert.Equal(8, byCode.GetValueOrDefault(DealShipAuthorization.DealNotCash));
        Assert.Equal(14, byCode.Values.Sum());
    }

    /// <summary><b>قُلِبَ بِاسمِه</b> — كانَ <c>Today_the_studio_admin_path_draws_and_moves_a_deal_whose_order_is_at_OTO_into_Shipping_without_a_label</c>
    /// (‏<c>e52ba8f</c>). <b>والآن</b>: <see cref="DealsService.AdminPathCanMove"/> تَرُدُّها — فَلا يَرسُمُ الاستوديو «→ شَحن» ولا تَكتُبُ
    /// نُقطَتُه — وتَسَلسُلُها (لَو بَلَغَه طَلَبٌ مَصنوع) يُرَدُّ بِـ<c>deal_awaits_carrier</c> بِلا كِتابَة.</summary>
    [Fact]
    public async Task The_studio_admin_path_neither_draws_nor_moves_a_deal_whose_order_is_at_OTO_into_Shipping()
    {
        var w = await ShipmentUnconfirmedDeal();
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        var asked = w.Oto.CallsTo(OtoClient.OrderStatusPath);
        var saves = w.Docs.SaveCalls;

        Assert.False(DealsService.AdminPathCanMove(deal, AppOwner));
        var res = await w.Deals.AdvanceAsync(Slug, w.Id, deal.CounterpartyId ?? AppOwner, "مالِك التَّطبيق (إداريّ)", "");

        Assert.False(res.Ok);
        Assert.Equal(DealShipping.DealAwaitsCarrier, res.Code);
        var after = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (after.Status, after.Stage));
        Assert.Equal(saves, w.Docs.SaveCalls);
        Assert.Equal(asked, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>قُلِبَ بِاسمِه</b> — كانَ <c>Today_the_API_advance_moves_a_deal_whose_order_is_at_OTO_into_Shipping_and_answers_200</c>
    /// (‏<c>e52ba8f</c>). <b>والآن</b>: <c>POST /api/v1/deals/{id}/advance</c> يُجيبُ ‏409 <c>deal_awaits_carrier</c> — الرَمزُ الثالِثَ عَشَرَ في
    /// <c>ApiErrorCatalog</c>، رَمزُ الخِدمَةِ بِحَرفِه — والصَفقَةُ عِندَ <c>Confirmed</c> بِلا كِتابَة.</summary>
    [Fact]
    public async Task The_API_advance_on_a_deal_whose_order_is_at_OTO_answers_409_deal_awaits_carrier_and_moves_nothing()
    {
        var w = await ShipmentUnconfirmedDeal();
        var asked = w.Oto.CallsTo(OtoClient.OrderStatusPath);
        var saves = w.Docs.SaveCalls;

        var outcome = DealApi.FromAdvance(await w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع", null));

        Assert.Equal(409, outcome.Status);
        Assert.Contains("\"deal_awaits_carrier\"", ApiJson.Serialize(outcome.Payload), StringComparison.Ordinal);
        var after = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.Equal((DealStatus.Active, DealStage.Confirmed), (after.Status, after.Stage));
        Assert.Equal(saves, w.Docs.SaveCalls);
        Assert.Equal(asked, w.Oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>الدالَّةُ النَقِيَّة — مُوجِبٌ وسالِب</b>: تَصدُقُ عَلى صَفقَةٍ تاليها «شَحن» ولَها <c>oto_order_id</c> (عِندَ <c>Confirmed</c>
    /// لِلنَقد، وعِندَ <c>Paid</c> لِصَفقَةٍ بَلَغَتها قَبلَ الإسقاط)، ولا تَصدُقُ بِلا طَلَب، ولا بِمَرجِعٍ فارِغٍ أَو بِرابِطِ بوليصَةٍ وَحدَه،
    /// ولا حَيثُ التالي غَيرُ «شَحن» (عِندَ <c>Shipping</c> و<c>Booked</c>، وبِطاقَةٌ عِندَ <c>Confirmed</c> تاليها <c>Paid</c>).</summary>
    [Fact]
    public void Awaits_carrier_positive_and_negative()
    {
        const string Ours = "0f8fad5bd9cb469fa165705ed7eb6e2a";
        Assert.True(DealShipping.AwaitsCarrier(With(d => d.Refs[DealShipping.OrderRef] = Ours)));
        Assert.True(DealShipping.AwaitsCarrier(With(d => { d.Refs[DealShipping.OrderRef] = Ours; d.Stage = DealStage.Paid; })));

        Assert.False(DealShipping.AwaitsCarrier(Ready()));
        Assert.False(DealShipping.AwaitsCarrier(With(d => d.Refs[DealShipping.OrderRef] = " ")));
        Assert.False(DealShipping.AwaitsCarrier(With(d => d.Refs[DealShipping.LabelRef] = "https://app.tryoto.com/print/awb?enc=y")));
        Assert.False(DealShipping.AwaitsCarrier(With(d => { d.Refs[DealShipping.OrderRef] = Ours; d.Stage = DealStage.Shipping; })));
        Assert.False(DealShipping.AwaitsCarrier(With(d => { d.Refs[DealShipping.OrderRef] = Ours; d.Stage = DealStage.Booked; })));
        Assert.False(DealShipping.AwaitsCarrier(With(d =>
        {
            d.Refs[DealShipping.OrderRef] = Ours;
            d.Attributes[CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.Card;
        })));
    }

    /// <summary><b>رَمزُ <c>deal_awaits_carrier</c> — مُوجِبُه وسالِبُه في الانتِقالِ نَفسِه</b>: بِلا جَوابٍ، أَو بِجَوابٍ لا يُثبِتُ الشُحنَة
    /// (<c>missingData</c> بِلا بوليصَة، أَو بوليصَةٌ لِطَلَبٍ آخَر)، يُرَدُّ ولا يُكتَبُ شَيء؛ وبِجَوابٍ يُثبِتُها لِطَلَبِنا تَدخُلُ «شَحن» — والدالَّةُ
    /// نَفسُها <see cref="DealShipping.ShipmentConfirmed"/> عَلى الصَفقَةِ الَّتي سَتُكتَب.</summary>
    [Fact]
    public async Task The_transition_of_a_deal_awaiting_the_carrier_needs_an_OTO_answer_confirming_its_shipment()
    {
        const string Label = "https://app.tryoto.com/print/awb?enc=y";
        var refused = new (string Name, Func<Guid, OtoOrderState?> State)[]
        {
            ("لا جَواب", _ => null),
            ("missingData بِلا بوليصَة", id => new OtoOrderState(id.ToString("N"), "540789", "missingData", null, null)),
            ("بوليصَةٌ لِطَلَبٍ آخَر", _ => new OtoOrderState("OID-23331-9749", "540789", "searchingDriver", Label, null)),
        };
        var checkedCases = 0;
        foreach (var (name, state) in refused)
        {
            var w = await ShipmentUnconfirmedDeal();
            var saves = w.Docs.SaveCalls;
            var res = await w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع", null, default, DealStage.Confirmed, state(w.Id));
            Assert.False(res.Ok, name);
            Assert.Equal(DealShipping.DealAwaitsCarrier, res.Code);
            Assert.Equal(saves, w.Docs.SaveCalls);
            Assert.Equal(DealStage.Confirmed, (await w.Deals.LoadAsync(Slug, w.Id))!.Stage);
            checkedCases++;
        }
        Assert.Equal(3, checkedCases);

        var confirmed = await ShipmentUnconfirmedDeal();
        var moved = await confirmed.Deals.AdvanceAsync(Slug, confirmed.Id, Seller, "بائِع", null, default, DealStage.Confirmed,
            new OtoOrderState(confirmed.Id.ToString("N"), "540789", "searchingDriver", Label, null));
        Assert.True(moved.Ok, moved.Code);
        Assert.Equal(DealStage.Shipping, moved.Deal!.Stage);
    }

    /// <summary><b>الفاعِلُ قَبلَ الناقِل</b> (القاعِدَة ٦): المُشتَري عَلى صَفقَةٍ طَلَبُها عِندَ OTO يُجابُ بِرَفضِ الفاعِلِ بِلا رَمز — كَما
    /// كانَ — لا بِـ<c>deal_awaits_carrier</c>؛ فَمَن لا يُحَرِّكُها لا يَعلَمُ أَنّ لَها طَلَباً هُناك.</summary>
    [Fact]
    public async Task The_actor_is_answered_before_the_carrier_so_a_non_actor_learns_nothing_of_the_order()
    {
        var w = await ShipmentUnconfirmedDeal();

        var res = await w.Deals.AdvanceAsync(Slug, w.Id, Buyer, "مُشتَرٍ", "");

        Assert.False(res.Ok);
        Assert.Null(res.Code);
        Assert.Equal("يَتَطَلَّب فاعِلاً مِن نَوع: counterparty", res.Reason);
    }

    /// <summary><b>وصَفقَةٌ بِلا طَلَبٍ عِندَ OTO تُشحَنُ بِاليَدِ كَما كانَت</b> — شَحنٌ بِغَيرِ OTO، أَو بَعدَ أَن رَدَّت OTO الطَلَبَ فَلَم يُكتَب
    /// مَرجِعُه: لا تَصدُقُ <see cref="DealShipping.AwaitsCarrier"/>، فَـ«تَأكيد: شَحن» يُرسَمُ ويَمضي.</summary>
    [Fact]
    public async Task A_deal_without_an_order_at_OTO_is_still_shipped_by_hand()
    {
        var w = await ConfirmedCashDeal();
        w.Oto.Routes[OtoClient.CreateOrderPath] = _ => OtoRouteHandler.Json(HttpStatusCode.BadRequest,
            "{\"success\":false,\"otoErrorCode\":\"OTO1006\",\"otoErrorMessage\":\"Credit is not enough\"}");
        w.Oto.Routes[OtoClient.OrderStatusPath] = _ => OtoRouteHandler.Json(HttpStatusCode.BadRequest,
            "{\"success\":false,\"otoErrorCode\":\"OTO1002\",\"otoErrorMessage\":\"The order ID does not exist\"}");
        Assert.Equal(OtoFailures.Refused, (await w.Shipping.ShipAsync(Slug, w.Id, Vendor, "Riyadh")).Code);
        var deal = (await w.Deals.LoadAsync(Slug, w.Id))!;
        Assert.False(DealShipping.AwaitsCarrier(deal));
        Assert.True(DealsService.AdminPathCanMove(deal, AppOwner));

        var res = await w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع", "");

        Assert.True(res.Ok, res.Code);
        Assert.Equal(DealStage.Shipping, res.Deal!.Stage);
    }

    /// <summary>
    /// <para><b>جَوابُ OTO لا يَبلُغُ الانتِقالَ إلّا مِن مَسارِ الشَحن</b> (القاعِدَة ٢): كُلُّ نِداءٍ لِـ<c>AdvanceAsync</c> في <c>libs/</c>
    /// و<c>apps/</c> يُعَدُّ ويُقسَمُ مُعامِلاتٍ عَلى المُستَوى الأَعلى (والنُصوصُ المُقتَبَسَةُ تُتَخَطّى — في نِداءِ الاستوديو قَوسانِ داخِلَ
    /// نَصّ)، وما حَمَلَ ثامِناً أَو <c>shipment:</c> مُسَمّى واحِدٌ — في <c>DealShipping.cs</c>، بَعدَ <c>ShipmentConfirmed</c>. فَبابٌ عامٌّ
    /// يُضافُ وهو يَحمِلُ جَواباً يَحمَرُّ هذا بِاسمِ مِلَفِّه.</para>
    ///
    /// <para><b>قُلِبَ بِاسمِه</b> — كانَ <c>Only_the_ship_path_hands_an_OTO_answer_to_the_transition</c> (خَمسَةُ نِداءاتٍ وحامِلٌ واحِد).
    /// <b>والآن</b> (مُراجَعَةُ المَوجَة 3a، تَيّارُ S8، ‏2026-10-12؛ ‏ADR-033 §٧‑ط): سادِسٌ يَحمِلُ الجَوابَ — وارِدُ OTO يُدخِلُ «شَحن» صَفقَةً عِندَ «تأكيد»
    /// بِطَلَبِها حينَ يُثبِتُ الجَوابُ المَجلوبُ شُحنَتَها (<c>OtoOrderStatusGate.ShipsFirst</c>). فَالحامِلانِ كِلاهُما في <c>DealShipping.cs</c>
    /// وبَعدَ سُؤالِ OTO، ونِداءٌ سابِعٌ أَو حامِلٌ خارِجَه يَحمَرُّ كَما كان.</para>
    /// </summary>
    [Fact]
    public void Only_the_OTO_paths_in_DealShipping_hand_an_OTO_answer_to_the_transition()
    {
        var files = new[] { "libs", "apps" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(RepoRoot, d), "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();
        var calls = new List<(string File, int Args, bool Named)>();
        foreach (var f in files)
        {
            var code = WriteEndpointGuardTests.StripComments(WriteEndpointGuardTests.StripMarkupComments(File.ReadAllText(f)));
            for (var i = code.IndexOf(".AdvanceAsync(", StringComparison.Ordinal); i >= 0;
                 i = code.IndexOf(".AdvanceAsync(", i + 1, StringComparison.Ordinal))
            {
                var args = TopLevelArguments(code, i + ".AdvanceAsync".Length);
                calls.Add((Path.GetFileName(f), args.Count, args.Any(a => a.TrimStart().StartsWith("shipment:", StringComparison.Ordinal))));
            }
        }
        var line = $"فُحِصَ {files.Length} مِلَفّاً و{calls.Count} نِداءً لِـAdvanceAsync: " +
                   string.Join("، ", calls.Select(c => $"{c.File}({c.Args})"));
        Console.WriteLine("· " + line);
        Assert.True(files.Length > 200, "أَداةٌ عَمياء — " + line);
        // سِتَّةٌ مُنذُ ‏2026-10-12 (مُراجَعَةُ المَوجَة 3a — كانَت خَمسَة): `/advance` والمَسارُ الإداريُّ (5 لِكُلٍّ) — في MarketplaceTemplateExtensions —
        // والـAPI (6)، و`ShipAsync` (8) ودُخولُ الوارِدِ «شَحن» (8) ووارِدُ التَسليم (7) في DealShipping. بابٌ سابِعٌ يُحمِرُّ هذا فَيُسأَلُ عَنه في مُراجَعَة.
        // **وسُئِلَ عَن السابِعِ فَأُجيب** (‏2026-10-12، ‏ADR-032 الخُطوَة 10، تَيّارُ S9): `GatewayPayments.VerifyAsync` (7) — بَعدَ أَن تُثبِتَ البَوّابَةُ
        // الدَفعَ ويُكتَب، يُدخِلُ «دَفع» صَفقَةً تاليها «دَفع» بِمُشتَريها فاعِلاً (`from:` المَرحَلَةُ المَقروءَة) — بِبَوّابَةِ الانتِقالِ نَفسِها، ولا جَوابَ
        // OTO يَحمِلُه: سَبعَةُ مُعامِلاتٍ بِلا `shipment:`، فَالحامِلانِ أَدناه كَما كانا.
        // **وعادَت سِتَّة** (‏2026-10-29، قَرارُ المالِك د4 «ب» — ولا يُعادُ حَرفٌ فَوقَ ما سَبَق): `GatewayPayments.VerifyAsync` لا يُنادي `AdvanceAsync` بِالمُشتَري
        // بَعدَ اليَوم — تَدخُلُ المَنصَّةُ «دَفع» بِكاتِبِها `EnterPaidOnRecordAsync` (بِلا جَوابِ OTO ولا فاعِلٍ مُستَعار). والحامِلانِ أَدناه كَما كانا.
        // **وسابِعٌ لِلشَحنِ المُكَوَّن** (‏2026-12-24): `DealShipping.ShipViaFeatureAsync` (7) — بَعدَ أَن يُنشِئ الناقِلُ المُختارُ مِن ميزاتِ المَتجَرِ شُحنَةً
        // ويُسَجَّلَ رابِطُها، يُدخِلُ «شَحن» بِالفاعِلِ نَفسِه. لا جَوابَ OTO يَحمِلُه (7 مُعامِلاتٍ بِلا `shipment:`)، فَالحامِلانِ أَدناه كَما كانا.
        Assert.True(calls.Count == 7, line);
        var carrying = calls.Where(c => c.Args >= 8 || c.Named).ToList();
        Assert.True(carrying.Count == 2 && carrying.All(c => c.File == "DealShipping.cs"), line);
    }

    /// <summary>مُعامِلاتُ النِداءِ عَلى المُستَوى الأَعلى مِن القَوسِ عِندَ <paramref name="open"/> — والنُصوصُ (<c>"…"</c> و<c>'…'</c>) تُتَخَطّى.</summary>
    private static List<string> TopLevelArguments(string code, int open)
    {
        Assert.Equal('(', code[open]);
        var args = new List<string>();
        var depth = 0;
        var start = open + 1;
        for (var i = open; i < code.Length; i++)
        {
            var c = code[i];
            if (c is '"' or '\'')
            {
                for (i++; i < code.Length && code[i] != c; i++) if (code[i] == '\\') i++;
                continue;
            }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (--depth == 0)
                {
                    if (code[start..i].Trim().Length > 0) args.Add(code[start..i]);
                    return args;
                }
            }
            else if (c == ',' && depth == 1)
            {
                args.Add(code[start..i]);
                start = i + 1;
            }
        }
        Assert.Fail("نِداءٌ بِلا قَوسٍ مُقابِل — الأَداةُ عَمياء.");
        return args;
    }

    // ═══ ٥. المُحَرِّك — «مِن» المَقروءَةِ، و`CanMove` ═════════════════════════════

    [Fact]
    public async Task AdvanceAsync_from_refuses_a_stage_other_than_the_one_read_without_writing()
    {
        var w = await ConfirmedCashDeal();
        var saves = w.Docs.SaveCalls;

        var wrong = await w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع", null, default, DealStage.Booked);
        Assert.False(wrong.Ok);
        Assert.Equal(DealsService.ChangedMeanwhile, wrong.Code);
        Assert.Equal(saves, w.Docs.SaveCalls);

        var right = await w.Deals.AdvanceAsync(Slug, w.Id, Seller, "بائِع", null, default, DealStage.Confirmed);
        Assert.True(right.Ok);
        Assert.Equal(DealStage.Shipping, right.Deal!.Stage);
    }

    /// <remarks>(‏2026-10-13، G4 (xxviii) و(xxxi) — ولا يُعادُ حَرفٌ فَوقَه: الاسمُ باقٍ لِأَنَّه صادِقٌ عَلى شَطرِه — الحالِ والتالي والفاعِل — وهي بَوّابَةُ
    /// مَسارِ الشَحنِ قَبلَ سُؤالِ OTO؛ ومُمسِكاتُ الانتِقالِ الثَلاثَةُ (OTO والفاتورَةُ ومَرجِعُ الدَفع) تَقَعُ في <c>AdvanceAsync</c> بَعدَها، والتَكافُؤُ كُلُّه
    /// مَقيسٌ حالَةً حالَةً في <c>DealAdvanceGateGridTests</c>.)</remarks>
    [Fact]
    public void CanMove_is_the_advance_gate_without_writing()
    {
        Assert.True(DealsService.CanMove(Ready(), Seller));
        Assert.False(DealsService.CanMove(Ready(), Buyer));            // `Shipping` = الطَرَفُ المُقابِل
        Assert.False(DealsService.CanMove(Ready(), Stranger));
        Assert.False(DealsService.CanMove(With(d => d.Status = DealStatus.Cancelled), Seller));
        Assert.False(DealsService.CanMove(With(d => { d.Pattern = "classifieds"; }), Seller));   // آخِرُ مَرحَلَة
        Assert.True(DealsService.CanMove(With(d => d.Stage = DealStage.Booked), Buyer));          // `Confirmed` = أَيُّهُما
    }

    // ═══ ٧. الصَفحَة — ما يُرسَمُ هُوَ ما يُقبَل، وبِلا ناقِلٍ لا استِمارَة (القاعِدَة ١٢) ═══════════════

    private static string DealPage()
    {
        var path = Path.Combine(RepoRoot, "libs", "templates", "ACommerce.Templates.Customer.Marketplace",
            "Components", "Pages", "MyDealDetail.razor");
        var text = File.ReadAllText(path);
        Assert.True(text.Length > 1000, "أَداةٌ عَمياء: `MyDealDetail.razor` لَم يُقرَأ.");
        return text;
    }

    /// <summary>البَوّابَةُ بِلا ناقِلٍ لا تُجيزُ صَفقَةً واحِدَةً لِفاعِلٍ واحِد — عَلى شَبَكَةٍ تَعُدُّ ما فَحَصَت (القاعِدَة ١٠).
    /// والصَفحَةُ تَرسُمُ الاستِمارَةَ بِالبَوّابَةِ نَفسِها، فَهذا هُوَ «لا رَمزَ ⇒ لا زِرّ».</summary>
    [Fact]
    public void Without_a_carrier_no_deal_and_no_actor_is_ever_offered_the_ship_form()
    {
        var checkedCases = 0;
        var allowedWithCarrier = 0;
        foreach (var stage in Enum.GetValues<DealStage>())
        foreach (var status in Enum.GetValues<DealStatus>())
        foreach (var pay in new[] { CheckoutPayMethods.CashOnDelivery, CheckoutPayMethods.Card, null })
        foreach (var placed in new[] { false, true })
        foreach (var actor in new[] { Seller, Buyer, Stranger })
        {
            var deal = With(d =>
            {
                d.Stage = stage;
                d.Status = status;
                if (pay is null) d.Attributes.Remove(CheckoutPayMethods.AttributeKey);
                else d.Attributes[CheckoutPayMethods.AttributeKey] = pay;
                if (placed) d.Refs[DealShipping.OrderRef] = d.Id.ToString("N");
            });
            var by = new DealShipper(actor, "");
            Assert.False(DealShipAuthorization.IsAllowed(deal, by, carrierReady: false));
            if (DealShipAuthorization.IsAllowed(deal, by, carrierReady: true)) allowedWithCarrier++;
            checkedCases++;
        }
        Assert.True(checkedCases >= 500, $"أَداةٌ عَمياء: {checkedCases} حالَة (‏8 مَراحِلَ × 4 حالاتٍ × 3 طُرُقِ دَفعٍ × 2 × 3 فاعِلين = 576).");
        // ومَعَ الناقِل: البائِعُ وَحدَه، لِصَفقَةِ نَقدٍ فَعّالَةٍ عِندَ Confirmed أَو Paid، بِطَلَبٍ وبِلا طَلَب = 4.
        Assert.Equal(4, allowedWithCarrier);
    }

    [Fact]
    public void The_deal_page_draws_the_ship_form_with_the_endpoints_own_gate_and_reads_no_session()
    {
        var page = DealPage();
        var code = WriteEndpointGuardTests.StripComments(WriteEndpointGuardTests.StripMarkupComments(page));
        Assert.Contains("@inject Services.Deals.DealShipping Shipping", code, StringComparison.Ordinal);
        Assert.DoesNotContain("IDocumentSession", code, StringComparison.Ordinal);
        Assert.DoesNotContain("IDocumentStore", code, StringComparison.Ordinal);
        // والناقِلُ بِالدالَّةِ الَّتي تَسأَلُها `/ship` نَفسُها — ناقِلُ بائِعِ الصَفقَة (تَيّارُ S8، ‏2026-10-12؛ كانَ `Shipping.CarrierReady(Slug)`).
        // (‏2026-10-13، G5 (ix) — ولا يُعادُ حَرفٌ فَوقَه: ثُمَّ يُفَكُّ لِلناظِرِ الَّذي تُجيزُه البَوّابَةُ وَحدَه — `CarrierReadyForViewerAsync` تَسأَلُ تِلكَ الدالَّةَ أَوَّلاً.)
        Assert.Contains("var carrier = await Shipping.CarrierReadyForViewerAsync(Slug, deal, new DealShipper(uid, Auth.UserName ?? \"\"));", code, StringComparison.Ordinal);
        Assert.Contains(
            "canShip = DealShipAuthorization.IsAllowed(deal, new DealShipper(uid, Auth.UserName ?? \"\"), carrier);",
            code, StringComparison.Ordinal);
        Assert.Contains("shipResumes = canShip && DealShipping.IsPlaced(deal);", code, StringComparison.Ordinal);

        // الاستِمارَةُ داخِلَ `@if (canShip)` وَحدَها، وحَقلُ المَدينَةِ داخِلَ `@if (!shipResumes)`.
        var gate = code.IndexOf("@if (canShip)", StringComparison.Ordinal);
        var form = code.IndexOf("action=\"@($\"/{Slug}/deals/{deal.Id}/ship\")\"", StringComparison.Ordinal);
        var city = code.IndexOf("<input name=\"city\"", StringComparison.Ordinal);
        var cityGate = code.IndexOf("@if (!shipResumes)", StringComparison.Ordinal);
        Assert.True(gate > 0 && form > gate && cityGate > form && city > cityGate,
            $"تَرتيبُ الحارِس: canShip={gate} form={form} !shipResumes={cityGate} city={city}");
        Assert.Equal(1, CountOf(code, "/deals/{deal.Id}/ship\""));
    }

    [Fact]
    public void The_label_and_tracking_links_are_drawn_for_both_parties_from_the_shared_function_in_a_new_tab()
    {
        var code = WriteEndpointGuardTests.StripComments(WriteEndpointGuardTests.StripMarkupComments(DealPage()));
        // بَعدَ سَطرِ الإلغاءِ غَيرِ المَشروطِ لا داخِلَ فَرعِ البائِع — فَلِلطَرَفَين.
        var links = code.IndexOf("(labelUrl, trackingUrl) = DealShipping.LinksOf(deal);", StringComparison.Ordinal);
        var cancel = code.IndexOf("canCancel = DealCancelAuthorization.IsAllowed(", StringComparison.Ordinal);
        Assert.True(cancel > 0 && links > cancel, $"الرابِطانِ لا يُحسَبانِ لِلطَرَفَين: {cancel}/{links}");

        var block = code.IndexOf("@if (labelUrl is not null || trackingUrl is not null)", StringComparison.Ordinal);
        var action = code.IndexOf("<div id=\"deal-action\"></div>", StringComparison.Ordinal);
        Assert.True(block > 0 && action > block, $"كُتلَةُ الرابِطَين: {block}/{action}");
        Assert.Equal(2, CountOf(code, "target=\"_blank\" rel=\"noopener noreferrer\""));
        Assert.Contains("href=\"@labelUrl\"", code, StringComparison.Ordinal);
        Assert.Contains("href=\"@trackingUrl\"", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_new_page_text_is_a_dictionary_key_with_arabic_text()
    {
        var page = DealPage();
        var ar = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot, "libs", "core", "ACommerce.Platform.I18n",
            "Locales", "ar.json"))).RootElement;
        var checkedKeys = 0;
        foreach (var key in new[]
                 {
                     "deals.detail.shipping_title", "deals.detail.shipping_label", "deals.detail.shipping_tracking",
                     "deals.detail.ship_city", "deals.detail.ship_submit", "deals.detail.ship_resume", "deals.detail.ship_hint",
                 })
        {
            Assert.Contains($"\"{key}\"", page, StringComparison.Ordinal);
            var text = ar.GetProperty(key).GetString()!;
            Assert.Matches("[\u0600-\u06FF]", text);
            Assert.DoesNotContain("<", text, StringComparison.Ordinal);
            checkedKeys++;
        }
        Assert.Equal(7, checkedKeys);
    }

    private static int CountOf(string text, string needle)
    {
        var n = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            n++;
        return n;
    }

    // ═══ ٦. النُقطَة — مَسارٌ حَرفِيّ، والحارِسُ في التَوقيع ═══════════════════════════

    [Fact]
    public void The_ship_endpoint_is_a_literal_route_whose_guard_is_in_the_signature()
    {
        var path = Path.Combine(RepoRoot, "libs", "templates", "ACommerce.Templates.Customer.Marketplace",
            "Shipping", "OtoShippingEndpoints.cs");
        var code = WriteEndpointGuardTests.StripComments(File.ReadAllText(path));
        var start = code.IndexOf("app.MapPost(\"/{slug}/deals/{id:guid}/ship\"", StringComparison.Ordinal);
        Assert.True(start > 0, "نُقطَةُ الشَحنِ غَيرُ مَوجودَةٍ بِمَسارٍ حَرفِيّ — الأَداةُ عَمياء.");
        var body = code[start..code.IndexOf(".RequireStoreWritable();", start, StringComparison.Ordinal)];

        var shipper = body.IndexOf("new Services.Deals.DealShipper(", StringComparison.Ordinal);
        var ship = body.IndexOf("shipping.ShipAsync(", StringComparison.Ordinal);
        Assert.True(shipper > 0 && ship > shipper, $"سِجِلُّ السُلطَةِ لا يَسبِقُ النِداء: {shipper}/{ship}");
        Assert.Contains("?err={res.Code}", body, StringComparison.Ordinal);
        // ولا قَرارَ في الجِسم: لا مَرحَلَةٌ ولا طَريقَةُ دَفعٍ ولا مَرجِعُ مالِكٍ يُقرَأ هُنا.
        foreach (var decision in new[] { "DealStage.", "pay_method", "listing_owner", "Refs[" })
            Assert.DoesNotContain(decision, body, StringComparison.Ordinal);
    }
}

// ═══ البُرهانُ الحَيّ — مَرجِعُ الطَلَبِ عَلى Postgres لا يَضيعُ حينَ تَسبِقُه كِتابَة (‏ADR-036 §١٠) ═══════════════
//
// إلحاقُ المُنَسِّقِ (٢) عَلى P1-6 بِحَرفِه: «يُعادُ تَطبيقُه … أَو يُرفَعُ خَطَأٌ مُسَمّى، بِاختِبارٍ حَيٍّ عَلى Postgres المَحَلِّيّ».
// بَوّابَةُ الحِفظِ نَفسُها (`SaveGate`، ‏DealConcurrencyTests) والمُستَأجِرُ المُستَعارُ نَفسُه (`TenantAlias`، ‏OtoOrderStatusTests):
// تُنشِئُ نُقطَةُ الشَحنِ الطَلَبَ عِندَ OTO (مُعالِجٌ يُعيدُ رَدَّ الوَثيقَة — لا شَبَكَة) وتَقرَأُ الصَفقَةَ لِتُلحِقَ `oto_order_id`
// وتَقِفُ قَبلَ الحِفظ؛ ثُمَّ تُكتَبُ كِتابَةٌ أُخرى وتُحفَظ؛ ثُمَّ تُستَأنَف — فَيَرُدُّها Marten نَفسُه، ويُعادُ الإلحاق.
// مُبَوَّبٌ بِـWASAYEL_LIVE_PROOF=1 وConnectionStrings__Postgres، ومُستَأجِرٌ مُؤَقَّتٌ يُمسَحُ بَعدَه.

[Collection(LiveProofCollection.Name)]
public class LiveDealShipProofTests(ITestOutputHelper output)
{
    private sealed class ForbiddenPaymentProvider : IPaymentProvider
    {
        private static InvalidOperationException Touched() => new("صَفقَةُ النَقدِ لا تَمَسُّ المال — نودِيَ مُزَوِّدُ الدَفع.");
        public string ProviderName => "forbidden";
        public Task<PaymentResult> AuthorizeAsync(PaymentRequest req, string idempotencyKey, CancellationToken ct = default) => throw Touched();
        public Task<PaymentResult> CaptureAsync(string paymentId, decimal? amount = null, CancellationToken ct = default) => throw Touched();
        public Task<PaymentResult> RefundAsync(string paymentId, decimal amount, string reason, CancellationToken ct = default) => throw Touched();
        public Task<SubscriptionResult> CreateSubscriptionAsync(SubscriptionRequest req, string idempotencyKey, CancellationToken ct = default) => throw Touched();
        public Task<bool> CancelSubscriptionAsync(string subscriptionId, CancellationToken ct = default) => throw Touched();
        public Task<Invoice?> GetInvoiceAsync(string paymentId, CancellationToken ct = default) => throw Touched();
    }

    private static bool Enabled
        => LiveDealConcurrencyProofTests.Enabled && !string.IsNullOrEmpty(LiveDealConcurrencyProofTests.ConnectionString);

    /// <summary>صَفقَةُ نَقدٍ عِندَ <c>Confirmed</c> بِبائِعِها طَرَفاً — بِالخِدمَةِ الحَقيقِيَّةِ عَلى المَخزَنِ الحَقيقِيّ.</summary>
    private static async Task<Deal> ConfirmedAsync(DealsService plain, string slug, Guid buyer, Guid seller)
    {
        var born = await plain.StartAsync(slug, "marketplace", buyer, "مُشتَرٍ", null, "سِلعَة", 150m, new()
        {
            [CheckoutPayMethods.AttributeKey] = CheckoutPayMethods.CashOnDelivery,
            [Deal.DeliveryAddressAttribute] = "حَيُّ المِثال",
            [Deal.DeliveryPhoneAttribute] = "0500000000",
        });
        await plain.AttachRefAsync(slug, born.Id, DealsService.ListingOwnerRef, seller.ToString());
        await plain.BindListingOwnerAsync(slug, born.Id, seller.ToString());
        Assert.True((await plain.AcceptAsync(slug, born.Id, new DealAcceptor(seller, "بائِع"))).Ok);
        Assert.True((await plain.AdvanceAsync(slug, born.Id, seller, "بائِع")).Ok);   // ← Confirmed
        var confirmed = (await plain.LoadAsync(slug, born.Id))!;
        Assert.Equal(DealStage.Confirmed, confirmed.Stage);
        return confirmed;
    }

    /// <summary>سَطرُ السِجِلِّ لِلطِباعَة — والإلحاقُ بِمِفتاحِه لا بِقيمَتِه.</summary>
    private static string Line(DealEvent e) => e switch
    {
        { Action: "advanced" } => $"advanced→{e.StageAfter}",
        { Action: "note", Note: { } n } when n.StartsWith("attach ", StringComparison.Ordinal) && n.Contains('=') => n[..n.IndexOf('=')],
        _ => e.Action,
    };

    private async Task<(DealShipResult Result, Deal Final, OtoRouteHandler Oto)> RaceAsync(
        Func<DealsService, string, Guid, Guid, Task> otherWrite)
    {
        await using var store = LiveDealConcurrencyProofTests.BuildStore();
        var slug = DealShipping.DemoStore + "-zz-" + Guid.NewGuid().ToString("N")[..8];
        var buyer = Guid.NewGuid();
        var seller = Guid.NewGuid();
        try
        {
            var plain = new DealsService(store, new ForbiddenPaymentProvider());
            var deal = await ConfirmedAsync(plain, slug, buyer, seller);

            // الرَمزُ لِـtheme-demo وَحدَه — فَالشَحنُ يُنادى بِاسمِه، والمُستَأجِرُ المُؤَقَّتُ يُمَرَّرُ إلى المَخزَنِ تَحتَه.
            var gate = new SaveGate.Gate();
            var oto = new OtoRouteHandler();
            var options = Options.Create(new OtoOptions { Environment = OtoEnvironment.Staging, RefreshToken = "RT-live-proof" });
            var shipping = new DealShipping(
                new DealsService(SaveGate.Wrap(TenantAlias.Wrap(store, DealShipping.DemoStore, slug), gate), new ForbiddenPaymentProvider()),
                new OtoClient(new HttpClient(oto), options, new OtoTokenCache(), NullLogger<OtoClient>.Instance), options);

            // أَوَّلُ حِفظٍ في هذا التَدَفُّقِ حِفظُ `oto_order_id`: ما قَبلَه قِراءَةٌ ونِداءُ OTO.
            var sending = Task.Run(async () =>
            {
                gate.Marked.Value = true;
                return await shipping.ShipAsync(DealShipping.DemoStore, deal.Id, new DealShipper(seller, "بائِع"), "Riyadh");
            });
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await otherWrite(plain, slug, deal.Id, buyer);
            gate.Release.TrySetResult();
            var result = await sending.WaitAsync(TimeSpan.FromSeconds(60));

            var final = (await plain.LoadAsync(slug, deal.Id))!;
            output.WriteLine($"الشَحن: {(result.Ok ? "ok" : result.Code)} · النِهائِيَّة: {final.Status}/{final.Stage} · " +
                             $"oto_order_id: {(final.Refs.ContainsKey(DealShipping.OrderRef) ? "مَكتوب" : "—")} · " +
                             $"Create Order: {oto.CallsTo(OtoClient.CreateOrderPath)} · سِجِلّ: " +
                             string.Join(",", final.Timeline.Select(Line)));
            return (result, final, oto);
        }
        finally
        {
            await using var s = store.LightweightSession(slug);
            foreach (var d in await s.Query<Deal>().ToListAsync()) s.Delete(d);
            await s.SaveChangesAsync();
        }
    }

    /// <summary><b>المُوجَب</b>: مَرجِعٌ يُلحَقُ ويُحفَظُ بَينَ تَحميلِ إلحاقِ <c>oto_order_id</c> وحِفظِه — يَرُدُّ Marten الحِفظ، فَيُعادُ
    /// الإلحاقُ عَلى ما كُتِب: الكِتابَتانِ قائِمَتان، وسَطرُ إلحاقٍ واحِد، والصَفقَةُ عِندَ الشَحنِ بِطَلَبٍ واحِد.</summary>
    [Fact]
    public async Task A_write_saved_between_the_order_ref_load_and_its_save_stands_and_the_ref_is_re_applied()
    {
        if (!Enabled) return;

        var (result, final, oto) = await RaceAsync((plain, slug, id, _) => plain.AttachRefAsync(slug, id, "probe_note", "live"));

        Assert.True(result.Ok, result.Code);
        Assert.Equal((DealStatus.Active, DealStage.Shipping), (final.Status, final.Stage));
        Assert.Equal(final.Id.ToString("N"), final.Refs[DealShipping.OrderRef]);
        Assert.Equal("540789", final.Refs[DealShipping.OtoIdRef]);
        Assert.Equal("live", final.Refs["probe_note"]);
        Assert.Single(final.Timeline, e => e.Action == "note" && e.Note == $"attach {DealShipping.OrderRef}={final.Id:N}");
        Assert.Single(final.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.Equal(1, oto.CallsTo(OtoClient.CreateOrderPath));
    }

    /// <summary><b>السالِب</b>: المُشتَري يُلغي ويُحفَظُ إلغاؤُه بَينَهُما — يُعادُ الإلحاقُ عَلى الصَفقَةِ المُلغاة فَيَبقى مَرجِعُ
    /// الطَلَب (طَلَبٌ عِندَ OTO تَعرِفُه الصَفقَة)، والانتِقالُ يُرَدُّ بِـ<c>deal_changed_meanwhile</c>، ولا يُسأَلُ «Order Tracking».</summary>
    [Fact]
    public async Task A_cancel_saved_between_the_order_ref_load_and_its_save_keeps_the_ref_and_the_deal_does_not_move()
    {
        if (!Enabled) return;

        var (result, final, oto) = await RaceAsync(async (plain, slug, id, buyer) =>
            Assert.True((await plain.CancelAsync(slug, id, new DealCanceller(buyer, "مُشتَرٍ", IsStoreAdmin: false), "عَدَلتُ")).Ok));

        Assert.Equal(DealsService.ChangedMeanwhile, result.Code);
        Assert.Equal((DealStatus.Cancelled, DealStage.Confirmed), (final.Status, final.Stage));
        Assert.Equal(final.Id.ToString("N"), final.Refs[DealShipping.OrderRef]);
        Assert.Single(final.Timeline, e => e.Action == "note" && e.Note == $"attach {DealShipping.OrderRef}={final.Id:N}");
        Assert.DoesNotContain(final.Timeline, e => e.Action == "advanced" && e.StageAfter == DealStage.Shipping);
        Assert.Equal(1, oto.CallsTo(OtoClient.CreateOrderPath));
        Assert.Equal(0, oto.CallsTo(OtoClient.OrderStatusPath));
    }

    /// <summary><b>البابُ العامُّ عَلى صَفقَةٍ طَلَبُها عِندَ OTO — عَلى Postgres</b> (مُراجَعَةُ تَيّارِ S7 الثانِيَة، ‏2026-10-12): مَرجِعُ الطَلَبِ
    /// يُكتَبُ ويُقرَأُ مِن <c>jsonb</c> فَتَصدُقُ <see cref="DealShipping.AwaitsCarrier"/> عَلى الوَثيقَةِ المُحَمَّلَةِ في جَلسَةِ الكِتابَة: يُرَدُّ نِداءُ
    /// <c>/advance</c> بِحَرفِه بِـ<c>deal_awaits_carrier</c> ولا يُكتَبُ شَيء — ونِداءٌ يَحمِلُ جَواباً يُثبِتُ الشُحنَةَ يَمضي إلى «شَحن».</summary>
    [Fact]
    public async Task A_generic_advance_of_a_deal_whose_order_is_at_OTO_is_refused_on_Postgres_and_OTOs_answer_lets_it_through()
    {
        if (!Enabled) return;

        await using var store = LiveDealConcurrencyProofTests.BuildStore();
        var slug = DealShipping.DemoStore + "-zz-" + Guid.NewGuid().ToString("N")[..8];
        var seller = Guid.NewGuid();
        try
        {
            var deals = new DealsService(store, new ForbiddenPaymentProvider());
            var deal = await ConfirmedAsync(deals, slug, Guid.NewGuid(), seller);
            await deals.AttachRefAsync(slug, deal.Id, DealShipping.OrderRef, deal.Id.ToString("N"));
            var placed = (await deals.LoadAsync(slug, deal.Id))!;

            var byHand = await deals.AdvanceAsync(slug, deal.Id, seller, "بائِع", "");
            var held = (await deals.LoadAsync(slug, deal.Id))!;
            var carried = await deals.AdvanceAsync(slug, deal.Id, seller, "بائِع", null, default, DealStage.Confirmed,
                new OtoOrderState(deal.Id.ToString("N"), "540789", "searchingDriver", "https://app.tryoto.com/print/awb?enc=y", null));
            var final = (await deals.LoadAsync(slug, deal.Id))!;
            output.WriteLine($"المَحجوزَة: {DealShipping.AwaitsCarrier(placed)} · بِاليَد: {(byHand.Ok ? "ok" : byHand.Code)} · بَعدَها: " +
                             $"{held.Status}/{held.Stage} · بِجَوابِ OTO: {(carried.Ok ? "ok" : carried.Code)} · النِهائِيَّة: {final.Status}/{final.Stage} · " +
                             "سِجِلّ: " + string.Join(",", final.Timeline.Select(Line)));

            Assert.True(DealShipping.AwaitsCarrier(placed));
            Assert.Equal(DealShipping.DealAwaitsCarrier, byHand.Code);
            Assert.Equal((DealStatus.Active, DealStage.Confirmed), (held.Status, held.Stage));
            Assert.Equal(placed.Timeline.Count, held.Timeline.Count);
            Assert.True(carried.Ok, carried.Code);
            Assert.Equal(DealStage.Shipping, final.Stage);
        }
        finally
        {
            await using var s = store.LightweightSession(slug);
            foreach (var d in await s.Query<Deal>().ToListAsync()) s.Delete(d);
            await s.SaveChangesAsync();
        }
    }
}
