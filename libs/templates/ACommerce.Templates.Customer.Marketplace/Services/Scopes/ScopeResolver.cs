namespace ACommerce.Templates.Customer.Marketplace.Services.Scopes;

public interface IScopeResolver
{
    ScopeResolution Resolve(ScopeSignals signals);
}

public sealed class ScopeResolver : IScopeResolver
{
    public ScopeResolution Resolve(ScopeSignals signals)
    {
        ArgumentNullException.ThrowIfNull(signals);

        var actor = signals.Actor;
        var rawSlug = ScopeRef.NormalizeSlug(signals.TenantSlug);
        var platformSlug = ScopeSlugs.IsPlatformSentinel(rawSlug);
        var requested = signals.RequestedKind;

        if (requested == ScopeKind.Platform)
        {
            if (rawSlug.Length > 0 && !platformSlug)
                return ScopeResolution.Refused(ScopeRefusalCodes.WrongScope);
            return ScopeResolution.Resolved(PlatformContext(signals, actor, rawSlug.Length > 0 ? rawSlug : null));
        }

        if (requested is null)
        {
            if (platformSlug || (rawSlug.Length == 0 && !string.IsNullOrWhiteSpace(signals.PlatformArea)))
                return ScopeResolution.Resolved(PlatformContext(signals, actor, platformSlug ? rawSlug : null));

            if (rawSlug.Length == 0)
                return ScopeResolution.Refused(ScopeRefusalCodes.StoreMissing);

            requested = signals.TargetSellerId is { } sellerId && sellerId != Guid.Empty
                ? ScopeKind.Seller
                : signals.TargetUserId is { } userId && userId != Guid.Empty
                    ? ScopeKind.Customer
                    : ScopeKind.Store;
        }

        if (platformSlug)
            return ScopeResolution.Refused(ScopeRefusalCodes.PlatformIsNotStore);

        if (rawSlug.Length == 0)
            return ScopeResolution.Refused(ScopeRefusalCodes.StoreMissing);

        if (!ScopeRef.IsValidSlug(rawSlug))
            return ScopeResolution.Refused(ScopeRefusalCodes.StoreInvalid);

        ScopeRef scope;
        switch (requested)
        {
            case ScopeKind.Store:
                scope = ScopeRef.StoreScope(rawSlug);
                break;
            case ScopeKind.Seller:
                if (signals.TargetSellerId is not { } sellerId || sellerId == Guid.Empty)
                    return ScopeResolution.Refused(ScopeRefusalCodes.SellerMissing);
                scope = ScopeRef.Seller(rawSlug, sellerId);
                break;
            case ScopeKind.Customer:
                if (signals.TargetUserId is not { } customerId || customerId == Guid.Empty)
                    return ScopeResolution.Refused(ScopeRefusalCodes.CustomerMissing);
                scope = ScopeRef.Customer(rawSlug, customerId);
                break;
            default:
                return ScopeResolution.Refused(ScopeRefusalCodes.WrongScope);
        }

        return ScopeResolution.Resolved(new ScopeContext(
            scope,
            actor,
            LegacyTenantSlug: rawSlug,
            StoreOwnerUserId: signals.StoreOwnerUserId,
            PlatformArea: signals.PlatformArea));
    }

    private static ScopeContext PlatformContext(
        ScopeSignals signals, ScopePrincipal actor, string? legacyTenantSlug)
        => new(
            ScopeRef.PlatformScope,
            actor,
            LegacyTenantSlug: legacyTenantSlug,
            StoreOwnerUserId: signals.StoreOwnerUserId,
            PlatformArea: signals.PlatformArea);
}
