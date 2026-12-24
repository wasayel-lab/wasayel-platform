using System.Net.Http.Headers;
using System.Text;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.DependencyInjection;

namespace ACommerce.Kit.Payments;

public sealed class StoreGatewayCredentials
{
    private readonly IReadOnlyDictionary<string, string> _values;

    public StoreGatewayCredentials(IReadOnlyDictionary<string, string> values) => _values = values;

    public string? Value(string code)
        => _values.TryGetValue(code, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
}

public interface IStoreGateway
{
    string Engine { get; }
    bool EchoesMetadata { get; }

    Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default);

    Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default);

    Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default);
}

public sealed class MoyasarStoreGateway : IStoreGateway
{
    private readonly MoyasarClient _client;

    public MoyasarStoreGateway(MoyasarClient client) => _client = client;

    public string Engine => ProviderNames.StoreGateway;
    public bool EchoesMetadata => true;

    public Task<MoyasarResult<MoyasarInvoice>> CreateInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, MoyasarInvoiceDraft draft, CancellationToken ct = default)
        => _client.CreateInvoiceAsync(call, credentials.Value("secret_key") ?? "", draft, ct);

    public Task<MoyasarResult<MoyasarInvoice>> FetchInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
        => _client.FetchInvoiceAsync(call, credentials.Value("secret_key") ?? "", invoiceId, ct);

    public Task<MoyasarResult<MoyasarInvoice>> CancelInvoiceAsync(
        ProviderCall call, StoreGatewayCredentials credentials, string invoiceId, CancellationToken ct = default)
        => _client.CancelInvoiceAsync(call, credentials.Value("secret_key") ?? "", invoiceId, ct);
}

public static class StoreGatewayExtensions
{
    public static IServiceCollection AddStoreGateways(this IServiceCollection services)
    {
        services.AddProviderHttp<NoonClient>((_, client) => client.Timeout = TimeSpan.FromSeconds(MoyasarClient.TimeoutSeconds * 2))
                .RedactLoggedHeaders(_ => true);
        services.AddTransient<NoonClient>();
        services.AddTransient<IStoreGateway>(sp => sp.GetRequiredService<NoonClient>());

        services.AddProviderHttp<PayFortClient>((_, client) => client.Timeout = TimeSpan.FromSeconds(MoyasarClient.TimeoutSeconds * 2))
                .RedactLoggedHeaders(_ => true);
        services.AddTransient<PayFortClient>();
        services.AddTransient<IStoreGateway>(sp => sp.GetRequiredService<PayFortClient>());

        services.AddProviderHttp<StripeClient>((_, client) => client.Timeout = TimeSpan.FromSeconds(MoyasarClient.TimeoutSeconds * 2))
                .RedactLoggedHeaders(_ => true);
        services.AddTransient<StripeClient>();
        services.AddTransient<IStoreGateway>(sp => sp.GetRequiredService<StripeClient>());

        services.AddProviderHttp<TapClient>((_, client) => client.Timeout = TimeSpan.FromSeconds(MoyasarClient.TimeoutSeconds * 2))
                .RedactLoggedHeaders(_ => true);
        services.AddTransient<TapClient>();
        services.AddTransient<IStoreGateway>(sp => sp.GetRequiredService<TapClient>());

        return services;
    }
}
