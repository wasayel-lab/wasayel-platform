using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Mobile;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public static class MobileStudioExtensions
{
    public static IServiceCollection AddMobileStudio(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<GooglePlayBillingOptions>(configuration.GetSection("GooglePlay"));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<GooglePlayBillingOptions>>().Value);
        services.Configure<PlayReviewOptions>(configuration.GetSection(PlayReviewOptions.Section));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<PlayReviewOptions>>().Value);
        ProviderHttpExtensions.AddProviderHttp<GooglePlayBillingClient>(services);
        services.AddSingleton<GooglePlayBillingClient>();
        services.AddScoped<MobileStudioAccess>();
        services.AddScoped<MobileStudioQueries>();
        services.AddScoped<MobileStudioService>();
        return services;
    }

    public static IEndpointRouteBuilder MapMobileStudio(this IEndpointRouteBuilder app)
    {
        ACommerce.Templates.Customer.Marketplace.Api.MobileStudioEndpoints.Map(app);
        return app;
    }
}
