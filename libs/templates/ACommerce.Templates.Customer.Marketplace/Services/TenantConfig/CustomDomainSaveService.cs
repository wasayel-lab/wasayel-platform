using ACommerce.Kit.Domains.Cloudflare;
using ACommerce.Kit.Tenants;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;

public sealed record CustomDomainSaveRequest(string Action, string Domain);

public static class CustomDomainSaveService
{
    public const string AuditAction = "tenant.domain_save";

    public static async Task<TenantConfigResult> SaveAsync(
        IDocumentSession session,
        string slug,
        CustomDomainSaveRequest r,
        CloudflareDomainsGateway gateway,
        string? baseDomain,
        CancellationToken ct = default)
    {
        var action = (r.Action ?? "").Trim().ToLowerInvariant();
        if (action == "remove") return await RemoveAsync(session, slug, gateway, ct);
        if (action == "refresh") return await RefreshAsync(session, slug, gateway, ct);
        if (action != "" && action != "save") return TenantConfigResult.Reject(TenantConfigCodes.DomainInvalid);
        return await SaveBindingAsync(session, slug, r.Domain, gateway, baseDomain, ct);
    }

    private static async Task<TenantConfigResult> SaveBindingAsync(
        IDocumentSession session, string slug, string rawDomain,
        CloudflareDomainsGateway gateway, string? baseDomain, CancellationToken ct)
    {
        var check = CustomDomainPolicy.Check(rawDomain, baseDomain, out var hostname);
        if (check == CustomDomainCheck.Empty) return TenantConfigResult.Reject(TenantConfigCodes.Empty);
        if (check == CustomDomainCheck.Invalid) return TenantConfigResult.Reject(TenantConfigCodes.DomainInvalid);
        if (check == CustomDomainCheck.Managed) return TenantConfigResult.Reject(TenantConfigCodes.DomainManaged);

        var tenant = await session.LoadAsync<Tenant>(slug, ct);
        if (tenant is null) return TenantConfigResult.TenantMissing;

        var existing = await session.LoadAsync<CustomDomainBinding>(hostname, ct);
        if (existing is not null && existing.Status != CustomDomainStatuses.Deactivated
            && !string.Equals(existing.TenantSlug, slug, StringComparison.Ordinal))
            return TenantConfigResult.Reject(TenantConfigCodes.DomainTaken);

        if (!gateway.IsConfigured) return TenantConfigResult.Reject(TenantConfigCodes.DomainUnavailable);

        var created = existing is not null
                      && string.Equals(existing.TenantSlug, slug, StringComparison.Ordinal)
                      && existing.Status != CustomDomainStatuses.Deactivated
                      && !string.IsNullOrEmpty(existing.ProviderHostnameId)
            ? await gateway.RefreshAsync(slug, hostname, ct)
            : await gateway.CreateAsync(slug, hostname, ct);
        if (!created.Ok || created.Hostname is null)
        {
            if (existing is not null && string.Equals(existing.TenantSlug, slug, StringComparison.Ordinal))
            {
                existing.LastError = Clip(created.Error ?? "Cloudflare request failed.");
                existing.UpdatedAt = DateTime.UtcNow;
                session.Store(existing);
            }
            return TenantConfigResult.Reject(TenantConfigCodes.DomainCloudflareError);
        }

        var previous = tenant.CustomDomain;
        if (!string.IsNullOrEmpty(previous) && !string.Equals(previous, hostname, StringComparison.Ordinal))
        {
            var old = await session.LoadAsync<CustomDomainBinding>(previous, ct);
            if (old is not null && string.Equals(old.TenantSlug, slug, StringComparison.Ordinal)
                && old.Status != CustomDomainStatuses.Deactivated)
            {
                old.Status = CustomDomainStatuses.Deactivated;
                old.UpdatedAt = DateTime.UtcNow;
                session.Store(old);
                if (!string.IsNullOrEmpty(old.ProviderHostnameId))
                {
                    try { await gateway.DeleteAsync(slug, old.Id, old.ProviderHostnameId, ct); }
                    catch { /* best effort: local deactivation is authoritative */ }
                }
            }
        }

        var binding = existing ?? new CustomDomainBinding
        {
            Id = hostname,
            TenantSlug = slug,
            CreatedAt = DateTime.UtcNow,
        };
        binding.Id = hostname;
        binding.TenantSlug = slug;
        Apply(binding, created.Hostname);
        binding.LastError = null;
        binding.UpdatedAt = DateTime.UtcNow;
        session.Store(binding);

        tenant.CustomDomain = hostname;
        session.Store(tenant);
        return TenantConfigResult.Saved;
    }

    private static async Task<TenantConfigResult> RefreshAsync(
        IDocumentSession session, string slug, CloudflareDomainsGateway gateway, CancellationToken ct)
    {
        var tenant = await session.LoadAsync<Tenant>(slug, ct);
        if (tenant is null) return TenantConfigResult.TenantMissing;
        if (string.IsNullOrWhiteSpace(tenant.CustomDomain))
            return TenantConfigResult.Reject(TenantConfigCodes.DomainNotSet);

        var hostname = tenant.CustomDomain.Trim().ToLowerInvariant();
        var binding = await session.LoadAsync<CustomDomainBinding>(hostname, ct);
        if (binding is null || !string.Equals(binding.TenantSlug, slug, StringComparison.Ordinal))
            return TenantConfigResult.Reject(TenantConfigCodes.DomainNotSet);
        if (!gateway.IsConfigured) return TenantConfigResult.Reject(TenantConfigCodes.DomainUnavailable);

        var refreshed = await gateway.RefreshAsync(slug, hostname, ct);
        if (!refreshed.Ok || refreshed.Hostname is null)
        {
            binding.LastError = Clip(refreshed.Error ?? "Cloudflare request failed.");
            binding.UpdatedAt = DateTime.UtcNow;
            session.Store(binding);
            return TenantConfigResult.Reject(TenantConfigCodes.DomainCloudflareError);
        }

        Apply(binding, refreshed.Hostname);
        binding.LastError = null;
        binding.UpdatedAt = DateTime.UtcNow;
        session.Store(binding);
        if (binding.IsActive) session.Store(tenant);
        return TenantConfigResult.Saved;
    }

    private static async Task<TenantConfigResult> RemoveAsync(
        IDocumentSession session, string slug, CloudflareDomainsGateway gateway, CancellationToken ct)
    {
        var tenant = await session.LoadAsync<Tenant>(slug, ct);
        if (tenant is null) return TenantConfigResult.TenantMissing;
        if (string.IsNullOrWhiteSpace(tenant.CustomDomain))
            return TenantConfigResult.Reject(TenantConfigCodes.DomainNotSet);

        var hostname = tenant.CustomDomain.Trim().ToLowerInvariant();
        var binding = await session.LoadAsync<CustomDomainBinding>(hostname, ct);
        if (binding is null || !string.Equals(binding.TenantSlug, slug, StringComparison.Ordinal))
            return TenantConfigResult.Reject(TenantConfigCodes.DomainNotSet);

        if (gateway.IsConfigured && !string.IsNullOrEmpty(binding.ProviderHostnameId))
        {
            try { await gateway.DeleteAsync(slug, hostname, binding.ProviderHostnameId, ct); }
            catch { /* best effort: local deactivation is authoritative */ }
        }

        binding.Status = CustomDomainStatuses.Deactivated;
        binding.LastError = null;
        binding.UpdatedAt = DateTime.UtcNow;
        session.Store(binding);

        tenant.CustomDomain = null;
        session.Store(tenant);
        return TenantConfigResult.Saved;
    }

    private static void Apply(CustomDomainBinding binding, CloudflareCustomHostname host)
    {
        binding.ProviderHostnameId = host.Id;
        binding.SslStatus = host.SslStatus;
        binding.Status = string.Equals(host.Status, CustomDomainStatuses.Active, StringComparison.OrdinalIgnoreCase)
            ? CustomDomainStatuses.Active
            : CustomDomainStatuses.Pending;
        binding.DnsRecords = host.ValidationRecords
            .Select(r => new CustomDomainDnsRecord(r.Type, r.Name, r.Value))
            .ToList();
        binding.OwnershipName = host.OwnershipRecord?.Name;
        binding.OwnershipValue = host.OwnershipRecord?.Value;
    }

    private static string Clip(string error) => error.Length <= 300 ? error : error[..300];
}
