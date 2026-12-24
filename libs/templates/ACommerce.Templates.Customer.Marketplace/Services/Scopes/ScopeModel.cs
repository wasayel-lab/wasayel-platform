namespace ACommerce.Templates.Customer.Marketplace.Services.Scopes;

public enum ScopeKind
{
    Platform,
    Store,
    Seller,
    Customer
}

public enum ScopeActorKind
{
    Anonymous,
    User,
    Customer,
    Seller,
    StoreMember,
    StoreOwner,
    PlatformAdmin,
    Provider,
    System
}

public static class ScopeRefusalCodes
{
    public const string StoreMissing = "scope_store_missing";
    public const string StoreInvalid = "scope_store_invalid";
    public const string SellerMissing = "scope_seller_missing";
    public const string CustomerMissing = "scope_customer_missing";
    public const string WrongScope = "scope_wrong_scope";
    public const string PlatformIsNotStore = "scope_platform_not_store";
    public const string Unauthenticated = "scope_unauthenticated";
    public const string Forbidden = "scope_forbidden";
    public const string PermissionMissing = "scope_permission_missing";
    public const string SellerMismatch = "scope_seller_mismatch";
    public const string CustomerMismatch = "scope_customer_mismatch";
    public const string OwnerMismatch = "scope_owner_mismatch";
}

public static class ScopeSlugs
{
    public const string Admin = "_admin";
    public const string Platform = "_platform";

    public static readonly IReadOnlySet<string> PlatformSentinels =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Admin, Platform };

    public static bool IsPlatformSentinel(string? slug)
        => !string.IsNullOrWhiteSpace(slug) && PlatformSentinels.Contains(slug.Trim());
}

public sealed record ScopeRef
{
    public ScopeKind Kind { get; init; }
    public string? StoreSlug { get; init; }
    public Guid? SellerId { get; init; }
    public Guid? UserId { get; init; }

    public static ScopeRef PlatformScope { get; } = new() { Kind = ScopeKind.Platform };

    public static ScopeRef StoreScope(string slug)
        => new() { Kind = ScopeKind.Store, StoreSlug = NormalizeSlug(slug) };

    public static ScopeRef Seller(string slug, Guid sellerId)
        => new() { Kind = ScopeKind.Seller, StoreSlug = NormalizeSlug(slug), SellerId = sellerId };

    public static ScopeRef Customer(string slug, Guid userId)
        => new() { Kind = ScopeKind.Customer, StoreSlug = NormalizeSlug(slug), UserId = userId };

    public static ScopeRef FromLegacyTenantSlug(string? tenantSlug)
        => ScopeSlugs.IsPlatformSentinel(tenantSlug) ? PlatformScope : StoreScope(tenantSlug ?? "");

    public static string NormalizeSlug(string? slug)
        => string.IsNullOrWhiteSpace(slug) ? "" : slug.Trim().ToLowerInvariant();

    public static bool IsValidSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 64) return false;
        foreach (var c in slug)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))
                return false;
        return true;
    }

    public bool IsValid => Kind switch
    {
        ScopeKind.Platform => string.IsNullOrEmpty(StoreSlug) && SellerId is null && UserId is null,
        ScopeKind.Store => IsValidSlug(StoreSlug) && SellerId is null && UserId is null,
        ScopeKind.Seller => IsValidSlug(StoreSlug)
                            && SellerId is { } seller && seller != Guid.Empty
                            && UserId is null,
        ScopeKind.Customer => IsValidSlug(StoreSlug)
                              && UserId is { } user && user != Guid.Empty
                              && SellerId is null,
        _ => false
    };

    public ScopeRef? Parent => Kind switch
    {
        ScopeKind.Platform => null,
        ScopeKind.Store => PlatformScope,
        ScopeKind.Seller or ScopeKind.Customer => StoreScope(StoreSlug ?? ""),
        _ => null
    };

    public bool IsWithin(ScopeRef outer)
    {
        if (!IsValid || !outer.IsValid) return false;
        if (outer.Kind == ScopeKind.Platform) return true;
        if (outer.Kind == ScopeKind.Store) return StoreSlug == outer.StoreSlug;
        return Kind == outer.Kind
               && StoreSlug == outer.StoreSlug
               && SellerId == outer.SellerId
               && UserId == outer.UserId;
    }

    public string Key => Kind switch
    {
        ScopeKind.Platform => "platform",
        ScopeKind.Store => $"store:{StoreSlug}",
        ScopeKind.Seller => $"store:{StoreSlug}/seller:{SellerId?.ToString("D")}",
        ScopeKind.Customer => $"store:{StoreSlug}/customer:{UserId?.ToString("D")}",
        _ => ""
    };
}

public sealed record ScopePrincipal(
    ScopeActorKind Kind,
    Guid? UserId = null,
    Guid? StudioUserId = null,
    Guid? SellerId = null,
    string? RoleSlug = null,
    IReadOnlySet<string>? Permissions = null)
{
    private static readonly IReadOnlySet<string> EmptyPermissions =
        new HashSet<string>(StringComparer.Ordinal);

    public static ScopePrincipal Anonymous { get; } = new(ScopeActorKind.Anonymous);

    public IReadOnlySet<string> Granted => Permissions ?? EmptyPermissions;

    public bool IsAuthenticated => Kind != ScopeActorKind.Anonymous;

    public bool HasPermission(string? permission)
        => string.IsNullOrWhiteSpace(permission) || Granted.Contains(permission);

    public static ScopePrincipal User(Guid userId, IEnumerable<string>? permissions = null)
        => new(ScopeActorKind.User, UserId: userId, Permissions: Set(permissions));

    public static ScopePrincipal Customer(Guid userId, IEnumerable<string>? permissions = null)
        => new(ScopeActorKind.Customer, UserId: userId, Permissions: Set(permissions));

    public static ScopePrincipal Seller(Guid userId, Guid sellerId, IEnumerable<string>? permissions = null)
        => new(ScopeActorKind.Seller, UserId: userId, SellerId: sellerId, Permissions: Set(permissions));

    public static ScopePrincipal StoreMember(Guid userId, string? roleSlug, IEnumerable<string>? permissions = null)
        => new(ScopeActorKind.StoreMember, UserId: userId, RoleSlug: roleSlug, Permissions: Set(permissions));

    public static ScopePrincipal StoreOwner(Guid studioUserId)
        => new(ScopeActorKind.StoreOwner, StudioUserId: studioUserId);

    public static ScopePrincipal PlatformAdmin(Guid studioUserId)
        => new(ScopeActorKind.PlatformAdmin, StudioUserId: studioUserId);

    public static ScopePrincipal ProviderActor() => new(ScopeActorKind.Provider);

    public static ScopePrincipal SystemActor() => new(ScopeActorKind.System);

    private static IReadOnlySet<string> Set(IEnumerable<string>? values)
        => values is null ? EmptyPermissions : new HashSet<string>(values, StringComparer.Ordinal);
}

public sealed record ScopeSignals(
    string? TenantSlug = null,
    ScopeKind? RequestedKind = null,
    Guid? TargetSellerId = null,
    Guid? TargetUserId = null,
    Guid? StoreOwnerUserId = null,
    string? PlatformArea = null,
    ScopePrincipal? Principal = null)
{
    public ScopePrincipal Actor => Principal ?? ScopePrincipal.Anonymous;
}

public sealed record ScopeContext(
    ScopeRef Scope,
    ScopePrincipal Principal,
    string? LegacyTenantSlug = null,
    Guid? StoreOwnerUserId = null,
    string? PlatformArea = null)
{
    public bool IsPlatform => Scope.Kind == ScopeKind.Platform;
    public string ScopeKey => Scope.Key;
}

public sealed record ScopeResolution(bool Ok, ScopeContext? Context, string? Refusal)
{
    public static ScopeResolution Resolved(ScopeContext context) => new(true, context, null);
    public static ScopeResolution Refused(string refusal) => new(false, null, refusal);
}
