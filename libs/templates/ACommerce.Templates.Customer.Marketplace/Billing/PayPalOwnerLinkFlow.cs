using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Audit;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;
using Marten;
using Microsoft.AspNetCore.Http;

namespace ACommerce.Templates.Customer.Marketplace.Billing;

/// <summary>
/// <para><b>تَوليدُ رابِطِ اشتِراكِ PayPal مِن ناحِيَةِ صاحِبِ المَتجَر</b> —
/// نَفسُ خُطَّةِ كاتِبانِ المُشرِف، بِحارِسِ المَتجَر لا بِحارِسِ المَنَصَّة،
/// وبِنَفسِ الثَوابِتِ وَحدَها: خُطَّةُ PayPal المَربوطَةُ بِباقَةِ المَتجَر،
/// و<c>custom_id</c> سلاجُ المَتجَر، ومِفتاحُ مَرَّةٍ واحِدَةٍ مُشتَقٌّ مِن
/// الاثنَينِ — فَلا يَختَلِفُ إلّا مُعَرِّفُ المَتجَر.</para>
/// </summary>
public static class PayPalOwnerLinkFlow
{
    public static async Task<IResult> RequestAsync(
        string slug, IDocumentSession session, StudioAuth auth,
        PayPalGateway paypal, AuditWriter audit, string origin, CancellationToken ct = default)
    {
        var plan = await session.LoadAsync<TenantPlan>(slug, ct);
        var bound = string.IsNullOrWhiteSpace(plan?.PlanId)
            ? null
            : await session.LoadAsync<PlatformPlanPayPal>(plan!.PlanId, ct);
        var payPalPlanId = PlatformPlanPayPalBinding.Resolve(
            PlatformPlanCatalog.Find(plan?.PlanId), bound);
        if (PayPalSurface.LinkRefusal(plan, paypal.IsConfigured, payPalPlanId) is { } refusal)
            return PayPalSurface.OwnerLinkFailed(refusal);

        var by = auth.UserId is { } id ? $"studio · {id}" : "tenant-admin";
        var key = PayPalSurface.LinkKey(slug, payPalPlanId!);
        var result = await paypal.CreateSubscriptionAsync(
            ProviderCall.ForChannel(OutboundUnits.BillingPayPalLinkCreate, slug, key),
            payPalPlanId!, slug, key,
            PayPalOrderPolicy.ReturnUrl(origin, slug),
            PayPalOrderPolicy.CancelUrl(origin, slug), ct);

        if (!string.IsNullOrWhiteSpace(result.FailureReason))
            return PayPalSurface.OwnerLinkFailed(PayPalFailure.ScreenCode(result.FailureReason));

        if (!PayPalBillingService.SaveApproveLink(
                session, plan, result, by, DateTime.UtcNow, payPalPlanId))
            return PayPalSurface.OwnerLinkFailed(PayPalSurface.LinkRefused);

        await session.SaveChangesAsync(ct);
        await audit.WriteAsync(slug, auth.UserId, by,
            PayPalBillingService.LinkAuditAction,
            "Tenant", slug, note: result.SubscriptionId);
        return Results.Redirect(result.ApproveUrl!);
    }
}
