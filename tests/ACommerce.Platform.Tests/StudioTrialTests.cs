using Xunit;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;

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
    public void Trial_allows_two_apps_then_zero_after_expiry_without_subscription()
    {
        var user = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "my-store" };
        StudioTrialPolicy.StartTrial(user, Now);
        var trialPlan = StudioTrialPolicy.TrialPlanFor("my-store", user, Now);

        Assert.Equal(StudioTrialPolicy.MaxApps, StudioTrialPolicy.EffectiveStoreLimit(user, trialPlan, 40, Now));
        Assert.Equal(0, StudioTrialPolicy.EffectiveStoreLimit(user, trialPlan, 40, Now.AddDays(4)));
        Assert.Equal(2, StudioTrialPolicy.EffectiveStoreLimit(user, trialPlan, 40, Now));
        var noTrial = new StudioUser { Id = Guid.NewGuid() };
        Assert.Equal(40, StudioTrialPolicy.EffectiveStoreLimit(noTrial, null, 40, Now.AddDays(4)));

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
        var owner = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(owner, Now);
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
        StudioTrialPolicy.StartTrial(paidOwner, Now);
        world.Put(new Tenant { Id = "paid-store", Name = "مدفوع", OwnerUserId = paidOwner.Id });
        world.Put(paidOwner);
        world.Put(new TenantPlan
        {
            Id = "paid-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        });
        await svc.EnsureTrialPlanAsync(paidOwner.Id, "paid-store");
        Assert.Equal("studio · admin", world.Read<TenantPlan>("paid-store")?.SetBy);
        Assert.Equal("", paidOwner.TrialTenantSlug);

        var other = new StudioUser { Id = Guid.NewGuid() };
        StudioTrialPolicy.StartTrial(other, Now);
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
    public async Task Trial_store_roles_are_trimmed_to_five_until_a_paid_plan_replaces_the_trial()
    {
        var owner = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "trial-store" };
        StudioTrialPolicy.StartTrial(owner, Now);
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
        Assert.Equal(5, tenant.Roles.Count);

        world.Put(new TenantPlan
        {
            Id = "trial-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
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
    public void Paid_or_extended_plan_replaces_the_trial_and_restores_tier_limit()
    {
        var user = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "my-store" };
        StudioTrialPolicy.StartTrial(user, Now);
        var trialPlan = StudioTrialPolicy.TrialPlanFor("my-store", user, Now);

        Assert.False(StudioTrialPolicy.PlanReplacesTrial(user, null));
        Assert.False(StudioTrialPolicy.PlanReplacesTrial(user, trialPlan));

        var paid = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(30), SetBy = "studio · admin", SetAt = Now,
        };
        Assert.True(StudioTrialPolicy.PlanReplacesTrial(user, paid));
        Assert.Equal(40, StudioTrialPolicy.EffectiveStoreLimit(user, paid, 40, Now));

        var extended = new TenantPlan
        {
            Id = "my-store", PlanId = "manual", Status = PlatformPlanStatuses.Active,
            StartsAt = Now, ExpiresAt = Now.AddDays(10), SetBy = StudioTrialPolicy.TrialSetBy, SetAt = Now,
        };
        Assert.True(StudioTrialPolicy.PlanReplacesTrial(user, extended));
        Assert.Equal(40, StudioTrialPolicy.EffectiveStoreLimit(user, extended, 40, Now));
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
    public async Task Role_limit_is_five_only_for_an_active_trial_tenant_owner()
    {
        var owner = new StudioUser { Id = Guid.NewGuid(), TrialTenantSlug = "trial-store" };
        StudioTrialPolicy.StartTrial(owner, Now);
        var world = new DocWorld();
        world.Put(new Tenant { Id = "trial-store", Name = "متجر", OwnerUserId = owner.Id });
        world.Put(owner);
        world.Put(StudioTrialPolicy.TrialPlanFor("trial-store", owner, Now));

        Assert.Equal(5, await StudioTrialPolicy.RoleLimitForTenantAsync(world.Store, "trial-store"));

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
