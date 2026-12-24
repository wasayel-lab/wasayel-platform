using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Server;
using ACommerce.Kit.Roles;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace;
using ACommerce.Templates.Customer.Marketplace.Services;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ACommerce.Platform.Tests;

public class ScopeModelTests
{
    private sealed class RecordingSink : IScopeShadowSink
    {
        public List<ScopeShadowRecord> Records { get; } = new();
        public void Record(ScopeShadowRecord record) => Records.Add(record);
    }

    private const string Slug = "flower-shop";
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SellerId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid CustomerId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    // ─── نموذج النطاق النقي ───────────────────────────────────────────────

    [Fact]
    public void ScopeRef_LegacySlugs_MapPlatformSentinelsAndStores()
    {
        Assert.Equal(ScopeKind.Platform, ScopeRef.FromLegacyTenantSlug("_admin").Kind);
        Assert.Equal(ScopeKind.Platform, ScopeRef.FromLegacyTenantSlug("_platform").Kind);
        var store = ScopeRef.FromLegacyTenantSlug("  FLOWER-SHOP ");
        Assert.Equal(ScopeKind.Store, store.Kind);
        Assert.Equal(Slug, store.StoreSlug);
        Assert.True(store.IsValid);
    }

    [Fact]
    public void ScopeRef_Hierarchy_AndKeys()
    {
        var store = ScopeRef.StoreScope(Slug);
        var seller = ScopeRef.Seller(Slug, SellerId);
        var customer = ScopeRef.Customer(Slug, CustomerId);

        Assert.Equal(ScopeRef.PlatformScope, store.Parent);
        Assert.Equal(store, seller.Parent);
        Assert.Equal(store, customer.Parent);
        Assert.Null(ScopeRef.PlatformScope.Parent);

        Assert.True(seller.IsWithin(store));
        Assert.True(seller.IsWithin(ScopeRef.PlatformScope));
        Assert.False(seller.IsWithin(ScopeRef.StoreScope("other")));
        Assert.False(customer.IsWithin(seller));

        Assert.Equal("platform", ScopeRef.PlatformScope.Key);
        Assert.Equal($"store:{Slug}", store.Key);
        Assert.Equal($"store:{Slug}/seller:{SellerId:D}", seller.Key);
        Assert.Equal($"store:{Slug}/customer:{CustomerId:D}", customer.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad slug")]
    [InlineData("bad!slug")]
    [InlineData("bad/slash")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ScopeRef_InvalidSlugs_AreRejected(string slug)
    {
        Assert.False(ScopeRef.IsValidSlug(slug));
        Assert.False(ScopeRef.StoreScope(slug).IsValid);
    }

    // ─── المحلّل ──────────────────────────────────────────────────────────

    [Fact]
    public void Resolver_NormalizesStoreAndInferredChildren()
    {
        var resolver = new ScopeResolver();

        var store = resolver.Resolve(new ScopeSignals(TenantSlug: "  Flower-Shop "));
        Assert.True(store.Ok);
        Assert.Equal(ScopeKind.Store, store.Context!.Scope.Kind);
        Assert.Equal(Slug, store.Context.LegacyTenantSlug);

        var seller = resolver.Resolve(new ScopeSignals(TenantSlug: Slug, TargetSellerId: SellerId));
        Assert.Equal(ScopeKind.Seller, seller.Context!.Scope.Kind);
        Assert.Equal(SellerId, seller.Context.Scope.SellerId);

        var customer = resolver.Resolve(new ScopeSignals(TenantSlug: Slug, TargetUserId: CustomerId));
        Assert.Equal(ScopeKind.Customer, customer.Context!.Scope.Kind);
        Assert.Equal(CustomerId, customer.Context.Scope.UserId);
    }

    [Fact]
    public void Resolver_PlatformSentinelsAndArea()
    {
        var resolver = new ScopeResolver();

        var admin = resolver.Resolve(new ScopeSignals(TenantSlug: "_admin"));
        Assert.True(admin.Ok);
        Assert.True(admin.Context!.IsPlatform);

        var area = resolver.Resolve(new ScopeSignals(PlatformArea: "admin"));
        Assert.True(area.Ok);
        Assert.True(area.Context!.IsPlatform);
        Assert.Equal("platform", area.Context.ScopeKey);
    }

    [Theory]
    [InlineData("", null, ScopeRefusalCodes.StoreMissing)]
    [InlineData("_admin", ScopeKind.Store, ScopeRefusalCodes.PlatformIsNotStore)]
    [InlineData("_platform", ScopeKind.Seller, ScopeRefusalCodes.PlatformIsNotStore)]
    [InlineData("bad slug", ScopeKind.Store, ScopeRefusalCodes.StoreInvalid)]
    [InlineData("store", ScopeKind.Seller, ScopeRefusalCodes.SellerMissing)]
    [InlineData("store", ScopeKind.Customer, ScopeRefusalCodes.CustomerMissing)]
    public void Resolver_RefusesInvalidRequests(string slug, ScopeKind? kind, string expected)
    {
        var resolver = new ScopeResolver();
        var resolution = resolver.Resolve(new ScopeSignals(
            TenantSlug: slug,
            RequestedKind: kind,
            TargetSellerId: kind == ScopeKind.Seller ? Guid.Empty : null,
            TargetUserId: kind == ScopeKind.Customer ? Guid.Empty : null));

        Assert.False(resolution.Ok);
        Assert.Equal(expected, resolution.Refusal);
    }

    [Fact]
    public void Resolver_ExplicitPlatform_RefusesStoreSlug()
    {
        var resolver = new ScopeResolver();
        var resolution = resolver.Resolve(new ScopeSignals(
            TenantSlug: Slug, RequestedKind: ScopeKind.Platform));

        Assert.False(resolution.Ok);
        Assert.Equal(ScopeRefusalCodes.WrongScope, resolution.Refusal);
    }

    // ─── السياسة ──────────────────────────────────────────────────────────

    [Fact]
    public void Policy_PlatformScope_AllowsOnlyAdminOrSystem()
    {
        var signals = new ScopeSignals(TenantSlug: "_admin", RequestedKind: ScopeKind.Platform);
        var requirement = ScopeRequirement.Platform();

        var admin = Resolve(signals with { Principal = ScopePrincipal.PlatformAdmin(OwnerId) });
        Assert.True(ScopePolicy.Authorize(admin, requirement).Allowed);

        var system = Resolve(signals with { Principal = ScopePrincipal.SystemActor() });
        Assert.True(ScopePolicy.Authorize(system, requirement).Allowed);

        var user = Resolve(signals with { Principal = ScopePrincipal.User(OwnerId) });
        var denied = ScopePolicy.Authorize(user, requirement);
        Assert.False(denied.Allowed);
        Assert.Equal(ScopeRefusalCodes.Forbidden, denied.Refusal);

        var anonymous = Resolve(signals);
        Assert.Equal(ScopeRefusalCodes.Unauthenticated,
            ScopePolicy.Authorize(anonymous, requirement).Refusal);
    }

    [Fact]
    public void Policy_StoreScope_EnforcesOwnerIdentityAndMemberPermission()
    {
        var requirement = ScopeRequirement.StoreScope("tenant.manage", allowPlatformAdmin: false);
        var ownerSignals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.StoreOwner(OwnerId));
        Assert.True(ScopePolicy.Authorize(Resolve(ownerSignals), requirement).Allowed);

        var wrongOwner = ownerSignals with { Principal = ScopePrincipal.StoreOwner(Guid.NewGuid()) };
        Assert.Equal(ScopeRefusalCodes.OwnerMismatch,
            ScopePolicy.Authorize(Resolve(wrongOwner), requirement).Refusal);

        var member = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.StoreMember(
                Guid.NewGuid(), "tenant_admin", new[] { "tenant.manage" }));
        Assert.True(ScopePolicy.Authorize(Resolve(member), requirement).Allowed);

        var memberWithout = member with
        {
            Principal = ScopePrincipal.StoreMember(Guid.NewGuid(), "customer")
        };
        Assert.Equal(ScopeRefusalCodes.PermissionMissing,
            ScopePolicy.Authorize(Resolve(memberWithout), requirement).Refusal);
    }

    [Fact]
    public void Policy_SellerAndCustomer_RequireMatchingIdentity()
    {
        var sellerRequirement = ScopeRequirement.Seller();
        var sellerSignals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Seller,
            TargetSellerId: SellerId,
            Principal: ScopePrincipal.Seller(Guid.NewGuid(), SellerId));
        Assert.True(ScopePolicy.Authorize(Resolve(sellerSignals), sellerRequirement).Allowed);

        var otherSeller = sellerSignals with
        {
            Principal = ScopePrincipal.Seller(Guid.NewGuid(), Guid.NewGuid())
        };
        Assert.Equal(ScopeRefusalCodes.SellerMismatch,
            ScopePolicy.Authorize(Resolve(otherSeller), sellerRequirement).Refusal);

        var customerRequirement = ScopeRequirement.Customer();
        var customerSignals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Customer,
            TargetUserId: CustomerId,
            Principal: ScopePrincipal.Customer(CustomerId));
        Assert.True(ScopePolicy.Authorize(Resolve(customerSignals), customerRequirement).Allowed);

        var otherCustomer = customerSignals with
        {
            Principal = ScopePrincipal.Customer(Guid.NewGuid())
        };
        Assert.Equal(ScopeRefusalCodes.CustomerMismatch,
            ScopePolicy.Authorize(Resolve(otherCustomer), customerRequirement).Refusal);
    }

    [Fact]
    public void Policy_WrongScope_IsRefused()
    {
        var store = Resolve(new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            Principal: ScopePrincipal.StoreOwner(OwnerId)));
        var decision = ScopePolicy.Authorize(store, ScopeRequirement.Platform());
        Assert.False(decision.Allowed);
        Assert.Equal(ScopeRefusalCodes.WrongScope, decision.Refusal);
    }

    // ─── المقارنة وخط الأنابيب ────────────────────────────────────────────

    [Fact]
    public void ShadowComparer_DistinguishesAllVerdicts()
    {
        var resolutionOk = new ScopeResolution(
            true,
            new ScopeContext(ScopeRef.StoreScope(Slug), ScopePrincipal.Anonymous),
            null);
        var resolutionOther = new ScopeResolution(
            true,
            new ScopeContext(ScopeRef.StoreScope("other"), ScopePrincipal.Anonymous),
            null);

        Assert.Equal(ScopeShadowVerdict.AgreeAllowed,
            ScopeShadowComparer.Compare("u", ScopeMode.Shadow, resolutionOk,
                ScopeDecision.Permit(), LegacyScopeDecision.Allow($"store:{Slug}")).Verdict);
        Assert.Equal(ScopeShadowVerdict.AgreeRefused,
            ScopeShadowComparer.Compare("u", ScopeMode.Shadow, resolutionOk,
                ScopeDecision.Deny("x"), LegacyScopeDecision.Deny("y", $"store:{Slug}")).Verdict);
        Assert.Equal(ScopeShadowVerdict.DecisionMismatch,
            ScopeShadowComparer.Compare("u", ScopeMode.Shadow, resolutionOk,
                ScopeDecision.Deny("x"), LegacyScopeDecision.Allow($"store:{Slug}")).Verdict);
        Assert.Equal(ScopeShadowVerdict.ScopeMismatch,
            ScopeShadowComparer.Compare("u", ScopeMode.Shadow, resolutionOther,
                ScopeDecision.Permit(), LegacyScopeDecision.Allow($"store:{Slug}")).Verdict);
    }

    [Fact]
    public async Task Pipeline_ShadowMode_UsesLegacyGateAndStillRecordsMismatch()
    {
        var sink = new RecordingSink();
        var pipeline = new UseCasePipeline(new ScopeResolver(), sink);
        var descriptor = new UseCaseDescriptor(
            "demo.shadow",
            ScopeRequirement.StoreScope("tenant.manage", allowPlatformAdmin: false),
            ScopeMode.Shadow);
        var signals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.Anonymous);

        var calls = 0;
        var outcome = await pipeline.RunAsync(
            descriptor,
            signals,
            LegacyScopeDecision.Allow($"store:{Slug}"),
            (_, _) => { calls++; return Task.FromResult("ok"); });

        Assert.True(outcome.Ok);
        Assert.Equal("ok", outcome.Value);
        Assert.Equal(1, calls);
        var record = Assert.Single(sink.Records);
        Assert.Equal(ScopeShadowVerdict.DecisionMismatch, record.Verdict);
    }

    [Fact]
    public async Task Pipeline_ShadowMode_RefusesWhenLegacyRefuses()
    {
        var sink = new RecordingSink();
        var pipeline = new UseCasePipeline(new ScopeResolver(), sink);
        var descriptor = new UseCaseDescriptor(
            "demo.shadow",
            ScopeRequirement.StoreScope(),
            ScopeMode.Shadow);
        var signals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.StoreOwner(OwnerId));

        var calls = 0;
        var outcome = await pipeline.RunAsync(
            descriptor,
            signals,
            LegacyScopeDecision.Deny("legacy_no", $"store:{Slug}"),
            (_, _) => { calls++; return Task.FromResult("ok"); });

        Assert.False(outcome.Ok);
        Assert.Equal("legacy_no", outcome.Refusal);
        Assert.Equal(0, calls);
        Assert.Equal(ScopeShadowVerdict.DecisionMismatch, Assert.Single(sink.Records).Verdict);
    }

    [Fact]
    public async Task Pipeline_EnforceMode_UsesScopedDecision()
    {
        var sink = new RecordingSink();
        var pipeline = new UseCasePipeline(new ScopeResolver(), sink);
        var descriptor = new UseCaseDescriptor(
            "demo.enforce",
            ScopeRequirement.StoreScope("tenant.manage", allowPlatformAdmin: false),
            ScopeMode.Enforce);
        var signals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.Anonymous);

        var outcome = await pipeline.RunAsync(
            descriptor,
            signals,
            LegacyScopeDecision.Allow($"store:{Slug}"),
            (_, _) => Task.FromResult("ok"));

        Assert.False(outcome.Ok);
        Assert.Equal(ScopeRefusalCodes.Unauthenticated, outcome.Refusal);
        Assert.Null(outcome.Value);
        Assert.Equal(ScopeShadowVerdict.DecisionMismatch, Assert.Single(sink.Records).Verdict);
    }

    [Fact]
    public async Task Pipeline_EnforceMode_ExecutesWithResolvedContext()
    {
        var pipeline = new UseCasePipeline(new ScopeResolver(), new RecordingSink());
        var descriptor = new UseCaseDescriptor(
            "demo.enforce.ok",
            ScopeRequirement.StoreScope(),
            ScopeMode.Enforce);
        var signals = new ScopeSignals(
            TenantSlug: Slug,
            RequestedKind: ScopeKind.Store,
            StoreOwnerUserId: OwnerId,
            Principal: ScopePrincipal.StoreOwner(OwnerId));

        var outcome = await pipeline.RunAsync(
            descriptor,
            signals,
            LegacyScopeDecision.Allow($"store:{Slug}"),
            (ctx, _) => Task.FromResult(ctx.ScopeKey));

        Assert.True(outcome.Ok);
        Assert.Equal($"store:{Slug}", outcome.Value);
        Assert.Equal($"store:{Slug}", outcome.Context!.ScopeKey);
    }

    // ─── ربط الحارسين بوضع الظل ───────────────────────────────────────────

    [Fact]
    public async Task TenantAdminGuard_Owner_KeepsDecisionAndRecordsAgreeingShadow()
    {
        var tenant = TenantWithOwner();
        var world = new DocWorld().Put(tenant);
        var sink = new RecordingSink();
        var accessor = AccessorWithCookie(
            StudioAuth.CookieName,
            AuthHandlers.MakeToken(OwnerId, StudioAuth.Tenant));
        var guard = new TenantAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        Assert.True(await guard.CanAdministerAsync(tenant.Id));

        var record = Assert.Single(sink.Records);
        Assert.Equal("tenant.admin", record.UseCaseId);
        Assert.Equal(ScopeMode.Shadow, record.Mode);
        Assert.Equal(ScopeShadowVerdict.AgreeAllowed, record.Verdict);
        Assert.Equal($"store:{Slug}", record.ScopedScopeKey);
    }

    [Fact]
    public async Task TenantAdminGuard_ManagingMember_KeepsDecisionAndRecordsAgreeingShadow()
    {
        var tenant = TenantWithOwner(RoleWith("tenant_admin", "tenant.manage"));
        var member = UserWith("tenant_admin");
        var world = new DocWorld().Put(tenant).Put(member);
        var sink = new RecordingSink();
        var accessor = AccessorWithCookie(
            AuthSession.CookieName(tenant.Id),
            AuthHandlers.MakeToken(member.Id, tenant.Id));
        var guard = new TenantAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        Assert.True(await guard.CanAdministerAsync(tenant.Id));

        var record = Assert.Single(sink.Records);
        Assert.Equal(ScopeShadowVerdict.AgreeAllowed, record.Verdict);
    }

    [Fact]
    public async Task TenantAdminGuard_Anonymous_KeepsRefusalAndRecordsAgreeingShadow()
    {
        var tenant = TenantWithOwner();
        var world = new DocWorld().Put(tenant);
        var sink = new RecordingSink();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var guard = new TenantAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        Assert.False(await guard.CanAdministerAsync(tenant.Id));

        var record = Assert.Single(sink.Records);
        Assert.Equal(ScopeShadowVerdict.AgreeRefused, record.Verdict);
        Assert.Equal($"store:{Slug}", record.ScopedScopeKey);
    }

    [Fact]
    public async Task TenantAdminGuard_MemberWithoutManage_RecordsAgreeingRefusal()
    {
        var tenant = TenantWithOwner(RoleWith("customer", "listing.browse"));
        var member = UserWith("customer");
        var world = new DocWorld().Put(tenant).Put(member);
        var sink = new RecordingSink();
        var accessor = AccessorWithCookie(
            AuthSession.CookieName(tenant.Id),
            AuthHandlers.MakeToken(member.Id, tenant.Id));
        var guard = new TenantAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        Assert.False(await guard.CanAdministerAsync(tenant.Id));
        Assert.Equal(ScopeShadowVerdict.AgreeRefused, Assert.Single(sink.Records).Verdict);
    }

    [Fact]
    public async Task PlatformAdminGuard_Admin_KeepsDecisionAndRecordsAgreeingShadow()
    {
        var admin = new StudioUser
        {
            Id = OwnerId,
            Phone = "0500000000",
            IsPlatformAdmin = true
        };
        var world = new DocWorld().Put(admin);
        var sink = new RecordingSink();
        var accessor = AccessorWithCookie(
            StudioAuth.CookieName,
            AuthHandlers.MakeToken(admin.Id, StudioAuth.Tenant));
        var guard = new PlatformAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        var decision = await guard.EvaluateAsync();

        Assert.True(decision.Allowed);
        var record = Assert.Single(sink.Records);
        Assert.Equal("platform.admin", record.UseCaseId);
        Assert.Equal(ScopeShadowVerdict.AgreeAllowed, record.Verdict);
        Assert.Equal("platform", record.ScopedScopeKey);
    }

    [Fact]
    public async Task PlatformAdminGuard_Anonymous_KeepsOutcomeAndRecordsAgreeingShadow()
    {
        var world = new DocWorld();
        var sink = new RecordingSink();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var guard = new PlatformAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        var decision = await guard.EvaluateAsync();

        Assert.Equal(PlatformAdminOutcome.Anonymous, decision.Outcome);
        var record = Assert.Single(sink.Records);
        Assert.Equal(ScopeShadowVerdict.AgreeRefused, record.Verdict);
        Assert.Equal("platform", record.ScopedScopeKey);
    }

    [Fact]
    public async Task PlatformAdminGuard_NonAdmin_RecordsAgreeingRefusal()
    {
        var user = new StudioUser
        {
            Id = OwnerId,
            Phone = "0500000001",
            IsPlatformAdmin = false
        };
        var world = new DocWorld().Put(user);
        var sink = new RecordingSink();
        var accessor = AccessorWithCookie(
            StudioAuth.CookieName,
            AuthHandlers.MakeToken(user.Id, StudioAuth.Tenant));
        var guard = new PlatformAdminGuard(
            world.Store, new StudioAuth(accessor), accessor,
            new UseCasePipeline(new ScopeResolver(), sink));

        var decision = await guard.EvaluateAsync();

        Assert.Equal(PlatformAdminOutcome.NotAdmin, decision.Outcome);
        Assert.Equal(ScopeShadowVerdict.AgreeRefused, Assert.Single(sink.Records).Verdict);
    }

    // ─── أدوات ────────────────────────────────────────────────────────────

    private static ScopeContext Resolve(ScopeSignals signals)
    {
        var resolution = new ScopeResolver().Resolve(signals);
        Assert.True(resolution.Ok, resolution.Refusal);
        return resolution.Context!;
    }

    private static Tenant TenantWithOwner(params Role[] roles)
        => new()
        {
            Id = Slug,
            Name = "متجر",
            OwnerUserId = OwnerId,
            Roles = roles.ToList()
        };

    private static Role RoleWith(string slug, params string[] permissions)
        => new() { Slug = slug, Label = slug, Permissions = permissions.ToList() };

    private static User UserWith(string activeRole)
        => new()
        {
            Id = Guid.NewGuid(),
            TenantSlug = Slug,
            ActiveRole = activeRole
        };

    private static IHttpContextAccessor AccessorWithCookie(string name, string value)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Headers.Cookie = $"{name}={value}";
        return new HttpContextAccessor { HttpContext = ctx };
    }
}
