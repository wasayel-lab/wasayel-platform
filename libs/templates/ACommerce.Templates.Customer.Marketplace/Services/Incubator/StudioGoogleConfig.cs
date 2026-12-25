using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public sealed class StudioGoogleConfig
{
    public const string Section = "Auth:Google";

    public StudioGoogleConfig(IConfiguration configuration)
    {
        var section = configuration.GetSection(Section);
        ClientId = (section["ClientId"] ?? "").Trim();
        ClientSecret = (section["ClientSecret"] ?? "").Trim();
        RedirectUri = (section["RedirectUri"] ?? "").Trim();
    }

    public string ClientId { get; }
    public string ClientSecret { get; }
    public string RedirectUri { get; }

    public bool IsConfigured => ClientId.Length > 0 && ClientSecret.Length > 0;

    public string RedirectFor(HttpRequest request)
    {
        if (RedirectUri.Length > 0) return RedirectUri;
        var pathBase = request.PathBase.HasValue ? request.PathBase.Value!.TrimEnd('/') : "";
        return $"{ACommerce.Kit.Tenants.AbsoluteScheme.Of(request.Scheme)}://{request.Host.Value}{pathBase}/studio/auth/google/callback";
    }
}
