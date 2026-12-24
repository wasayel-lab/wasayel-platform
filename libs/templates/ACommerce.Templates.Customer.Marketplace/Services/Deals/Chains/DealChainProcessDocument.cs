using ACommerce.Platform.Flows;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public sealed class DealChainProcessDocument
{
    public Guid Id { get; set; }
    public string TenantSlug { get; set; } = "";
    public Guid DealId { get; set; }
    public string ChainKey { get; set; } = "";
    public FlowProcess Process { get; set; } = new();
    public FinancialLedger Ledger { get; set; } = new();
    public PaymentPlan? Plan { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
