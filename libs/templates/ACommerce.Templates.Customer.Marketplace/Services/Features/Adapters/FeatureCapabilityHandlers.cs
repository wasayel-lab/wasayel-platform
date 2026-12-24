using ACommerce.Kit.Payments;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Deals;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features.Adapters;

public sealed class SmsCapabilityHandler(IServiceProvider sp) : ICapabilityHandler
{
    public string CapabilityKey => FeatureKeys.Sms;

    public IReadOnlyCollection<string> ProviderSlugs { get; } =
        FeatureSlugs.For(FeatureKeys.Sms);

    public async Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default)
    {
        var entry = call.Arg<FeatureBindingEntry>("entry");
        if (entry is null) return CapabilityResult.Failed(call, "feature_binding_missing");
        var phone = call.Arg<string>("phone") ?? "";
        var text = call.Arg<string>("text") ?? "";
        var result = await sp.GetRequiredService<FeatureDispatchService>()
            .SendSmsViaProviderAsync(call.TenantSlug, entry, phone, text, ct);
        return result.Ok
            ? CapabilityResult.Success(call, result)
            : CapabilityResult.Failed(call, result.Error ?? "sms_failed", result);
    }
}

public sealed class EmailCapabilityHandler(IServiceProvider sp) : ICapabilityHandler
{
    public string CapabilityKey => FeatureKeys.Email;

    public IReadOnlyCollection<string> ProviderSlugs { get; } =
        FeatureSlugs.For(FeatureKeys.Email);

    public async Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default)
    {
        var entry = call.Arg<FeatureBindingEntry>("entry");
        if (entry is null) return CapabilityResult.Failed(call, "feature_binding_missing");
        var email = call.Arg<string>("email") ?? "";
        var subject = call.Arg<string>("subject") ?? "";
        var text = call.Arg<string>("text") ?? "";
        var result = await sp.GetRequiredService<FeatureDispatchService>()
            .SendEmailViaProviderAsync(call.TenantSlug, entry, email, subject, text, ct);
        return result.Ok
            ? CapabilityResult.Success(call, result)
            : CapabilityResult.Failed(call, result.Error ?? "email_failed", result);
    }
}

public sealed class NotificationCapabilityHandler(IServiceProvider sp) : ICapabilityHandler
{
    public string CapabilityKey => FeatureKeys.Notifications;

    public IReadOnlyCollection<string> ProviderSlugs { get; } =
        FeatureSlugs.For(FeatureKeys.Notifications);

    public async Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default)
    {
        var entry = call.Arg<FeatureBindingEntry>("entry");
        if (entry is null) return CapabilityResult.Failed(call, "feature_binding_missing");
        var results = await sp.GetRequiredService<FeatureDispatchService>()
            .SendNotificationViaProviderAsync(call.TenantSlug, entry,
                call.Arg<string>("phone"), call.Arg<string>("email"),
                call.Arg<string>("subject") ?? "", call.Arg<string>("text") ?? "", ct);
        var failed = results.FirstOrDefault(r => !r.Ok);
        return failed is null
            ? CapabilityResult.Success(call, results)
            : CapabilityResult.Failed(call, failed.Error ?? "notification_failed", results);
    }
}

public sealed class ShippingCapabilityHandler(IServiceScopeFactory scopes) : ICapabilityHandler
{
    public string CapabilityKey => FeatureKeys.Shipping;

    public IReadOnlyCollection<string> ProviderSlugs { get; } =
        FeatureSlugs.For(FeatureKeys.Shipping);

    public async Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default)
    {
        var deal = call.Arg<Deal>("deal");
        var entry = call.Arg<FeatureBindingEntry>("entry");
        var city = call.Arg<string>("city") ?? "";
        if (deal is null || entry is null) return CapabilityResult.Failed(call, "shipping_input_missing");

        using var scope = scopes.CreateScope();
        var shipping = scope.ServiceProvider.GetRequiredService<FeatureShippingService>();
        var result = await shipping.ShipViaProviderAsync(call.TenantSlug, deal, entry, city, ct);
        return result.Ok
            ? CapabilityResult.Success(call, result)
            : CapabilityResult.Failed(call, result.Error ?? "shipping_failed", result);
    }
}

public sealed class PaymentCapabilityHandler : ICapabilityHandler
{
    private readonly TenantProviderService _providers;
    private readonly ProviderVault _vault;
    private readonly IServiceProvider _sp;
    private readonly ILogger _log;

    public PaymentCapabilityHandler(
        TenantProviderService providers,
        ProviderVault vault,
        IServiceProvider sp,
        ILoggerFactory loggers)
    {
        _providers = providers;
        _vault = vault;
        _sp = sp;
        _log = loggers.CreateLogger("PaymentCapabilityHandler");
    }

    public string CapabilityKey => FeatureKeys.Payments;

    public IReadOnlyCollection<string> ProviderSlugs { get; } =
        FeatureSlugs.All(FeatureKeys.Payments);

    public async Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default)
    {
        var selected = await GatewayPayments.GatewayForAsync(
            _providers, _vault, _log, call.TenantSlug, Gateways(), ct);
        if (selected is null) return CapabilityResult.Failed(call, MoyasarFailures.NotConfigured);

        return call.Operation switch
        {
            CapabilityOperations.PaymentInvoiceCreate => await CreateInvoiceAsync(call, selected, ct),
            CapabilityOperations.PaymentInvoiceFetch => await FetchInvoiceAsync(call, selected, ct),
            CapabilityOperations.PaymentInvoiceCancel => await CancelInvoiceAsync(call, selected, ct),
            _ => CapabilityResult.Failed(call, "capability_operation_unknown")
        };
    }

    private async Task<CapabilityResult> CreateInvoiceAsync(
        CapabilityCall call, StoreGatewaySelection selected, CancellationToken ct)
    {
        var draft = call.Arg<MoyasarInvoiceDraft>("draft");
        if (draft is null) return CapabilityResult.Failed(call, MoyasarFailures.Invalid);
        var firstDeal = call.Arg<Guid>("firstDealId");
        var result = await selected.Gateway.CreateInvoiceAsync(
            GatewayCalls.Create(call.TenantSlug, firstDeal), selected.Credentials, draft, ct);
        return result.Ok
            ? CapabilityResult.Success(call, result)
            : CapabilityResult.Failed(call, result.Failure?.Code ?? "gateway_failed", result);
    }

    private async Task<CapabilityResult> FetchInvoiceAsync(
        CapabilityCall call, StoreGatewaySelection selected, CancellationToken ct)
    {
        var invoiceId = call.Arg<string>("invoiceId");
        if (string.IsNullOrWhiteSpace(invoiceId)) return CapabilityResult.Failed(call, MoyasarFailures.Invalid);
        var purpose = call.Arg<string>("purpose") ?? GatewayCalls.Verify;
        var trigger = call.Arg<string>("trigger");
        var result = await selected.Gateway.FetchInvoiceAsync(
            GatewayCalls.Fetch(call.TenantSlug, invoiceId, purpose, trigger), selected.Credentials, invoiceId, ct);
        return result.Ok
            ? CapabilityResult.Success(call, result)
            : CapabilityResult.Failed(call, result.Failure?.Code ?? "gateway_failed", result);
    }

    private async Task<CapabilityResult> CancelInvoiceAsync(
        CapabilityCall call, StoreGatewaySelection selected, CancellationToken ct)
    {
        var invoiceId = call.Arg<string>("invoiceId");
        if (string.IsNullOrWhiteSpace(invoiceId)) return CapabilityResult.Failed(call, MoyasarFailures.Invalid);
        var result = await selected.Gateway.CancelInvoiceAsync(
            GatewayCalls.Cancel(call.TenantSlug, invoiceId), selected.Credentials, invoiceId, ct);
        return result.Ok
            ? CapabilityResult.Success(call, result)
            : CapabilityResult.Failed(call, result.Failure?.Code ?? "gateway_failed", result);
    }

    private IReadOnlyDictionary<string, IStoreGateway> Gateways()
        => GatewayPayments.GatewayMap(
            _sp.GetService<MoyasarClient>(),
            _sp.GetServices<IStoreGateway>());
}

internal static class FeatureSlugs
{
    public static IReadOnlyCollection<string> For(string capabilityKey)
        => CapabilityCatalog.ProvidersFor(capabilityKey)
            .Where(p => p.Surface == CapabilityBindingSurface.Feature)
            .Select(p => p.Slug)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public static IReadOnlyCollection<string> All(string capabilityKey)
        => CapabilityCatalog.ProvidersFor(capabilityKey)
            .Select(p => p.Slug)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
}
