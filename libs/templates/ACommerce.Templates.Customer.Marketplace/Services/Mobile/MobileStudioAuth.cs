using ACommerce.Kit.Auth.Server;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Marten;
using Microsoft.AspNetCore.Http;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed record MobileStudioSession(Guid UserId, string Token);

public sealed class MobileStudioAccess(IDocumentStore store)
{
    internal IDocumentStore Store => store;
}

public static class MobileStudioAuth
{
    public static async Task<MobileStudioSession?> RequireAsync(
        HttpContext http, MobileStudioAccess access, CancellationToken ct = default)
    {
        var header = http.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header) ||
            !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;
        var token = header["Bearer ".Length..].Trim();
        if (token.Length == 0) return null;
        var parsed = AuthHandlers.ParseToken(token);
        if (parsed is null || parsed.Value.TenantSlug != StudioAuth.Tenant) return null;
        if (!await SessionVersionGate.StudioStillOpenAsync(access.Store, token, parsed.Value.UserId, ct))
            return null;
        return new MobileStudioSession(parsed.Value.UserId, token);
    }
}
