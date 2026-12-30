using System.Text.Json.Serialization;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed record MobileSendCodeRequest(
    [property: JsonPropertyName("channel")] string? Channel,
    [property: JsonPropertyName("subject")] string? Subject);

public sealed record MobileVerifyCodeRequest(
    [property: JsonPropertyName("channel")] string? Channel,
    [property: JsonPropertyName("subject")] string? Subject,
    [property: JsonPropertyName("code")] string? Code);

public sealed record MobileGoogleRequest(
    [property: JsonPropertyName("id_token")] string? IdToken);

public sealed record MobilePasswordLoginRequest(
    [property: JsonPropertyName("email")] string? Email,
    [property: JsonPropertyName("password")] string? Password);

public sealed record MobileConsentRequest(
    [property: JsonPropertyName("accepted")] bool? Accepted);

public sealed record MobileSettingsRequest(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("tag_line")] string? TagLine,
    [property: JsonPropertyName("city")] string? City,
    [property: JsonPropertyName("brand_color")] string? BrandColor,
    [property: JsonPropertyName("auth_channel")] string? AuthChannel,
    [property: JsonPropertyName("cart_mode")] string? CartMode);

public sealed record MobileAgentSendRequest(
    [property: JsonPropertyName("message")] string? Message);

public sealed record MobileAgentToolRequest(
    [property: JsonPropertyName("tool_id")] string? ToolId);

public sealed record MobilePlayVerifyRequest(
    [property: JsonPropertyName("purchase_token")] string? PurchaseToken,
    [property: JsonPropertyName("product_id")] string? ProductId);
