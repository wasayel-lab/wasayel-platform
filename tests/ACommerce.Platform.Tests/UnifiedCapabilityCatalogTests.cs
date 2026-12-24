using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using Xunit;
using Xunit.Abstractions;

namespace ACommerce.Platform.Tests;

public class UnifiedCapabilityCatalogTests(ITestOutputHelper output)
{
    [Fact]
    public void Unified_catalog_is_clean_and_loses_no_provider()
    {
        var issues = CapabilityCatalog.Validate();
        output.WriteLine($"capabilities={CapabilityCatalog.All.Count}, providers={CapabilityCatalog.All.Sum(c => c.Providers.Count)}");
        Assert.Empty(issues);

        var unifiedSlugs = CapabilityCatalog.All.SelectMany(c => c.Providers)
            .Select(p => p.Slug).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        var expected = FeatureCatalog.AllProviderSlugs
            .Concat(ProviderCatalog.Definitions.Select(d => d.Slug))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected, unifiedSlugs);

        Assert.True(unifiedSlugs.Length >= FeatureCatalog.AllProviderSlugs.Count + ProviderCatalog.Definitions.Count);
    }

    [Fact]
    public void Every_feature_and_provider_capability_has_one_canonical_descriptor()
    {
        foreach (var feature in FeatureCatalog.All)
        {
            var descriptor = CapabilityCatalog.Find(feature.Key);
            Assert.NotNull(descriptor);
            Assert.Equal(feature.Key, descriptor!.Key);
            Assert.Equal(feature.Key, descriptor.FeatureKey);
            Assert.Equal(feature.ManagedCanonically, descriptor.ManagedCanonically);
            Assert.Equal(feature.Providers.Count, descriptor.Providers.Count(p => p.Surface == CapabilityBindingSurface.Feature));
        }

        foreach (var capability in ProviderCapabilities.All)
        {
            var descriptor = CapabilityCatalog.Find(capability);
            Assert.NotNull(descriptor);
            var expected = ProviderCatalog.Definitions.Where(d => d.Capability == capability).Select(d => d.Slug);
            foreach (var slug in expected)
                Assert.NotNull(CapabilityCatalog.FindProvider(capability, slug));
        }

        foreach (var definition in ProviderCatalog.Definitions)
        {
            var provider = CapabilityCatalog.FindProvider(definition.Capability, definition.Slug);
            Assert.NotNull(provider);
            Assert.Same(provider, CapabilityCatalog.FindProviderBySlug(definition.Slug));
            Assert.Equal(definition.Slug, provider!.Slug);
            Assert.Equal(definition.HighestFieldKind, provider.BindingKind);
            Assert.Equal(definition.Credential.Fields.Count, provider.Fields.Count);
            Assert.Equal(definition.IsTenantBindable, provider.IsTenantBindable);
        }
    }

    [Fact]
    public void Legacy_capability_aliases_resolve_to_the_canonical_family()
    {
        Assert.Equal("sms", CapabilityCatalog.CanonicalKey("sms_otp"));
        Assert.Equal("email", CapabilityCatalog.CanonicalKey("email_otp"));
        Assert.Equal("shipping", CapabilityCatalog.CanonicalKey("delivery"));
        Assert.Equal("payments", CapabilityCatalog.CanonicalKey("payments"));

        Assert.Same(CapabilityCatalog.Find("sms"), CapabilityCatalog.Find("sms_otp"));
        Assert.Same(CapabilityCatalog.Find("email"), CapabilityCatalog.Find("email_otp"));
        Assert.Same(CapabilityCatalog.Find("shipping"), CapabilityCatalog.Find("delivery"));

        Assert.Contains("sms_otp", CapabilityCatalog.Find("sms")!.Aliases);
        Assert.Contains("delivery", CapabilityCatalog.Find("shipping")!.Aliases);
        Assert.Null(CapabilityCatalog.Find("not_a_capability"));
        Assert.Throws<ArgumentException>(() => CapabilityCatalog.Require("not_a_capability"));
    }

    [Fact]
    public void Payments_stay_canonical_single_and_keep_provider_definitions_visible()
    {
        var payments = CapabilityCatalog.Find(FeatureKeys.Payments)!;
        Assert.Equal(CapabilityCardinality.Single, payments.Cardinality);
        Assert.True(payments.ManagedCanonically);
        Assert.All(payments.Providers, p => Assert.Equal(CapabilityBindingSurface.TenantProvider, p.Surface));
        Assert.NotEmpty(payments.Providers);
        Assert.DoesNotContain(payments.Providers, p => p.Surface == CapabilityBindingSurface.Feature);
    }

    [Fact]
    public void Cardinalities_follow_the_legacy_feature_contract()
    {
        Assert.Equal(CapabilityCardinality.Single, CapabilityCatalog.Find(FeatureKeys.Payments)!.Cardinality);
        Assert.Equal(CapabilityCardinality.PerOperation, CapabilityCatalog.Find(FeatureKeys.Shipping)!.Cardinality);
        Assert.Equal(CapabilityCardinality.Fanout, CapabilityCatalog.Find(FeatureKeys.Sms)!.Cardinality);
        Assert.Equal(CapabilityCardinality.Fanout, CapabilityCatalog.Find(FeatureKeys.Email)!.Cardinality);
        Assert.Equal(CapabilityCardinality.Fanout, CapabilityCatalog.Find(FeatureKeys.Notifications)!.Cardinality);
        Assert.Equal(CapabilityCardinality.Single, CapabilityCatalog.Find(ProviderCapabilities.Files)!.Cardinality);
        Assert.Equal(CapabilityCardinality.Single, CapabilityCatalog.Find(ProviderCapabilities.Cache)!.Cardinality);
    }

    [Fact]
    public void Catalog_is_sorted_and_has_arabic_labels_for_every_capability_and_provider()
    {
        Assert.Equal(CapabilityCatalog.AllKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray(), CapabilityCatalog.AllKeys);
        foreach (var capability in CapabilityCatalog.All)
        {
            Assert.True(ProviderText.HasArabic(capability.Label), capability.Key);
            Assert.All(capability.Providers, p => Assert.True(ProviderText.HasArabic(p.Label), p.Slug));
        }
    }
}
