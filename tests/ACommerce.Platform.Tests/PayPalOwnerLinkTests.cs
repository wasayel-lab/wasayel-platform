using System.Net;
using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Billing;
using ACommerce.Templates.Customer.Marketplace.Services.Audit;
using ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;
using Xunit;

namespace ACommerce.Platform.Tests;

public class PayPalOwnerLinkTests
{
    private const string Slug = "ejar";
    private static readonly DateTime Max = new(2026, 8, 24, 12, 0, 0, DateTimeKind.Utc);

    private static TenantPlan Plan() => new()
    {
        Id = Slug, PlanId = "manual", Status = PlatformPlanStatuses.Active,
        StartsAt = Max.AddDays(-20), ExpiresAt = Max.AddDays(10), GraceDays = 14,
    };

    private static PlatformPlanPayPal Binding() => new()
    {
        Id = "manual", ProductId = "PROD-1", PlanId = "P-10",
    };

    private static DocWorld World(Guid owner, TenantPlan? plan = null, PlatformPlanPayPal? binding = null)
    {
        var world = new DocWorld()
            .Put(new Tenant { Id = Slug, Name = "متجر اختبار", OwnerUserId = owner });
        if (plan is not null) world.Put(plan);
        if (binding is not null) world.Put(binding);
        return world;
    }

    private static string ApproveBody() =>
        """{"id":"I-SUB-3","status":"APPROVAL_PENDING","links":[{"rel":"approve","href":"https://www.paypal.com/webapps/billing/subscriptions?ba_token=BA-3"}]}""";

    [Fact]
    public async Task The_store_owner_gets_their_own_link_saved_audited_and_redirected()
    {
        var owner = Guid.NewGuid();
        var world = World(owner, Plan(), Binding());
        var calls = new PayPalCalls().ThenToken().Then(HttpStatusCode.Created, ApproveBody());
        await using var host = await PayPalHost.StartAsync(world, calls);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://www.paypal.com/webapps/billing/subscriptions?ba_token=BA-3",
            response.Headers.Location!.ToString());

        var stored = world.Read<TenantPlan>(Slug)!;
        Assert.Equal("https://www.paypal.com/webapps/billing/subscriptions?ba_token=BA-3", stored.PayPalApproveUrl);
        Assert.Equal("P-10", stored.PayPalApprovePlanId);
        Assert.Equal($"studio · {owner}", stored.SetBy);
        Assert.Null(stored.PayPalSubscriptionId);
        Assert.Equal(2, world.SaveCalls);

        var audit = Assert.Single(world.Docs.Values.OfType<AuditEntry>());
        Assert.Equal(Slug, audit.Scope);
        Assert.Equal(owner, audit.ActorId);
        Assert.Equal($"studio · {owner}", audit.ActorName);
        Assert.Equal(PayPalBillingService.LinkAuditAction, audit.Action);
        Assert.Equal("Tenant", audit.EntityType);
        Assert.Equal(Slug, audit.EntityId);
        Assert.Equal("I-SUB-3", audit.Note);

        var subscription = Assert.Single(calls.Calls, c => c.Path == "/v1/billing/subscriptions");
        Assert.Equal("POST", subscription.Method);
        Assert.Equal("wsl-s-dc9edcf5b4e0500276c4f432", subscription.RequestId);
        var origin = host.Client.BaseAddress!.ToString().TrimEnd('/');
        Assert.Equal($$$"""{"plan_id":"P-10","custom_id":"ejar","application_context":{"return_url":"{{{origin}}}/billing/paypal/return?ref=ejar","cancel_url":"{{{origin}}}/billing/paypal/cancel?ref=ejar"}}""", subscription.Body);
    }

    [Fact]
    public async Task Two_stores_get_their_own_links_with_everything_but_the_store_identifier_fixed()
    {
        var first = await LinkFor("ejar", Guid.NewGuid());
        var second = await LinkFor("souq", Guid.NewGuid());

        Assert.Equal("P-10", first.PlanId);
        Assert.Equal("P-10", second.PlanId);
        Assert.Equal("ejar", first.CustomId);
        Assert.Equal("souq", second.CustomId);
        Assert.NotEqual(first.RequestId, second.RequestId);
        Assert.Equal(PayPalSurface.LinkKey("ejar", "P-10"), first.RequestId);
        Assert.Equal(PayPalSurface.LinkKey("souq", "P-10"), second.RequestId);
    }

    private static async Task<(string PlanId, string CustomId, string RequestId)> LinkFor(string slug, Guid owner)
    {
        var world = new DocWorld()
            .Put(new Tenant { Id = slug, Name = slug, OwnerUserId = owner })
            .Put(new TenantPlan
            {
                Id = slug, PlanId = "manual", Status = PlatformPlanStatuses.Active,
                StartsAt = Max.AddDays(-20), ExpiresAt = Max.AddDays(10), GraceDays = 14,
            })
            .Put(Binding());
        var calls = new PayPalCalls().ThenToken().Then(HttpStatusCode.Created, ApproveBody());
        await using var host = await PayPalHost.StartAsync(world, calls);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{slug}/plan/paypal-link", new StringContent(""));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var subscription = Assert.Single(calls.Calls, c => c.Path == "/v1/billing/subscriptions");
        var origin = host.Client.BaseAddress!.ToString().TrimEnd('/');
        Assert.Equal($$$"""{"plan_id":"P-10","custom_id":"{{{slug}}}","application_context":{"return_url":"{{{origin}}}/billing/paypal/return?ref={{{slug}}}","cancel_url":"{{{origin}}}/billing/paypal/cancel?ref={{{slug}}}"}}""", subscription.Body);
        return ("P-10", slug, subscription.RequestId!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stranger_or_anonymous_caller_is_refused_before_paypal_or_writes(bool signedIn)
    {
        var world = World(Guid.NewGuid(), Plan(), Binding());
        var calls = new PayPalCalls();
        await using var host = await PayPalHost.StartAsync(world, calls);
        if (signedIn) PayPalEndpointBehaviourTests.SignIn(host.Client, Guid.NewGuid());

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(calls.Paths);
        Assert.Equal(0, world.SaveCalls);
        Assert.Equal(0, world.Wrote<TenantPlan>());
        Assert.Empty(world.Docs.Values.OfType<AuditEntry>());
        Assert.Null(world.Read<TenantPlan>(Slug)!.PayPalApproveUrl);
    }

    [Fact]
    public async Task A_store_without_a_plan_is_refused_before_calling_paypal()
    {
        var owner = Guid.NewGuid();
        var world = World(owner, plan: null, binding: Binding());
        var calls = new PayPalCalls();
        await using var host = await PayPalHost.StartAsync(world, calls);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/studio?err={PayPalSurface.LinkUnavailable}", response.Headers.Location!.ToString());
        Assert.Empty(calls.Paths);
        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Docs.Values.OfType<AuditEntry>());
    }

    [Fact]
    public async Task A_catalog_plan_without_a_paypal_binding_is_refused_before_calling_paypal()
    {
        var owner = Guid.NewGuid();
        var world = World(owner, Plan(), binding: null);
        var calls = new PayPalCalls();
        await using var host = await PayPalHost.StartAsync(world, calls);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/studio?err={PayPalSurface.LinkUnavailable}", response.Headers.Location!.ToString());
        Assert.Empty(calls.Paths);
        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Docs.Values.OfType<AuditEntry>());
    }

    [Fact]
    public async Task An_unconfigured_paypal_gateway_is_refused_before_calling_paypal()
    {
        var owner = Guid.NewGuid();
        var world = World(owner, Plan(), Binding());
        var calls = new PayPalCalls();
        await using var host = await PayPalHost.StartAsync(world, calls, configured: false);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/studio?err={PayPalSurface.LinkUnavailable}", response.Headers.Location!.ToString());
        Assert.Empty(calls.Paths);
        Assert.Equal(0, world.SaveCalls);
    }

    [Fact]
    public async Task A_live_subscription_is_refused_before_calling_paypal()
    {
        var owner = Guid.NewGuid();
        var plan = Plan();
        plan.PayPalSubscriptionId = "I-SUB-1";
        var world = World(owner, plan, Binding());
        var calls = new PayPalCalls();
        await using var host = await PayPalHost.StartAsync(world, calls);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/studio?err={TenantPlanPolicy.PayPalSubscriptionLive}", response.Headers.Location!.ToString());
        Assert.Empty(calls.Paths);
        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Docs.Values.OfType<AuditEntry>());
        Assert.Null(world.Read<TenantPlan>(Slug)!.PayPalApproveUrl);
    }

    [Fact]
    public async Task A_paypal_refusal_is_screened_and_nothing_is_saved_or_audited()
    {
        var owner = Guid.NewGuid();
        var world = World(owner, Plan(), Binding());
        var calls = new PayPalCalls()
            .ThenToken()
            .Then(HttpStatusCode.UnprocessableEntity,
                """{"name":"UNPROCESSABLE_ENTITY","message":"Merchant not enabled for reference transaction"}""");
        await using var host = await PayPalHost.StartAsync(world, calls);
        PayPalEndpointBehaviourTests.SignIn(host.Client, owner);

        var response = await host.Client.PostAsync($"/studio/apps/{Slug}/plan/paypal-link", new StringContent(""));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/studio?err={PayPalFailure.ReferenceTransactionsDisabled}",
            response.Headers.Location!.ToString());
        Assert.Equal(0, world.SaveCalls);
        Assert.Empty(world.Docs.Values.OfType<AuditEntry>());
        Assert.Null(world.Read<TenantPlan>(Slug)!.PayPalApproveUrl);
    }

    [Fact]
    public void The_studio_home_requests_the_owner_link_and_reads_the_error_card()
    {
        var root = ThemeZeroEquivalenceTests.RepoRoot;
        var home = File.ReadAllText(Path.Combine(root, "libs", "templates",
            "ACommerce.Templates.Customer.Marketplace", "Components", "Pages", "StudioHome.razor"));

        Assert.Contains("\"/studio/apps/{t.Slug}/plan/paypal-link\"", home, StringComparison.Ordinal);
        Assert.Contains("else if (OwnerPayPalReady(t.Slug))", home, StringComparison.Ordinal);
        Assert.Contains("PayPalErrorText() is { } payPalError", home, StringComparison.Ordinal);
        Assert.True(
            home.IndexOf("PayPalUrl(t.Slug) is { } payUrl", StringComparison.Ordinal)
            < home.IndexOf("else if (OwnerPayPalReady(t.Slug))", StringComparison.Ordinal),
            "the stored link stays first and the request form comes after it");

        foreach (var key in new[]
                 {
                     "studio.plan.paypal_request",
                     "studio.plan.paypal_request_hint",
                     "studio.plan.paypal_unavailable",
                     "studio.plan.paypal_link_failed",
                     "studio.plan.paypal_live",
                     "studio.plan.paypal_reference_transactions",
                 })
            Assert.False(string.IsNullOrWhiteSpace(
                ACommerce.Platform.I18n.LocaleCatalog.Find(ACommerce.Platform.I18n.LocaleCatalog.Arabic, key)));
    }
}
