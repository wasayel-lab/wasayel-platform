using System.Security.Cryptography;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Modules.Capabilities;
using Xunit;

namespace ACommerce.Platform.Tests;

public class FeatureLayerTests
{
    private static ProviderVault Vault()
        => ProviderVault.FromKek(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    private static FeatureBindingEntry Shipping(string slug, string status = FeatureBindingStatuses.Active)
        => new() { FeatureKey = FeatureKeys.Shipping, ProviderSlug = slug, Status = status };

    [Fact]
    public void Catalog_encodes_the_three_cardinalities_and_keeps_payments_canonical()
    {
        var payments = FeatureCatalog.Find(FeatureKeys.Payments);
        Assert.NotNull(payments);
        Assert.Equal(FeatureCardinality.Single, payments!.Cardinality);
        Assert.True(payments.ManagedCanonically);
        Assert.Empty(payments.Providers);
        Assert.DoesNotContain(FeatureKeys.Payments, FeatureCatalog.ConfigurableKeys);

        Assert.Equal(FeatureCardinality.PerOperation, FeatureCatalog.Find(FeatureKeys.Shipping)!.Cardinality);
        Assert.Equal(FeatureCardinality.Fanout, FeatureCatalog.Find(FeatureKeys.Sms)!.Cardinality);
        Assert.Equal(FeatureCardinality.Fanout, FeatureCatalog.Find(FeatureKeys.Email)!.Cardinality);
        Assert.Equal(FeatureCardinality.Fanout, FeatureCatalog.Find(FeatureKeys.Notifications)!.Cardinality);

        Assert.Equal(
            new[] { FeatureKeys.Email, FeatureKeys.Notifications, FeatureKeys.Shipping, FeatureKeys.Sms },
            FeatureCatalog.ConfigurableKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Catalog_provider_slugs_fields_and_kinds_are_valid_and_unique()
    {
        var allProviders = FeatureCatalog.All.SelectMany(f => f.Providers).ToList();
        Assert.NotEmpty(allProviders);

        var slugs = allProviders.Select(p => p.Slug).ToList();
        Assert.Equal(slugs.Count, slugs.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(slugs.Count, FeatureCatalog.AllProviderSlugs.Count);

        foreach (var feature in FeatureCatalog.All)
        {
            foreach (var provider in feature.Providers)
            {
                Assert.Equal(feature.Key, provider.FeatureKey);
                Assert.False(string.IsNullOrWhiteSpace(provider.Slug));

                var codes = provider.Fields.Select(f => f.Code).ToList();
                Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
                foreach (var field in provider.Fields)
                {
                    Assert.False(string.IsNullOrWhiteSpace(field.Code));
                    Assert.Contains(field.Kind, CredentialKinds.All);
                }
            }
        }
    }

    [Fact]
    public void Providers_that_need_secrets_are_withheld_when_the_vault_is_unavailable()
    {
        Assert.True(FeatureBindSurface.NeedsVault(
            FeatureCatalog.FindProvider(FeatureKeys.Sms, FeatureProviderSlugs.SmsTwilioPrimary)!));
        Assert.True(FeatureBindSurface.NeedsVault(
            FeatureCatalog.FindProvider(FeatureKeys.Email, FeatureProviderSlugs.EmailBrevo)!));
        Assert.False(FeatureBindSurface.NeedsVault(
            FeatureCatalog.FindProvider(FeatureKeys.Shipping, FeatureProviderSlugs.ShippingStandard)!));

        var shipping = FeatureCatalog.Find(FeatureKeys.Shipping)!;
        var sms = FeatureCatalog.Find(FeatureKeys.Sms)!;
        var vault = Vault();

        var shippableWithoutVault = shipping.Providers.Where(p => !FeatureBindSurface.NeedsVault(p)).ToList();
        Assert.NotEmpty(shippableWithoutVault);
        Assert.True(shippableWithoutVault.Count < shipping.Providers.Count);
        Assert.Equal(shippableWithoutVault.Count, FeatureBindSurface.Offered(shipping, null).Count);
        Assert.Equal(shipping.Providers.Count, FeatureBindSurface.Offered(shipping, vault).Count);
        Assert.Empty(FeatureBindSurface.Offered(sms, null));
        Assert.Equal(sms.Providers.Count, FeatureBindSurface.Offered(sms, vault).Count);
    }

    [Fact]
    public void Bind_refuses_unknown_features_providers_and_canonical_payments()
    {
        var vault = Vault();

        Assert.Equal(FeatureBindSurface.FeatureUnknown,
            FeatureBindSurface.FromForm("made_up", "anything", _ => "x", "demo", vault).RefusalCode);
        Assert.Equal(FeatureBindSurface.PaymentManagedCanonically,
            FeatureBindSurface.FromForm(FeatureKeys.Payments, "anything", _ => "x", "demo", vault).RefusalCode);
        Assert.Equal(FeatureBindSurface.ProviderUnknown,
            FeatureBindSurface.FromForm(FeatureKeys.Shipping, "made_up_carrier", _ => "x", "demo", vault).RefusalCode);
        Assert.Equal(FeatureBindSurface.VaultUnavailable,
            FeatureBindSurface.FromForm(FeatureKeys.Sms, FeatureProviderSlugs.SmsTwilioPrimary, _ => "x", "demo", null).RefusalCode);
    }

    [Fact]
    public void Bind_refuses_missing_required_fields_and_seals_secret_fields_with_feature_aad()
    {
        var missing = FeatureBindSurface.FromForm(
            FeatureKeys.Shipping, FeatureProviderSlugs.ShippingStandard, _ => "", "demo", null);
        Assert.Equal(ProviderValueValidator.Required, missing.RefusalCode);

        const string clearToken = "not-a-real-token-9876";
        var vault = Vault();
        var read = FeatureBindSurface.FromForm(
            FeatureKeys.Sms,
            FeatureProviderSlugs.SmsTwilioPrimary,
            code => code switch
            {
                "account_sid" => "AC-test",
                "auth_token" => clearToken,
                "from_number" => "+10000000000",
                _ => null
            },
            "demo-store",
            vault);

        Assert.Null(read.RefusalCode);
        Assert.NotNull(read.Feature);
        Assert.NotNull(read.Provider);
        Assert.Equal(3, read.Values.Count);

        var secret = read.Values["auth_token"];
        Assert.True(secret.IsSealed);
        Assert.Null(secret.Plain);
        Assert.Equal(CredentialKinds.SecretKey, secret.Kind);
        Assert.Equal(
            FeatureBindSurface.AadFor("demo-store", FeatureKeys.Sms,
                FeatureProviderSlugs.SmsTwilioPrimary, "auth_token"),
            secret.Aad);

        Assert.DoesNotContain(clearToken, FeatureBindSurface.Display(secret));
        Assert.DoesNotContain(clearToken, secret.ToString());

        var entry = new FeatureBindingEntry
        {
            FeatureKey = FeatureKeys.Sms,
            ProviderSlug = FeatureProviderSlugs.SmsTwilioPrimary,
            Status = FeatureBindingStatuses.Active,
            Values = read.Values.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)
        };

        var audit = FeatureBindSurface.AuditLine(entry);
        Assert.DoesNotContain(clearToken, audit);
        Assert.DoesNotContain(secret.Cipher!, audit);
        Assert.False(string.IsNullOrWhiteSpace(FeatureBindSurface.Display(read.Values["account_sid"])));

        Assert.Equal(clearToken, TenantFeatureService.Unseal(entry, "auth_token", vault, "demo-store"));
        Assert.Throws<CryptographicException>(
            () => TenantFeatureService.Unseal(entry, "auth_token", vault, "other-store"));
    }

    [Fact]
    public void Shipping_resolves_one_carrier_per_operation_and_reports_ambiguity()
    {
        var standard = Shipping(FeatureProviderSlugs.ShippingStandard);
        var express = Shipping(FeatureProviderSlugs.ShippingExpress);
        var pending = Shipping(FeatureProviderSlugs.ShippingFreight, FeatureBindingStatuses.Pending);
        var sms = new FeatureBindingEntry
        {
            FeatureKey = FeatureKeys.Sms,
            ProviderSlug = FeatureProviderSlugs.SmsTwilioPrimary,
            Status = FeatureBindingStatuses.Active
        };
        var entries = new[] { standard, express, pending, sms };

        var chosen = TenantFeatureService.ResolveShipping(entries, FeatureProviderSlugs.ShippingExpress);
        Assert.Equal(ShippingResolutionStatus.Ok, chosen.Status);
        Assert.Same(express, chosen.Entry);
        Assert.Equal(2, chosen.Active.Count);

        var ambiguous = TenantFeatureService.ResolveShipping(entries, null);
        Assert.Equal(ShippingResolutionStatus.Ambiguous, ambiguous.Status);
        Assert.Null(ambiguous.Entry);

        var notActive = TenantFeatureService.ResolveShipping(entries, FeatureProviderSlugs.ShippingFreight);
        Assert.Equal(ShippingResolutionStatus.NotActive, notActive.Status);
        Assert.Null(notActive.Entry);

        var single = TenantFeatureService.ResolveShipping(new[] { standard, pending }, null);
        Assert.Equal(ShippingResolutionStatus.Ok, single.Status);
        Assert.Same(standard, single.Entry);

        var none = TenantFeatureService.ResolveShipping(new[] { pending, sms }, null);
        Assert.Equal(ShippingResolutionStatus.None, none.Status);
        Assert.Null(none.Entry);
    }
}
