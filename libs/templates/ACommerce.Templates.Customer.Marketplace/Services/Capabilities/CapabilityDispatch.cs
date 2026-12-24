using ACommerce.Templates.Customer.Marketplace.Services.Features;

namespace ACommerce.Templates.Customer.Marketplace.Services.Capabilities;

public static class CapabilityOperations
{
    public const string SmsSend = "sms.send";
    public const string EmailSend = "email.send";
    public const string NotificationDeliver = "notifications.deliver";
    public const string ShippingShip = "shipping.ship";
    public const string PaymentInvoiceCreate = "payments.invoice.create";
    public const string PaymentInvoiceFetch = "payments.invoice.fetch";
    public const string PaymentInvoiceCancel = "payments.invoice.cancel";
}

public sealed record CapabilityCall(
    string CapabilityKey,
    string? ProviderSlug,
    string TenantSlug,
    string Operation,
    IReadOnlyDictionary<string, object?>? Input = null)
{
    public T? Arg<T>(string name)
        => Input is not null && Input.TryGetValue(name, out var value) && value is T typed
            ? typed
            : default;
}

public sealed record CapabilityResult(
    bool Ok,
    string CapabilityKey,
    string? ProviderSlug,
    string? Error,
    object? Output = null)
{
    public static CapabilityResult Success(CapabilityCall call, object? output = null)
        => new(true, CapabilityCatalog.CanonicalKey(call.CapabilityKey), call.ProviderSlug, null, output);

    public static CapabilityResult Failed(CapabilityCall call, string error, object? output = null)
        => new(false, CapabilityCatalog.CanonicalKey(call.CapabilityKey), call.ProviderSlug, error, output);
}

public interface ICapabilityHandler
{
    string CapabilityKey { get; }

    IReadOnlyCollection<string> ProviderSlugs { get; }

    Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default);
}

public sealed class CapabilityDispatcher
{
    private readonly IReadOnlyList<ICapabilityHandler> _handlers;

    public CapabilityDispatcher(IEnumerable<ICapabilityHandler>? handlers = null)
        => _handlers = (handlers ?? []).ToArray();

    public IReadOnlyList<ICapabilityHandler> Handlers => _handlers;

    public bool CanHandle(string capabilityKey, string? providerSlug)
        => FindHandler(capabilityKey, providerSlug) is not null;

    public IReadOnlyList<(string CapabilityKey, string ProviderSlug)> Snapshot()
        => _handlers
            .SelectMany(h => h.ProviderSlugs.Select(p => (CapabilityCatalog.CanonicalKey(h.CapabilityKey), p)))
            .Distinct()
            .OrderBy(x => x.Item1, StringComparer.Ordinal)
            .ThenBy(x => x.Item2, StringComparer.Ordinal)
            .ToList();

    public async Task<CapabilityResult> DispatchAsync(CapabilityCall call, CancellationToken ct = default)
    {
        var canonical = CapabilityCatalog.CanonicalKey(call.CapabilityKey);
        if (CapabilityCatalog.Find(canonical) is null)
            return CapabilityResult.Failed(call, "capability_unknown");

        var handler = FindHandler(canonical, call.ProviderSlug);
        if (handler is null)
            return CapabilityResult.Failed(call, "capability_handler_missing");

        var normalized = call with { CapabilityKey = canonical };
        try
        {
            return await handler.HandleAsync(normalized, ct) with { CapabilityKey = canonical };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return CapabilityResult.Failed(call, ex.GetType().Name);
        }
    }

    private ICapabilityHandler? FindHandler(string capabilityKey, string? providerSlug)
    {
        var canonical = CapabilityCatalog.CanonicalKey(capabilityKey);
        if (string.IsNullOrWhiteSpace(providerSlug))
            return null;

        return _handlers.FirstOrDefault(h =>
            string.Equals(CapabilityCatalog.CanonicalKey(h.CapabilityKey), canonical, StringComparison.Ordinal)
            && h.ProviderSlugs.Contains(providerSlug, StringComparer.Ordinal));
    }
}

public static class FeatureCapabilityKeys
{
    public const string Sms = FeatureKeys.Sms;
    public const string Email = FeatureKeys.Email;
    public const string Notifications = FeatureKeys.Notifications;
    public const string Shipping = FeatureKeys.Shipping;
    public const string Payments = FeatureKeys.Payments;
}
