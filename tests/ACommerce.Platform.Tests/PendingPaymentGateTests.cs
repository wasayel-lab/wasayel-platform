using ACommerce.Kit.Payments.Providers.Paddle;
using ACommerce.Kit.Payments.Providers.PayPal;
using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Tests;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Xunit;

namespace ACommerce.Platform.Tests;

public sealed class PendingPaymentGateTests
{
    private static string Repo(string path) => Path.Combine(ThemeZeroEquivalenceTests.RepoRoot, path);

    private static string Slice(string text, string startMarker, string endMarker)
    {
        var start = text.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"missing marker: {startMarker}");
        var end = text.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, $"missing marker after start: {endMarker}");
        return text[start..end];
    }

    [Theory]
    [InlineData(PayPalOrderStatuses.Created, true)]
    [InlineData(PayPalOrderStatuses.Approved, true)]
    [InlineData(PayPalOrderStatuses.Pending, true)]
    [InlineData(PayPalOrderStatuses.Captured, false)]
    [InlineData(PayPalOrderStatuses.Denied, false)]
    [InlineData(PayPalOrderStatuses.Reversed, false)]
    public void PayPal_orders_block_only_while_capture_is_open(string status, bool blocks)
    {
        var order = new PayPalOrderRecord { Id = "order-1", TenantSlug = "my-store", Status = status };
        Assert.Equal(blocks, StudioTrialPolicy.AnyPendingPayment(
            new[] { "my-store" }, new[] { order }, Array.Empty<PaddleTransactionRecord>()));
    }

    [Theory]
    [InlineData(PaddleTransactionStatuses.Created, true)]
    [InlineData(PaddleTransactionStatuses.Completed, false)]
    [InlineData(PaddleTransactionStatuses.Canceled, false)]
    [InlineData(PaddleTransactionStatuses.Refunded, false)]
    public void Paddle_transactions_block_only_before_payment_arrives(string status, bool blocks)
    {
        var transaction = new PaddleTransactionRecord { Id = "txn-1", TenantSlug = "my-store", Status = status };
        Assert.Equal(blocks, StudioTrialPolicy.AnyPendingPayment(
            new[] { "my-store" }, Array.Empty<PayPalOrderRecord>(), new[] { transaction }));
    }

    [Fact]
    public void Only_a_pending_payment_on_an_owned_store_blocks()
    {
        var paypal = new[]
        {
            new PayPalOrderRecord { Id = "foreign-pp", TenantSlug = "foreign-store", Status = PayPalOrderStatuses.Approved },
            new PayPalOrderRecord { Id = "settled-pp", TenantSlug = "owned-store", Status = PayPalOrderStatuses.Captured },
        };
        var paddle = new[]
        {
            new PaddleTransactionRecord { Id = "foreign-pd", TenantSlug = "foreign-store", Status = PaddleTransactionStatuses.Created },
            new PaddleTransactionRecord { Id = "settled-pd", TenantSlug = "owned-store", Status = PaddleTransactionStatuses.Completed },
        };

        Assert.False(StudioTrialPolicy.AnyPendingPayment(new[] { "owned-store" }, paypal, paddle));
        Assert.True(StudioTrialPolicy.AnyPendingPayment(new[] { "foreign-store" }, paypal, paddle));
        Assert.False(StudioTrialPolicy.AnyPendingPayment(Array.Empty<string>(), paypal, paddle));

        var ownedPending = paypal.Append(new PayPalOrderRecord
        {
            Id = "owned-pp", TenantSlug = "owned-store", Status = PayPalOrderStatuses.Created,
        });
        Assert.True(StudioTrialPolicy.AnyPendingPayment(new[] { "owned-store" }, ownedPending, paddle));
    }

    [Fact]
    public void Pending_payment_lookup_fails_closed_and_asks_both_providers()
    {
        var source = File.ReadAllText(Repo("libs/templates/ACommerce.Templates.Customer.Marketplace/Services/Incubator/StudioTrialPolicy.cs"));
        var body = Slice(source,
            "public static async Task<bool> HasPendingPaymentAsync(\n        IQuerySession session, IReadOnlyCollection<string> slugs",
            "public static bool AnyPendingPayment(");
        Assert.DoesNotContain("catch", body, StringComparison.Ordinal);
        Assert.Contains("PayPalOrderStatuses.Pending", body, StringComparison.Ordinal);
        Assert.Contains("PaddleTransactionStatuses.Created", body, StringComparison.Ordinal);
        Assert.Contains("AnyPendingPayment(slugs, paypal", body, StringComparison.Ordinal);
        Assert.Contains("AnyPendingPayment(slugs, Array.Empty<PayPalOrderRecord>(), paddle)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_gate_and_birth_check_pending_payment_before_quota()
    {
        var tier = File.ReadAllText(Repo("libs/templates/ACommerce.Templates.Customer.Marketplace/Services/Incubator/StudioTier.cs"));

        var check = Slice(tier, "public async Task<GateCheck> CheckBuildAsync(", "public async Task<bool> HasPendingPaymentAsync(");
        var pending = check.IndexOf("HasPendingPaymentAsync", StringComparison.Ordinal);
        var quota = check.IndexOf("u.StoresBuilt >= l.StoresMax", StringComparison.Ordinal);
        Assert.True(pending > 0 && quota > pending, "pending payment must be checked before quota in CheckBuildAsync");
        Assert.Contains("PaymentPending: true", check, StringComparison.Ordinal);

        var birth = Slice(tier, "public async Task<StoreBirth> RecordStoreBuiltAsync(", "private static bool Holds<T>(");
        var birthPending = birth.IndexOf("HasPendingPaymentAsync", StringComparison.Ordinal);
        var birthQuota = birth.IndexOf("user.StoresBuilt >= limit", StringComparison.Ordinal);
        Assert.True(birthPending > 0 && birthQuota > birthPending, "pending payment must be checked before quota in RecordStoreBuiltAsync");
        Assert.Contains("StoreBirthOutcome.PaymentPending", birth, StringComparison.Ordinal);
    }

    [Fact]
    public void Studio_agent_and_pages_block_and_explain_a_pending_payment()
    {
        var studio = WriteEndpointGuardTests.AllMinimalApiEndpoints()
            .Single(e => e.Route == StudioStoreCreate.Endpoint).Body;
        Assert.Contains("gate.PaymentPending", studio, StringComparison.Ordinal);
        Assert.Contains("?pending=1", studio, StringComparison.Ordinal);
        Assert.Contains("StoreBirthOutcome.PaymentPending", studio, StringComparison.Ordinal);

        var admin = WriteEndpointGuardTests.AllMinimalApiEndpoints()
            .Single(e => e.Route == "/admin/tenants/create").Body;
        Assert.DoesNotContain("PaymentPending", admin, StringComparison.Ordinal);

        var agent = AgentStoreLimitRefusalTests.CreateTenantBody();
        Assert.Contains("gate.PaymentPending", agent, StringComparison.Ordinal);
        Assert.Contains("PaymentPendingRefusalKey", agent, StringComparison.Ordinal);
        Assert.Contains("StoreBirthOutcome.PaymentPending", agent, StringComparison.Ordinal);

        var newPage = File.ReadAllText(Repo("libs/templates/ACommerce.Templates.Customer.Marketplace/Components/Pages/StudioNewStore.razor"));
        Assert.Contains("HasPendingPaymentAsync", newPage, StringComparison.Ordinal);
        Assert.Contains("studio.pending.title", newPage, StringComparison.Ordinal);

        var home = File.ReadAllText(Repo("libs/templates/ACommerce.Templates.Customer.Marketplace/Components/Pages/StudioHome.razor"));
        Assert.Contains("studio.pending.banner_title", home, StringComparison.Ordinal);
        Assert.Contains("myOrders.Count > 0", home, StringComparison.Ordinal);

        var billing = File.ReadAllText(Repo("libs/templates/ACommerce.Templates.Customer.Marketplace/Services/Queries/PlatformBillingQueries.cs"));
        Assert.Contains("o.Status == PayPalOrderStatuses.Pending", billing, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("studio.pending.title")]
    [InlineData("studio.pending.body")]
    [InlineData("studio.pending.cta")]
    [InlineData("studio.pending.banner_title")]
    [InlineData("studio.pending.banner_body")]
    [InlineData("studio.agent.err_payment_pending")]
    public void Pending_payment_copy_exists_in_both_locales(string key)
    {
        Assert.False(string.IsNullOrWhiteSpace(LocaleCatalog.Text(LocaleCatalog.Arabic, key)));
        Assert.False(string.IsNullOrWhiteSpace(LocaleCatalog.Text("en", key)));
    }
}
