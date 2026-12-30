using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
using ACommerce.Templates.Customer.Marketplace.Services.Ux;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed class GooglePlayBillingOptions
{
    public string PackageName { get; set; } = "com.wasayel.app";
    public string ServiceAccountJson { get; set; } = "";
    public string ServiceAccountJsonPath { get; set; } = "";
    public string TokenUrl { get; set; } = "https://oauth2.googleapis.com/token";
    public string ApiBaseUrl { get; set; } = "https://androidpublisher.googleapis.com/androidpublisher/v3/applications";
    public string LiteProduct { get; set; } = "wasayel_lite_monthly";
    public string GrowthProduct { get; set; } = "wasayel_growth_monthly";
    public string ScaleProduct { get; set; } = "wasayel_scale_monthly";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(PackageName) &&
        (!string.IsNullOrWhiteSpace(ServiceAccountJson) ||
         !string.IsNullOrWhiteSpace(ServiceAccountJsonPath));

    public string? ProductForTier(string? tier) => (tier ?? "").Trim().ToLowerInvariant() switch
    {
        "lite" => LiteProduct,
        "growth" => GrowthProduct,
        "scale" => ScaleProduct,
        _ => null,
    };

    public string? TierForProduct(string? productId) => (productId ?? "").Trim() switch
    {
        var p when p.Length > 0 && p == LiteProduct => "lite",
        var p when p.Length > 0 && p == GrowthProduct => "growth",
        var p when p.Length > 0 && p == ScaleProduct => "scale",
        _ => null,
    };

    public int Rank(string tier) => tier switch
    {
        "scale" => 3,
        "growth" => 2,
        "lite" => 1,
        _ => 0,
    };
}
