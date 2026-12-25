using System.Globalization;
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
/// <para><b>طَلَبُ دَفعٍ لِصاحِبِ المَتجَرِ بِالأَسعارِ المُعلَنَة</b> —
/// شَهريّاً أَو سَنَوِيّاً، بِلا خُطَّةِ PayPal مُعَدَّةٍ سَلَفاً ولا
/// استِحقاقِ مُعامَلاتٍ مَرجِعِيَّة. المَبلَغُ والمُدَّةُ مِن
/// <see cref="PlatformSubscriptionPricing"/> وَحدَها، لا مِنَ النَموذَج.</para>
/// </summary>
public static class PayPalOwnerOrderFlow
{
    public static bool IsAnnual(string? cycle)
        => string.Equals(cycle?.Trim(), "annual", StringComparison.OrdinalIgnoreCase);

    /// <summary>أَوَّلُ فاتورَةٍ حينَ تَكونُ الباقَةُ تَجرِبَةً أَو لَم تُضَبَّط بَعد؛
    /// وبَعدَ أَوَّلِ دَفعٍ مُؤَكَّدٍ يَتحَوَّلُ <c>SetBy</c> فَتَصيرُ الفاتورَةُ كامِلَة.</summary>
    public static bool IsFirstInvoice(TenantPlan? plan)
        => plan is null || string.Equals(plan.SetBy, StudioTrialPolicy.TrialSetBy, StringComparison.Ordinal);

    public static PayPalOrderDraft DraftFor(string slug, TenantPlan? plan, string? cycle)
    {
        var annual = IsAnnual(cycle);
        var amount = IsFirstInvoice(plan)
            ? PlatformSubscriptionPricing.FirstInvoiceUsd(annual)
            : PlatformSubscriptionPricing.RecurringUsd(annual);
        var days = annual ? 365 : 30;
        return PayPalOrderPolicy.ReadDraft(
            slug, plan?.PlanId,
            amount.ToString("0.##", CultureInfo.InvariantCulture),
            PlatformSubscriptionPricing.Currency,
            days.ToString(CultureInfo.InvariantCulture),
            annual ? "Wasayel subscription (annual)" : "Wasayel subscription (monthly)",
            PayPalOrderPolicy.CycleOf(plan));
    }

    public const string KindField = "kind";
    public const string TopUpInvalidAmount = "runtime_topup_invalid_amount";

    public static IResult Failed(string code)
        => Results.Redirect($"/pricing/checkout?err={Uri.EscapeDataString(code)}");

    public static async Task<IResult> RequestAsync(
        string slug, HttpRequest req, IDocumentSession session, StudioAuth auth,
        PayPalGateway paypal, AuditWriter audit, string origin, CancellationToken ct = default)
    {
        if (!paypal.IsConfigured) return Failed(PayPalSurface.LinkUnavailable);

        if (RuntimeBillingPolicy.IsTopUpKind(req.Form[KindField]))
            return await RequestTopUpAsync(slug, req, session, auth, paypal, audit, origin, ct);

        var plan = await session.LoadAsync<TenantPlan>(slug, ct);
        if (plan is null || string.IsNullOrWhiteSpace(plan.PlanId))
            return Failed(PayPalOrderPolicy.PlanMissing);

        var draft = DraftFor(slug, plan, req.Form["cycle"]);
        var violations = PayPalOrderPolicy.Validate(draft);
        if (violations.Count > 0) return Failed(violations[0].Code);

        var reference = PayPalOrderPolicy.Reference(draft);
        if (!PayPalOrderPolicy.IsOverwritable(await session.LoadAsync<PayPalOrderRecord>(reference, ct)))
            return Failed(PayPalOrderSurface.OrderSettled);

        var requestId = PayPalOrderPolicy.OrderRequestId(draft);
        var result = await paypal.CreateOrderAsync(
            ProviderCall.ForChannel(OutboundUnits.BillingPayPalOrderCreate, slug, requestId),
            draft, reference, origin, requestId, ct);
        if (!string.IsNullOrWhiteSpace(result.FailureReason))
            return Failed(PayPalFailure.ScreenCode(result.FailureReason));

        var by = auth.UserId is { } id ? $"studio · {id}" : "tenant-admin";
        if (!PayPalBillingService.SaveOrder(
                session, PayPalOrderSurface.RecordFor(draft, reference, result, by, DateTime.UtcNow)))
            return Failed(PayPalOrderSurface.OrderRefused);

        await session.SaveChangesAsync(ct);
        await audit.WriteAsync(slug, auth.UserId, by,
            PayPalBillingService.OrderAuditAction,
            "TenantPlan", slug, note: $"{reference} · {result.OrderId}");
        return Results.Redirect(result.ApproveUrl!);
    }
    private static async Task<IResult> RequestTopUpAsync(
        string slug, HttpRequest req, IDocumentSession session, StudioAuth auth,
        PayPalGateway paypal, AuditWriter audit, string origin, CancellationToken ct)
    {
        if (!RuntimeBillingPolicy.TryTopUpCents(req.Form["amount"], out var cents))
            return Failed(TopUpInvalidAmount);

        slug = slug.Trim().ToLowerInvariant();
        var gate = PayPalOrderLocks.For("runtime-topup:" + slug);
        await gate.WaitAsync(ct);
        try
        {
            var plan = await session.LoadAsync<TenantPlan>(slug, ct);
            if (plan is null || string.IsNullOrWhiteSpace(plan.PlanId))
                return Failed(PayPalOrderPolicy.PlanMissing);

            var now = DateTime.UtcNow;
            var wallet = await session.LoadAsync<RuntimeWallet>(slug, ct);
            var sequence = (wallet?.TopUpSequence ?? 0) + 1;
            var draft = PayPalOrderPolicy.ReadDraft(
                slug, plan.PlanId,
                RuntimeBillingPolicy.FormatUsd(cents),
                RuntimeBillingPolicy.Currency,
                "30",
                "Wasayel runtime credit",
                $"runtime-{sequence}");
            var violations = PayPalOrderPolicy.Validate(draft);
            if (violations.Count > 0) return Failed(violations[0].Code);

            var reference = PayPalOrderPolicy.Reference(draft);
            if (!PayPalOrderPolicy.IsOverwritable(await session.LoadAsync<PayPalOrderRecord>(reference, ct)))
                return Failed(PayPalOrderSurface.OrderSettled);

            var requestId = PayPalOrderPolicy.OrderRequestId(draft);
            var result = await paypal.CreateOrderAsync(
                ProviderCall.ForChannel(OutboundUnits.BillingPayPalOrderCreate, slug, requestId),
                draft, reference, origin, requestId, ct);
            if (!string.IsNullOrWhiteSpace(result.FailureReason))
                return Failed(PayPalFailure.ScreenCode(result.FailureReason));

            var by = auth.UserId is { } id ? $"studio · {id}" : "tenant-admin";
            if (!PayPalBillingService.SaveOrder(
                    session, PayPalOrderSurface.RecordFor(
                        draft, reference, result, by, now, RuntimeBillingPolicy.TopUpOrderKind)))
                return Failed(PayPalOrderSurface.OrderRefused);

            wallet ??= new RuntimeWallet { Id = slug, TenantSlug = slug, CreatedAt = now };
            wallet.TopUpSequence = sequence;
            wallet.UpdatedAt = now;
            session.Store(wallet);

            await session.SaveChangesAsync(ct);
            await audit.WriteAsync(slug, auth.UserId, by,
                PayPalBillingService.OrderAuditAction,
                "RuntimeWallet", slug, note: $"{reference} · {result.OrderId} · topup");
            return Results.Redirect(result.ApproveUrl!);
        }
        finally { gate.Release(); }
    }

}
