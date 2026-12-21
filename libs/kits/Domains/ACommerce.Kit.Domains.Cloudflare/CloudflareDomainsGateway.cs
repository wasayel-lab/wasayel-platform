using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ACommerce.Kit.Domains.Cloudflare;

/// <summary>
/// غِلافُ Cloudflare for SaaS — مُسَجَّلٌ دائِماً وَيُجيبُ «لا» بِلا انفِجار
/// حينَ لا تَهيئَة، وَمُزَوِّدُه لا يُسَجَّلُ إلّا مَعَ اعتِمادٍ مَضبوط.
/// </summary>
public sealed class CloudflareDomainsGateway
{
    private readonly CloudflareOptions _opts;
    private readonly CloudflareDomainsProvider? _provider;

    public CloudflareDomainsGateway(CloudflareOptions opts, CloudflareDomainsProvider? provider)
    {
        _opts = opts;
        _provider = provider;
    }

    public bool IsConfigured => _provider is not null && CloudflareEnvironment.IsConfigured(_opts);
    public string FallbackOrigin => CloudflareEnvironment.CnameTarget(_opts);

    public async Task<CloudflareHostnameResult> CreateAsync(
        string tenantSlug, string hostname, CancellationToken ct = default)
    {
        if (!IsConfigured || _provider is null)
            return CloudflareHostnameResult.Fail(0, "Cloudflare domains are not configured.");
        if (FallbackOrigin.Length > 0)
        {
            var ensure = await _provider.SetFallbackOriginAsync(
                ProviderCall.ForChannel(OutboundUnits.DomainCloudflareFallbackOriginSet, tenantSlug, FallbackOrigin),
                FallbackOrigin, ct);
            if (!ensure.Ok)
                return CloudflareHostnameResult.Fail(ensure.StatusCode, ensure.Error ?? "fallback origin failed");
        }
        return await _provider.CreateCustomHostnameAsync(
            ProviderCall.ForChannel(OutboundUnits.DomainCloudflareHostnameCreate, tenantSlug, hostname),
            hostname, ct);
    }

    public Task<CloudflareHostnameResult> RefreshAsync(
        string tenantSlug, string hostname, CancellationToken ct = default)
        => _provider is null || !IsConfigured
            ? Task.FromResult(CloudflareHostnameResult.Fail(0, "Cloudflare domains are not configured."))
            : _provider.GetCustomHostnameAsync(
                ProviderCall.ForChannel(OutboundUnits.DomainCloudflareHostnameGet, tenantSlug, hostname),
                hostname, ct);

    public Task<CloudflareActionResult> DeleteAsync(
        string tenantSlug, string hostname, string customHostnameId, CancellationToken ct = default)
        => _provider is null || !IsConfigured
            ? Task.FromResult(new CloudflareActionResult(false, 0, "Cloudflare domains are not configured."))
            : _provider.DeleteCustomHostnameAsync(
                ProviderCall.ForChannel(OutboundUnits.DomainCloudflareHostnameDelete, tenantSlug, hostname),
                customHostnameId, ct);
}

public static class CloudflareExtensions
{
    public static IServiceCollection AddCloudflareDomains(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CloudflareOptions>(configuration.GetSection(CloudflareEnvironment.SectionKey));
        var options = new CloudflareOptions();
        configuration.GetSection(CloudflareEnvironment.SectionKey).Bind(options);

        if (CloudflareEnvironment.IsConfigured(options))
        {
            services.AddProviderHttp<CloudflareDomainsProvider>((_, client) =>
            {
                client.Timeout = CloudflareEnvironment.Timeout(options.TimeoutSeconds) * 2;
            });
            services.AddTransient<CloudflareDomainsProvider>();
        }

        services.AddScoped(sp => new CloudflareDomainsGateway(
            sp.GetRequiredService<IOptions<CloudflareOptions>>().Value,
            sp.GetService<CloudflareDomainsProvider>()));

        return services;
    }
}
