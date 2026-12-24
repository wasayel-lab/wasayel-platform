using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Templates.Customer.Marketplace.Services.Features.Adapters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ACommerce.Platform.Tests;

public class CapabilityDispatchTests
{
    private sealed class RecordingHandler(string capability, params string[] slugs) : ICapabilityHandler
    {
        public string CapabilityKey => capability;
        public IReadOnlyCollection<string> ProviderSlugs => slugs;
        public CapabilityCall? LastCall { get; private set; }
        public bool Cancel { get; init; }
        public bool Throw { get; init; }

        public Task<CapabilityResult> HandleAsync(CapabilityCall call, CancellationToken ct = default)
        {
            LastCall = call;
            if (Cancel) throw new OperationCanceledException(ct);
            if (Throw) throw new InvalidOperationException("boom");
            return Task.FromResult(CapabilityResult.Success(call, "ok"));
        }
    }

    [Fact]
    public async Task Dispatcher_routes_calls_and_canonicalizes_aliases()
    {
        var handler = new RecordingHandler(FeatureKeys.Sms, "provider_one");
        var dispatcher = new CapabilityDispatcher([handler]);

        Assert.True(dispatcher.CanHandle("sms_otp", "provider_one"));
        Assert.False(dispatcher.CanHandle("sms_otp", "provider_two"));

        var result = await dispatcher.DispatchAsync(new CapabilityCall(
            "sms_otp", "provider_one", "store", CapabilityOperations.SmsSend,
            new Dictionary<string, object?> { ["text"] = "hello" }));

        Assert.True(result.Ok);
        Assert.Equal("sms", result.CapabilityKey);
        Assert.Equal("provider_one", result.ProviderSlug);
        Assert.Equal("ok", result.Output);
        Assert.NotNull(handler.LastCall);
        Assert.Equal("sms", handler.LastCall!.CapabilityKey);
    }

    [Fact]
    public async Task Dispatcher_reports_unknown_capability_and_missing_handler()
    {
        var dispatcher = new CapabilityDispatcher([new RecordingHandler(FeatureKeys.Sms, "provider_one")]);

        var unknown = await dispatcher.DispatchAsync(new CapabilityCall(
            "not_a_capability", "provider_one", "store", "anything"));
        Assert.False(unknown.Ok);
        Assert.Equal("capability_unknown", unknown.Error);

        var missing = await dispatcher.DispatchAsync(new CapabilityCall(
            FeatureKeys.Payments, "provider_one", "store", CapabilityOperations.PaymentInvoiceFetch));
        Assert.False(missing.Ok);
        Assert.Equal("capability_handler_missing", missing.Error);
    }

    [Fact]
    public async Task Dispatcher_maps_handler_failures_and_propagates_cancellation()
    {
        var failing = new RecordingHandler(FeatureKeys.Sms, "provider_one") { Throw = true };
        var dispatcher = new CapabilityDispatcher([failing]);
        var result = await dispatcher.DispatchAsync(new CapabilityCall(
            FeatureKeys.Sms, "provider_one", "store", CapabilityOperations.SmsSend));

        Assert.False(result.Ok);
        Assert.Equal(nameof(InvalidOperationException), result.Error);

        var cancelling = new CapabilityDispatcher(
        [
            new RecordingHandler(FeatureKeys.Email, "provider_one") { Cancel = true }
        ]);
        await Assert.ThrowsAsync<OperationCanceledException>(() => cancelling.DispatchAsync(
            new CapabilityCall(FeatureKeys.Email, "provider_one", "store", CapabilityOperations.EmailSend)));
    }

    [Fact]
    public void Adapters_cover_every_feature_provider_slug()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        using var sp = services.BuildServiceProvider();

        var handlers = new ICapabilityHandler[]
        {
            new SmsCapabilityHandler(sp),
            new EmailCapabilityHandler(sp),
            new NotificationCapabilityHandler(sp),
            new ShippingCapabilityHandler(sp.GetRequiredService<IServiceScopeFactory>()),
            new PaymentCapabilityHandler(
                new TenantProviderService(null!),
                ProviderVault.FromKek(null),
                sp,
                NullLoggerFactory.Instance),
        };

        AssertProviderCoverage(handlers, FeatureKeys.Sms);
        AssertProviderCoverage(handlers, FeatureKeys.Email);
        AssertProviderCoverage(handlers, FeatureKeys.Notifications);
        AssertProviderCoverage(handlers, FeatureKeys.Shipping);

        var payments = handlers.Single(h => h.CapabilityKey == FeatureKeys.Payments);
        Assert.Equal(
            CapabilityCatalog.ProvidersFor(FeatureKeys.Payments).Select(p => p.Slug)
                .OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            payments.ProviderSlugs.OrderBy(s => s, StringComparer.Ordinal).ToArray());

        var dispatcher = new CapabilityDispatcher(handlers);
        Assert.Empty(dispatcher.Snapshot().GroupBy(x => x).Where(g => g.Count() > 1));
    }

    private static void AssertProviderCoverage(ICapabilityHandler[] handlers, string capabilityKey)
    {
        var handler = handlers.Single(h => h.CapabilityKey == capabilityKey);
        var expected = FeatureCatalog.ProvidersFor(capabilityKey)
            .Select(p => p.Slug)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected, handler.ProviderSlugs.OrderBy(s => s, StringComparer.Ordinal).ToArray());
    }
}
