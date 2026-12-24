using System.Security.Cryptography;
using ACommerce.Platform.Providers;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Modules.Capabilities;
using ACommerce.Templates.Customer.Marketplace.Services.Features;
using ACommerce.Templates.Customer.Marketplace.Services.Providers;
using ACommerce.Templates.Customer.Marketplace.Services.Shipping;
using Xunit;

namespace ACommerce.Platform.Tests;

public class CapabilityBindingTests
{
    private static ProviderVault NewVault()
        => ProviderVault.FromKek(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    [Fact]
    public void Keys_separate_surfaces_and_preserve_canonical_aliases()
    {
        var provider = CapabilityBindingEntry.KeyOf(
            ProviderCapabilities.Delivery, "provider_one", CapabilityBindingSurface.TenantProvider);
        var sameCapability = CapabilityBindingEntry.KeyOf(
            FeatureKeys.Shipping, "provider_two", CapabilityBindingSurface.TenantProvider);
        Assert.Equal(provider, sameCapability);

        var featureA = CapabilityBindingEntry.KeyOf(
            FeatureKeys.Shipping, "provider_one", CapabilityBindingSurface.Feature);
        var featureB = CapabilityBindingEntry.KeyOf(
            FeatureKeys.Shipping, "provider_two", CapabilityBindingSurface.Feature);
        Assert.NotEqual(featureA, featureB);
        Assert.NotEqual(provider, featureA);

        var owner = Guid.NewGuid();
        var vendor = CapabilityBindingEntry.KeyOf(
            ProviderCapabilities.Delivery, "provider_one", CapabilityBindingSurface.TenantProvider, owner);
        Assert.NotEqual(provider, vendor);
        Assert.NotEqual(vendor, CapabilityBindingEntry.KeyOf(
            ProviderCapabilities.Delivery, "provider_one", CapabilityBindingSurface.TenantProvider, Guid.NewGuid()));
    }

    [Fact]
    public void Aad_preserves_legacy_formats_for_every_surface()
    {
        const string tenant = "aad-shop";
        const string field = "secret_key";
        const string clear = "clear-secret";
        var vault = NewVault();

        var featureAad = FeatureBindSurface.AadFor(tenant, FeatureKeys.Sms, "provider_one", field);
        var feature = new CapabilityBindingEntry
        {
            CapabilityKey = FeatureKeys.Sms,
            SourceCapability = FeatureKeys.Sms,
            ProviderSlug = "provider_one",
            Surface = CapabilityBindingSurface.Feature,
            Values = new Dictionary<string, StoredValue>
            {
                [field] = StoredValue.Sealed(vault, CredentialKinds.SecretKey, clear, featureAad)
            }
        };
        Assert.Equal(featureAad, feature.AadFor(tenant, field));
        Assert.Equal(clear, feature.Unseal(tenant, field, vault));

        var providerAad = ProviderBindSurface.AadFor(tenant, ProviderCapabilities.Payments, field);
        var provider = CapabilityBindingEntry.FromTenantProvider(new TenantProviderBinding
        {
            Id = ProviderCapabilities.Payments,
            Slug = ProviderCapabilities.Payments,
            TenantSlug = tenant,
            ProviderSlug = "provider_one",
            Values = new Dictionary<string, StoredValue>
            {
                [field] = StoredValue.Sealed(vault, CredentialKinds.SecretKey, clear, providerAad)
            }
        });
        Assert.Equal(providerAad, provider.AadFor(tenant, field));
        Assert.Equal(clear, provider.Unseal(tenant, field, vault));

        var owner = Guid.NewGuid();
        var vendorAad = VendorShippingSurface.AadFor(tenant, field, owner);
        var vendor = CapabilityBindingEntry.FromTenantProvider(new TenantProviderBinding
        {
            Id = TenantProviderBinding.VendorEntryId(ProviderCapabilities.Delivery, owner),
            Slug = ProviderCapabilities.Delivery,
            TenantSlug = tenant,
            ProviderSlug = "provider_one",
            BoundBy = owner.ToString(),
            Values = new Dictionary<string, StoredValue>
            {
                [field] = StoredValue.Sealed(vault, CredentialKinds.SecretKey, clear, vendorAad)
            }
        });
        Assert.Equal(ProviderCapabilities.Delivery, vendor.SourceCapability);
        Assert.Equal(owner, vendor.ListingOwner);
        Assert.Equal(vendorAad, vendor.AadFor(tenant, field));
        Assert.Equal(clear, vendor.Unseal(tenant, field, vault));
    }

    [Fact]
    public void Converters_copy_sealed_values_without_reencrypting()
    {
        const string tenant = "convert-shop";
        const string field = "secret_key";
        var vault = NewVault();
        var owner = Guid.NewGuid();
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

        var providerAad = ProviderBindSurface.AadFor(tenant, ProviderCapabilities.Payments, field);
        var providerValue = StoredValue.Sealed(vault, CredentialKinds.SecretKey, "pay-secret", providerAad);
        var legacyProvider = new TenantProviderBinding
        {
            Id = ProviderCapabilities.Payments,
            Slug = ProviderCapabilities.Payments,
            TenantSlug = tenant,
            ProviderSlug = "provider_one",
            Status = TenantProviderBinding.StatusActive,
            Values = new Dictionary<string, StoredValue> { [field] = providerValue },
            BoundBy = "owner",
            BoundAt = now,
            WebhookId = "wh-1",
            WebhookRefusal = "none",
        };

        var vendorAad = VendorShippingSurface.AadFor(tenant, field, owner);
        var vendorValue = StoredValue.Sealed(vault, CredentialKinds.SecretKey, "vendor-secret", vendorAad);
        var legacyVendor = new TenantProviderBinding
        {
            Id = TenantProviderBinding.VendorEntryId(ProviderCapabilities.Delivery, owner),
            Slug = ProviderCapabilities.Delivery,
            TenantSlug = tenant,
            ProviderSlug = "provider_two",
            Status = TenantProviderBinding.StatusActive,
            Values = new Dictionary<string, StoredValue> { [field] = vendorValue },
            BoundBy = owner.ToString(),
            BoundAt = now,
        };

        var featureProvider = FeatureCatalog.FindProvider(
            FeatureKeys.Shipping, FeatureProviderSlugs.ShippingAramex)!;
        var featureField = featureProvider.Fields.First(f => f.Kind == CredentialKinds.SecretKey).Code;
        var featureAad = FeatureBindSurface.AadFor(
            tenant, FeatureKeys.Shipping, featureProvider.Slug, featureField);
        var featureValue = StoredValue.Sealed(
            vault, CredentialKinds.SecretKey, "carrier-secret", featureAad);

        var provider = CapabilityBindingEntry.FromTenantProvider(legacyProvider);
        Assert.Equal(tenant, legacyProvider.TenantSlug);
        Assert.Equal(providerValue.Cipher, provider.Values[field].Cipher);
        Assert.Equal(providerValue.Nonce, provider.Values[field].Nonce);
        Assert.Equal(providerValue.Tag, provider.Values[field].Tag);
        Assert.Equal(providerValue.KekVersion, provider.Values[field].KekVersion);
        Assert.Equal(providerValue.Aad, provider.Values[field].Aad);
        Assert.Equal(providerValue.Tail4, provider.Values[field].Tail4);
        Assert.Equal("wh-1", provider.WebhookId);
        Assert.Equal("none", provider.WebhookRefusal);
        Assert.Equal("pay-secret", provider.Unseal(tenant, field, vault));

        var vendor = CapabilityBindingEntry.FromTenantProvider(legacyVendor);
        Assert.Equal(owner, vendor.ListingOwner);
        Assert.Equal(vendorValue.Cipher, vendor.Values[field].Cipher);
        Assert.Equal(vendorAad, vendor.AadFor(tenant, field));
        Assert.Equal("vendor-secret", vendor.Unseal(tenant, field, vault));

        var feature = CapabilityBindingEntry.FromFeature(new FeatureBindingEntry
        {
            FeatureKey = FeatureKeys.Shipping,
            ProviderSlug = featureProvider.Slug,
            Status = FeatureBindingStatuses.Pending,
            Values = new Dictionary<string, StoredValue> { [featureField] = featureValue },
            BoundBy = "owner",
            BoundAt = now,
        });
        Assert.Equal(CapabilityBindingStatuses.Pending, feature.Status);
        Assert.Equal(featureValue.Aad, feature.Values[featureField].Aad);
        Assert.Equal(featureAad, feature.AadFor(tenant, featureField));
        Assert.Equal("carrier-secret", feature.Unseal(tenant, featureField, vault));
    }

    [Fact]
    public async Task Feature_binding_writes_only_the_unified_document()
    {
        const string tenant = "feature-phase3";
        var world = new DocWorld();
        var feature = FeatureCatalog.Find(FeatureKeys.Shipping)!;
        var provider = FeatureCatalog.FindProvider(
            FeatureKeys.Shipping, FeatureProviderSlugs.ShippingStandard)!;
        var values = new Dictionary<string, StoredValue>
        {
            ["carrier_name"] = StoredValue.Explicit(CredentialKinds.None, "standard-carrier")
        };
        var read = new FeatureBindSurface.Read(null, feature, provider, values);
        var service = new TenantFeatureService(world.Store);

        var bound = await service.BindProviderAsync(tenant, read, "owner");

        Assert.True(bound.Ok);
        Assert.Equal(1, world.SaveCalls);
        Assert.Equal(0, world.Wrote<FeatureConfigDocument>());
        Assert.Equal(1, world.Wrote<CapabilityBindingDocument>());

        var unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        var entry = unified.FindFeature(FeatureKeys.Shipping, provider.Slug)!;
        Assert.Equal(CapabilityBindingSurface.Feature, entry.Surface);
        Assert.Equal(tenant, unified.TenantSlug);
        Assert.Equal("standard-carrier", entry.Values["carrier_name"].Plain);

        var readBack = await service.ReadAsync(tenant);
        var restored = readBack.Entries[
            FeatureConfigDocument.EntryKey(FeatureKeys.Shipping, provider.Slug)];
        Assert.Equal("standard-carrier", restored.Values["carrier_name"].Plain);

        var savesBeforeRevoke = world.SaveCalls;
        var revoked = await service.RevokeAsync(tenant, FeatureKeys.Shipping, provider.Slug);
        Assert.NotNull(revoked);
        Assert.Equal(savesBeforeRevoke + 1, world.SaveCalls);
        unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        Assert.Equal(CapabilityBindingStatuses.Revoked,
            unified.FindFeature(FeatureKeys.Shipping, provider.Slug)!.Status);
    }

    [Fact]
    public async Task Feature_selection_writes_into_unified_document()
    {
        const string tenant = "feature-select-phase3";
        var world = new DocWorld();
        var service = new TenantFeatureService(world.Store);

        var result = await service.ApplySelectionsAsync(
            tenant,
            [(FeatureKeys.Shipping, new[] { FeatureProviderSlugs.ShippingExpress })],
            "owner");

        Assert.True(result.Ok);
        Assert.Equal(1, world.SaveCalls);
        var unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        var entry = unified.FindFeature(FeatureKeys.Shipping, FeatureProviderSlugs.ShippingExpress)!;
        Assert.Equal(CapabilityBindingStatuses.Pending, entry.Status);
        Assert.Equal("owner", entry.BoundBy);
    }

    [Fact]
    public async Task Provider_binding_writes_only_the_unified_document()
    {
        const string tenant = "provider-phase3";
        const string field = "secret_key";
        var world = new DocWorld();
        var vault = NewVault();
        var aad = ProviderBindSurface.AadFor(tenant, ProviderCapabilities.Payments, field);
        var sealedValue = StoredValue.Sealed(vault, CredentialKinds.SecretKey, "pay-secret", aad);
        var values = new Dictionary<string, StoredValue> { [field] = sealedValue };
        var service = new TenantProviderService(world.Store);

        var bound = await service.BindProviderAsync(
            tenant, ProviderCapabilities.Payments, "provider_one", values, "owner");

        Assert.Equal(ProviderCapabilities.Payments, bound.Id);
        Assert.Equal(1, world.SaveCalls);
        Assert.Equal(0, world.Wrote<TenantProviderBinding>());
        Assert.Equal(1, world.Wrote<CapabilityBindingDocument>());

        var unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        var entry = unified.FindProvider(ProviderCapabilities.Payments)!;
        Assert.Equal("provider_one", entry.ProviderSlug);
        Assert.Equal(sealedValue.Cipher, entry.Values[field].Cipher);
        Assert.Equal(sealedValue.Nonce, entry.Values[field].Nonce);
        Assert.Equal(sealedValue.Tag, entry.Values[field].Tag);
        Assert.Equal(sealedValue.Aad, entry.Values[field].Aad);
        Assert.Equal(aad, entry.AadFor(tenant, field));
        Assert.Equal("pay-secret", entry.Unseal(tenant, field, vault));

        var current = await service.CurrentAsync(tenant, ProviderCapabilities.Payments);
        Assert.NotNull(current);
        Assert.Equal("provider_one", current!.ProviderSlug);
        Assert.Equal(sealedValue.Cipher, current.Values[field].Cipher);
        Assert.Equal("pay-secret", current.Values[field].Unseal(vault, aad));

        var savesBeforeRevoke = world.SaveCalls;
        var revoked = await service.RevokeAsync(tenant, ProviderCapabilities.Payments);
        Assert.NotNull(revoked);
        Assert.Equal(TenantProviderBinding.StatusRevoked, revoked!.Status);
        Assert.Equal(savesBeforeRevoke + 1, world.SaveCalls);
        unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        Assert.Equal(CapabilityBindingStatuses.Revoked,
            unified.FindProvider(ProviderCapabilities.Payments)!.Status);
    }

    [Fact]
    public async Task Vendor_binding_writes_only_the_unified_document()
    {
        const string tenant = "vendor-phase3";
        var owner = Guid.NewGuid();
        var world = new DocWorld();
        var vault = NewVault();
        var field = VendorShippingSurface.RefreshField!;
        var aad = VendorShippingSurface.AadFor(tenant, field, owner);
        var sealedValue = StoredValue.Sealed(vault, CredentialKinds.SecretKey, "vendor-secret", aad);
        var values = new Dictionary<string, StoredValue> { [field] = sealedValue };
        var service = new TenantProviderService(world.Store);

        var bound = await service.BindVendorAsync(
            tenant, ProviderCapabilities.Delivery, owner, "provider_one",
            values, "wh-vendor", null, owner.ToString());

        Assert.Equal(TenantProviderBinding.VendorEntryId(ProviderCapabilities.Delivery, owner), bound.Id);
        Assert.Equal(1, world.SaveCalls);
        Assert.Equal(0, world.Wrote<TenantProviderBinding>());
        Assert.Equal(1, world.Wrote<CapabilityBindingDocument>());

        var unified = world.Read<CapabilityBindingDocument>(CapabilityBindingDocument.DocumentId)!;
        var entry = unified.FindVendor(ProviderCapabilities.Delivery, owner)!;
        Assert.Equal(owner, entry.ListingOwner);
        Assert.Equal(CapabilityBindingSurface.TenantProvider, entry.Surface);
        Assert.Equal(ProviderCapabilities.Delivery, entry.SourceCapability);
        Assert.Equal("wh-vendor", entry.WebhookId);
        Assert.Equal(aad, entry.AadFor(tenant, field));
        Assert.Equal("vendor-secret", entry.Unseal(tenant, field, vault));

        var readBack = await service.ReadVendorEntryAsync(
            tenant, ProviderCapabilities.Delivery, owner);
        Assert.False(readBack.Failed);
        Assert.NotNull(readBack.Entry);
        Assert.Equal(owner.ToString(), readBack.Entry!.BoundBy);
        Assert.Equal("vendor-secret", readBack.Entry.Values[field].Unseal(vault, aad));
    }
}
