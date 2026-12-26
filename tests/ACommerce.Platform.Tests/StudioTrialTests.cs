using Xunit;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;

namespace ACommerce.Platform.Tests;

public sealed class StudioTrialTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void New_trial_runs_three_days_and_is_inclusive_at_its_end()
    {
        var user = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(user, Now);

        Assert.True(StudioTrialPolicy.HasTrial(user));
        Assert.Equal(Now, user.TrialStartedAtUtc);
        Assert.Equal(Now.AddDays(3), user.TrialEndsAtUtc);
        Assert.True(StudioTrialPolicy.InTrial(user, Now));
        Assert.True(StudioTrialPolicy.InTrial(user, Now.AddDays(3)));
        Assert.False(StudioTrialPolicy.InTrial(user, Now.AddDays(3).AddSeconds(1)));
        Assert.False(StudioTrialPolicy.InTrial(new StudioUser(), Now));
    }

    [Fact]
    public void Trial_allows_one_blank_app_then_zero_after_expiry_without_subscription()
    {
        var user = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "my-store" };
        StudioTrialPolicy.StartTrial(user, Now);
        var trialPlan = StudioTrialPolicy.TrialPlanFor("my-store", user, Now);

        Assert.Equal(StudioTrialPolicy.MaxApps, StudioTrialPolicy.EffectiveStoreLimit(user, trialPlan, 40, Now));
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(user, trialPlan, 40, Now.AddDays(4)));
        Assert.Equal(1, StudioTrialPolicy.EffectiveStoreLimit(user, trialPlan, 40, Now));
        var legacy = new StudioUser { Id = Guid.NewGuid(), CreatedAt = Now };
        Assert.Equal(1, StudioTrialPolicy.EffectiveStoreLimit(legacy, null, 40, Now));
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(legacy, null, 40, Now.AddDays(4)));
        var future = new StudioUser { Id = Guid.NewGuid(), CreatedAt = Now.AddDays(5) };
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(future, null, 40, Now.AddDays(4)));

        var stoppedTrial = StudioTrialPolicy.TrialPlanFor("my-store", user, Now);
        stoppedTrial.Status = PlatformPlanStatuses.Stopped;
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(user, stoppedTrial, 40, Now));
        var stoppedPaid = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Stopped,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        };
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(user, stoppedPaid, 40, Now));
    }

    [Fact]
    public async Task Trial_plan_is_created_once_for_the_owners_first_store_and_never_overrides_a_paid_or_stopped_plan()
    {
        var now = DateTime.UtcNow;
        var owner = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(owner, now);
        var world = new DocWorld();
        world.Put(new Tenant { Id = "trial-store", Name = "متجر", OwnerUserId = owner.Id });
        world.Put(owner);

        var svc = new StudioTierService(world.Store);
        await svc.EnsureTrialPlanAsync(owner.Id, "trial-store");

        var plan = world.Read<TenantPlan>("trial-store");
        Assert.NotNull(plan);
        Assert.Equal(StudioTrialPolicy.TrialSetBy, plan!.SetBy);
        Assert.Equal(PlatformPlanStatuses.Active, plan.Status);
        Assert.Equal(StudioTrialPolicy.TrialPlanId, plan.PlanId);
        Assert.Equal(owner.TrialEndsAtUtc, plan.ExpiresAt);
        Assert.Equal(0m, plan.Price);
        Assert.Equal("trial-store", owner.TrialTenantSlug);

        var paidOwner = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(paidOwner, now);
        world.Put(new Tenant { Id = "paid-store", Name = "مدفوع", OwnerUserId = paidOwner.Id });
        world.Put(paidOwner);
        world.Put(new TenantPlan
        {
            Id = "paid-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = now, ExpiresAt = now.AddDays(30), SetBy = "studio · admin", SetAt = now,
        });
        await svc.EnsureTrialPlanAsync(paidOwner.Id, "paid-store");
        Assert.Equal("studio · admin", world.Read<TenantPlan>("paid-store")?.SetBy);
        Assert.Equal("", paidOwner.TrialTenantSlug);

        var other = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(other, now);
        world.Put(new Tenant { Id = "foreign-store", Name = "غريب", OwnerUserId = Guid.NewGuid() });
        world.Put(other);
        await svc.EnsureTrialPlanAsync(other.Id, "foreign-store");
        Assert.Null(world.Read<TenantPlan>("foreign-store"));
        Assert.Equal("", other.TrialTenantSlug);

        world.Put(new Tenant { Id = "second-store", Name = "الثاني", OwnerUserId = owner.Id });
        await svc.EnsureTrialPlanAsync(owner.Id, "second-store");
        var secondPlan = world.Read<TenantPlan>("second-store");
        Assert.NotNull(secondPlan);
        Assert.Equal(StudioTrialPolicy.TrialSetBy, secondPlan!.SetBy);
        Assert.Equal(owner.TrialEndsAtUtc, secondPlan.ExpiresAt);
        Assert.Equal("trial-store", owner.TrialTenantSlug);
    }

    [Fact]
    public async Task Trial_store_roles_keep_admin_and_two_roles_until_a_paid_plan_replaces_the_trial()
    {
        var liveNow = DateTime.UtcNow;
        var owner = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "trial-store" };
        StudioTrialPolicy.StartTrial(owner, liveNow);
        var world = new DocWorld();
        world.Put(owner);
        var svc = new StudioTierService(world.Store);
        var tenant = new Tenant
        {
            Id = "trial-store", Name = "متجر", OwnerUserId = owner.Id,
            Roles =
            [
                new() { CatalogSlug = "customer" },
                new() { CatalogSlug = "vendor" },
                new() { CatalogSlug = "tenant_admin" },
                new() { CatalogSlug = "driver" },
                new() { CatalogSlug = "rider" },
                new() { CatalogSlug = "seller" },
                new() { CatalogSlug = "service_provider" },
            ],
        };

        await svc.PrepareTrialTenantAsync(owner.Id, tenant);
        Assert.Equal(3, tenant.Roles.Count);
        Assert.Contains(tenant.Roles, r => r.CatalogSlug == "tenant_admin");

        world.Put(new TenantPlan
        {
            Id = "trial-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = liveNow, ExpiresAt = liveNow.AddDays(30), SetBy = "studio · admin", SetAt = liveNow,
        });
        var paidTenant = new Tenant
        {
            Id = "trial-store", Name = "متجر", OwnerUserId = owner.Id,
            Roles =
            [
                new() { CatalogSlug = "customer" },
                new() { CatalogSlug = "vendor" },
                new() { CatalogSlug = "tenant_admin" },
            ],
        };
        await svc.PrepareTrialTenantAsync(owner.Id, paidTenant);
        Assert.Equal(3, paidTenant.Roles.Count);
    }

    [Fact]
    public void Each_paid_plan_adds_one_slot_on_top_of_the_always_blank_trial_slot()
    {
        var user = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(user, Now);
        var anchor = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        };
        var stopped = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Stopped,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        };

        Assert.Equal(1, StudioTrialPolicy.StoreLimitForPaidPlans(user, null, 0, 40, Now));
        Assert.Equal(2, StudioTrialPolicy.StoreLimitForPaidPlans(user, null, 1, 40, Now));
        Assert.Equal(3, StudioTrialPolicy.StoreLimitForPaidPlans(user, null, 2, 40, Now));
        Assert.Equal(3, StudioTrialPolicy.StoreLimitForPaidPlans(user, null, 2, 3, Now));
        Assert.Equal(0, StudioTrialPolicy.StoreLimitForPaidPlans(user, stopped, 2, 40, Now));

        var expired = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(expired, Now.AddDays(-4));
        Assert.Equal(0, StudioTrialPolicy.StoreLimitForPaidPlans(expired, null, 0, 40, Now));
        Assert.Equal(2, StudioTrialPolicy.StoreLimitForPaidPlans(expired, null, 1, 40, Now));
        Assert.Equal(3, StudioTrialPolicy.StoreLimitForPaidPlans(expired, null, 2, 40, Now));
        Assert.Equal(2, StudioTrialPolicy.StoreLimitForPaidPlans(expired, anchor, 1, 40, Now));
    }

    [Fact]
    public void Paid_or_extended_plan_replaces_the_trial_and_restores_tier_limit()
    {
        var user = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "my-store" };
        StudioTrialPolicy.StartTrial(user, Now);
        var trialPlan = StudioTrialPolicy.TrialPlanFor("my-store", user, Now);

        Assert.False(StudioTrialPolicy.PlanReplacesTrial(user, null, Now));
        Assert.False(StudioTrialPolicy.PlanReplacesTrial(user, trialPlan, Now));

        var paid = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        };
        Assert.True(StudioTrialPolicy.PlanReplacesTrial(user, paid, Now));
        Assert.Equal(2, StudioTrialPolicy.EffectiveStoreLimit(user, paid, 40, Now));

        var extended = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(10), SetBy = StudioTrialPolicy.TrialSetBy, SetAt = Now,
        };
        Assert.True(StudioTrialPolicy.PlanReplacesTrial(user, extended, Now));
        Assert.Equal(2, StudioTrialPolicy.EffectiveStoreLimit(user, extended, 40, Now));
    }

    [Fact]
    public void Trial_plan_has_zero_price_default_grace_and_is_valid()
    {
        var user = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(user, Now);
        var plan = StudioTrialPolicy.TrialPlanFor("my-store", user, Now);

        Assert.Equal("my-store", plan.Id);
        Assert.Equal(StudioTrialPolicy.TrialPlanId, plan.PlanId);
        Assert.Equal(PlatformPlanStatuses.Active, plan.Status);
        Assert.Equal(Now, plan.StartsAt);
        Assert.Equal(user.TrialEndsAtUtc, plan.ExpiresAt);
        Assert.Equal(PlatformPlanCatalog.DefaultGraceDays, plan.GraceDays);
        Assert.Equal(0m, plan.Price);
        Assert.Equal(StudioTrialPolicy.TrialSetBy, plan.SetBy);
        Assert.True(TenantPlanPolicy.IsValid(plan));
    }

    [Fact]
    public void Legacy_account_without_timestamps_uses_created_at_and_expires_after_three_days()
    {
        var now = DateTime.UtcNow;
        var legacy = new StudioUser { Id = Guid.NewGuid(), CreatedAt = now.AddDays(-4) };
        Assert.True(StudioTrialPolicy.HasTrial(legacy));
        Assert.True(StudioTrialPolicy.TrialExpired(legacy, now));
        Assert.False(StudioTrialPolicy.InTrial(legacy, now));
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(legacy, null, 40, now));

        var noCreatedAt = new StudioUser { Id = Guid.NewGuid(), CreatedAt = default };
        Assert.True(StudioTrialPolicy.TrialExpired(noCreatedAt, now));
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(noCreatedAt, null, 40, now));
    }

    [Fact]
    public void Implicit_admin_is_kept_outside_the_two_trial_roles()
    {
        var roles = TenantAdminRolePolicy.Include(
            [new() { CatalogSlug = "customer" }, new() { CatalogSlug = "vendor" }, new() { CatalogSlug = "driver" }],
            StudioTrialPolicy.MaxRoles);
        Assert.Contains(roles, r => r.CatalogSlug == "tenant_admin");
        Assert.Equal(StudioTrialPolicy.MaxRoles, TenantAdminRolePolicy.NonAdminCount(roles));
        Assert.Equal(3, roles.Count);

        var onlyAdmin = TenantAdminRolePolicy.Include(Array.Empty<ACommerce.Kit.Roles.Role>());
        Assert.Single(onlyAdmin);
        Assert.True(TenantAdminRolePolicy.IsAdmin(onlyAdmin[0]));
    }

    [Fact]
    public void Expired_trial_grants_no_role_limit_and_does_not_trim_roles()
    {
        var now = DateTime.UtcNow;
        var owner = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "trial-store" };
        StudioTrialPolicy.StartTrial(owner, now.AddDays(-4));
        var tenant = new Tenant
        {
            Id = "trial-store", Name = "متجر", OwnerUserId = owner.Id,
            Roles = [new() { CatalogSlug = "customer" }, new() { CatalogSlug = "vendor" }, new() { CatalogSlug = "driver" }],
        };
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(owner, null, 40, now));
        Assert.False(StudioTrialPolicy.InTrial(owner, now));
        Assert.Equal(3, tenant.Roles.Count);
    }

    [Fact]
    public async Task Role_limit_is_two_non_admin_roles_only_for_a_trial_tenant_owner()
    {
        var liveNow = DateTime.UtcNow;
        var owner = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "trial-store" };
        StudioTrialPolicy.StartTrial(owner, liveNow);
        var world = new DocWorld();
        world.Put(new Tenant { Id = "trial-store", Name = "متجر", OwnerUserId = owner.Id });
        world.Put(owner);
        world.Put(StudioTrialPolicy.TrialPlanFor("trial-store", owner, Now));

        Assert.Equal(2, await StudioTrialPolicy.RoleLimitForTenantAsync(world.Store, "trial-store"));

        world.Put(new TenantPlan
        {
            Id = "trial-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        });
        Assert.Null(await StudioTrialPolicy.RoleLimitForTenantAsync(world.Store, "trial-store"));

        world.Put(new Tenant { Id = "plain-store", Name = "عادي", OwnerUserId = Guid.NewGuid() });
        Assert.Null(await StudioTrialPolicy.RoleLimitForTenantAsync(world.Store, "plain-store"));
        Assert.Null(await StudioTrialPolicy.RoleLimitForTenantAsync(world.Store, "missing-store"));
    }
}
