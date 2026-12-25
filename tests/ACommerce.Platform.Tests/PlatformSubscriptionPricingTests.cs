using Xunit;
using ACommerce.Kit.Subscriptions;

namespace ACommerce.Platform.Tests;

public sealed class PlatformSubscriptionPricingTests
{
    [Fact]
    public void Advertised_prices_are_100_monthly_or_1000_annual_in_usd()
    {
        Assert.Equal("USD", PlatformSubscriptionPricing.Currency);
        Assert.Equal(100m, PlatformSubscriptionPricing.MonthlyUsd);
        Assert.Equal(1000m, PlatformSubscriptionPricing.AnnualUsd);
        Assert.Equal(50, PlatformSubscriptionPricing.FirstMonthDiscountPercent);
        Assert.Equal(3, PlatformSubscriptionPricing.TrialDays);
        Assert.Equal(2, PlatformSubscriptionPricing.MaxTrialApps);
        Assert.Equal(2, PlatformSubscriptionPricing.MaxTrialRoles);
    }

    [Fact]
    public void First_month_discount_is_50_usd_for_monthly_and_annual_first_invoice()
    {
        Assert.Equal(50m, PlatformSubscriptionPricing.FirstInvoiceDiscountUsd);
        Assert.Equal(50m, PlatformSubscriptionPricing.MonthlyFirstInvoiceUsd);
        Assert.Equal(50m, PlatformSubscriptionPricing.FirstInvoiceUsd(annual: false));
        Assert.Equal(100m, PlatformSubscriptionPricing.RecurringUsd(annual: false));

        Assert.Equal(950m, PlatformSubscriptionPricing.AnnualFirstInvoiceUsd);
        Assert.Equal(950m, PlatformSubscriptionPricing.FirstInvoiceUsd(annual: true));
        Assert.Equal(1000m, PlatformSubscriptionPricing.RecurringUsd(annual: true));

        Assert.Equal(50m, PlatformSubscriptionPricing.FirstInvoiceDiscountFor(annual: false));
        Assert.Equal(50m, PlatformSubscriptionPricing.FirstInvoiceDiscountFor(annual: true));
    }
}
