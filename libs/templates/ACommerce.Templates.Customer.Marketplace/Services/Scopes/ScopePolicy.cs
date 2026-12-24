namespace ACommerce.Templates.Customer.Marketplace.Services.Scopes;

public sealed record ScopeRequirement(
    ScopeKind Kind,
    string? Permission = null,
    bool RequireAuthenticated = true,
    bool AllowPlatformAdmin = false,
    bool AllowStoreOwner = true,
    bool AllowStoreMember = true,
    bool AllowSeller = false,
    bool AllowCustomer = false,
    bool AllowProvider = false,
    bool AllowSystem = false)
{
    public static ScopeRequirement Platform(string? permission = null)
        => new(ScopeKind.Platform, permission,
            RequireAuthenticated: true,
            AllowPlatformAdmin: true,
            AllowStoreOwner: false,
            AllowStoreMember: false,
            AllowSeller: false,
            AllowCustomer: false,
            AllowProvider: false,
            AllowSystem: true);

    public static ScopeRequirement StoreScope(
        string? permission = null,
        bool allowPlatformAdmin = true,
        bool allowCustomer = false)
        => new(ScopeKind.Store, permission,
            RequireAuthenticated: true,
            AllowPlatformAdmin: allowPlatformAdmin,
            AllowStoreOwner: true,
            AllowStoreMember: true,
            AllowSeller: false,
            AllowCustomer: allowCustomer,
            AllowProvider: false,
            AllowSystem: false);

    public static ScopeRequirement Seller(
        string? permission = null,
        bool allowPlatformAdmin = false,
        bool allowStoreOwner = true,
        bool allowStoreMember = true)
        => new(ScopeKind.Seller, permission,
            RequireAuthenticated: true,
            AllowPlatformAdmin: allowPlatformAdmin,
            AllowStoreOwner: allowStoreOwner,
            AllowStoreMember: allowStoreMember,
            AllowSeller: true,
            AllowCustomer: false,
            AllowProvider: false,
            AllowSystem: false);

    public static ScopeRequirement Customer(
        string? permission = null,
        bool allowPlatformAdmin = false,
        bool allowStoreOwner = true,
        bool allowStoreMember = true)
        => new(ScopeKind.Customer, permission,
            RequireAuthenticated: true,
            AllowPlatformAdmin: allowPlatformAdmin,
            AllowStoreOwner: allowStoreOwner,
            AllowStoreMember: allowStoreMember,
            AllowSeller: false,
            AllowCustomer: true,
            AllowProvider: false,
            AllowSystem: false);
}

public sealed record ScopeDecision(bool Allowed, string? Refusal = null)
{
    public static ScopeDecision Permit() => new(true);
    public static ScopeDecision Deny(string refusal) => new(false, refusal);
}

public static class ScopePolicy
{
    public static ScopeDecision Authorize(ScopeContext context, ScopeRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (!context.Scope.IsValid || context.Scope.Kind != requirement.Kind)
            return ScopeDecision.Deny(ScopeRefusalCodes.WrongScope);

        var actor = context.Principal;

        if (requirement.Kind == ScopeKind.Platform)
        {
            if (actor.Kind == ScopeActorKind.PlatformAdmin) return ScopeDecision.Permit();
            if (actor.Kind == ScopeActorKind.StoreOwner && requirement.AllowStoreOwner)
                return AuthorizeOwner(context, requirement);
            if (requirement.AllowSystem && actor.Kind == ScopeActorKind.System) return ScopeDecision.Permit();
            return ScopeDecision.Deny(actor.Kind == ScopeActorKind.Anonymous
                ? ScopeRefusalCodes.Unauthenticated
                : ScopeRefusalCodes.Forbidden);
        }

        if (requirement.RequireAuthenticated && !actor.IsAuthenticated)
            return ScopeDecision.Deny(ScopeRefusalCodes.Unauthenticated);

        return actor.Kind switch
        {
            ScopeActorKind.PlatformAdmin => requirement.AllowPlatformAdmin
                ? ScopeDecision.Permit()
                : ScopeDecision.Deny(ScopeRefusalCodes.Forbidden),
            ScopeActorKind.System => requirement.AllowSystem
                ? ScopeDecision.Permit()
                : ScopeDecision.Deny(ScopeRefusalCodes.Forbidden),
            ScopeActorKind.Provider => requirement.AllowProvider
                ? ScopeDecision.Permit()
                : ScopeDecision.Deny(ScopeRefusalCodes.Forbidden),
            ScopeActorKind.StoreOwner => AuthorizeOwner(context, requirement),
            ScopeActorKind.StoreMember => AuthorizeMember(actor, requirement),
            ScopeActorKind.Seller => AuthorizeSeller(context, actor, requirement),
            ScopeActorKind.Customer => AuthorizeCustomer(context, actor, requirement),
            _ => ScopeDecision.Deny(ScopeRefusalCodes.Forbidden)
        };
    }

    private static ScopeDecision AuthorizeOwner(ScopeContext context, ScopeRequirement requirement)
    {
        if (!requirement.AllowStoreOwner)
            return ScopeDecision.Deny(ScopeRefusalCodes.Forbidden);
        if (context.StoreOwnerUserId is not { } ownerId || ownerId == Guid.Empty)
            return ScopeDecision.Deny(ScopeRefusalCodes.OwnerMismatch);
        if (context.Principal.StudioUserId is not { } studioId || studioId != ownerId)
            return ScopeDecision.Deny(ScopeRefusalCodes.OwnerMismatch);
        return ScopeDecision.Permit();
    }

    private static ScopeDecision AuthorizeMember(ScopePrincipal actor, ScopeRequirement requirement)
    {
        if (!requirement.AllowStoreMember)
            return ScopeDecision.Deny(ScopeRefusalCodes.Forbidden);
        if (actor.UserId is not { } userId || userId == Guid.Empty)
            return ScopeDecision.Deny(ScopeRefusalCodes.Forbidden);
        if (!string.IsNullOrWhiteSpace(requirement.Permission) && !actor.HasPermission(requirement.Permission))
            return ScopeDecision.Deny(ScopeRefusalCodes.PermissionMissing);
        return ScopeDecision.Permit();
    }

    private static ScopeDecision AuthorizeSeller(
        ScopeContext context, ScopePrincipal actor, ScopeRequirement requirement)
    {
        if (!requirement.AllowSeller)
            return ScopeDecision.Deny(ScopeRefusalCodes.Forbidden);
        if (context.Scope.SellerId is not { } sellerId
            || sellerId == Guid.Empty
            || actor.SellerId != sellerId)
            return ScopeDecision.Deny(ScopeRefusalCodes.SellerMismatch);
        if (!string.IsNullOrWhiteSpace(requirement.Permission) && !actor.HasPermission(requirement.Permission))
            return ScopeDecision.Deny(ScopeRefusalCodes.PermissionMissing);
        return ScopeDecision.Permit();
    }

    private static ScopeDecision AuthorizeCustomer(
        ScopeContext context, ScopePrincipal actor, ScopeRequirement requirement)
    {
        if (!requirement.AllowCustomer)
            return ScopeDecision.Deny(ScopeRefusalCodes.Forbidden);
        if (context.Scope.UserId is not { } userId
            || userId == Guid.Empty
            || actor.UserId != userId)
            return ScopeDecision.Deny(ScopeRefusalCodes.CustomerMismatch);
        if (!string.IsNullOrWhiteSpace(requirement.Permission) && !actor.HasPermission(requirement.Permission))
            return ScopeDecision.Deny(ScopeRefusalCodes.PermissionMissing);
        return ScopeDecision.Permit();
    }
}
