using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ACommerce.Kit.Auth;
using ACommerce.Kit.Culture;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Xunit;

namespace ACommerce.Platform.Tests;

public class CurrentStoreMigrationTests
{
    static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    static readonly Guid Owner = Guid.Parse("00000000-0000-0000-0000-000000000123");
    static string Root => ThemeZeroEquivalenceTests.RepoRoot;
    static string Source(string path) => File.ReadAllText(Path.Combine(Root, path));
    static JsonObject Document(TenantPlan plan) => JsonSerializer.SerializeToNode(plan)!.AsObject();
    static TenantPlan Existing() => new()
    {
        Id = "store", PlanId = "manual", Status = "active", StartsAt = Now.AddDays(-10),
        ExpiresAt = Now.AddDays(20), Price = 127.5m, GraceDays = 8,
        SetBy = "previous", SetAt = Now.AddDays(-10),
        PayPalSubscriptionId = "subscription", PayPalApproveUrl = "https://example.invalid/approve",
        PayPalApprovePlanId = "plan", RenewalCancelledAt = null, PayPalSuspendedAt = null
    };

    [Fact]
    public void Missing_plan_requires_an_explicit_expiry_and_never_invents_a_period()
    {
        var result = CurrentStoreMigration.Plan("store", null, Now, null, Owner);
        Assert.True(result.NeedsExpiry);
        Assert.Equal(CurrentStoreMigration.ExpiryRequired, result.Refusal);
        Assert.False(result.Changes);
    }

    [Fact]
    public void New_manual_plan_is_active_and_zero_means_unset_not_free()
    {
        var expiry = Now.AddDays(5);
        var result = CurrentStoreMigration.Plan("store", null, Now, expiry, Owner);
        Assert.Null(result.Refusal);
        var plan = result.Patch!.Deserialize<TenantPlan>()!;
        Assert.Equal("store", plan.Id);
        Assert.Equal("manual", plan.PlanId);
        Assert.Equal("active", plan.Status);
        Assert.Equal(Now, plan.StartsAt);
        Assert.Equal(expiry, plan.ExpiresAt);
        Assert.Equal(Now, plan.SetAt);
        Assert.Equal(Owner.ToString(), plan.SetBy);
        Assert.Equal(0m, plan.Price);
        Assert.Null(TenantPlanPolicy.ShownPrice(plan));
        Assert.Null(plan.PayPalSubscriptionId);
        Assert.Equal(TenantPlanState.Active, TenantPlanPolicy.Derive(plan, Now));
    }

    [Theory]
    [InlineData("2026-12-10")]
    [InlineData("2026-12-11")]
    public void Date_only_uses_the_existing_platform_end_of_day_policy_in_utc(string input)
    {
        var at = CurrentStoreMigration.ReadExpiry(input, Now)!.Value;
        Assert.Equal(CultureTime.EndOfDayUtc(DateOnly.ParseExact(input, "yyyy-MM-dd", CultureInfo.InvariantCulture)), at);
        Assert.Equal(DateTimeKind.Utc, at.Kind);
        Assert.Equal(at, TenantPlanPolicy.ReadSetting("manual", null, input, null, null, Now).ExpiresAt);
    }

    [Theory]
    [InlineData("2026-12-10T15:00:00+03:00")]
    [InlineData("2026-12-10T12:00:00Z")]
    public void Explicit_instants_are_utc_and_not_less_than_now(string input)
        => Assert.Equal(Now, CurrentStoreMigration.ReadExpiry(input, Now));

    [Theory]
    [InlineData("")]
    [InlineData("tomorrow")]
    [InlineData("12/31/2026")]
    [InlineData("2026-12-10T15:00:00")]
    [InlineData("2026-13-10")]
    public void Ambiguous_or_invalid_dates_are_rejected(string input)
        => Assert.Equal(CurrentStoreMigration.ExpiryInvalid,
            Assert.Throws<InvalidOperationException>(() => CurrentStoreMigration.ReadExpiry(input, Now)).Message);

    [Theory]
    [InlineData("2026-12-09")]
    [InlineData("2026-12-10T11:59:59Z")]
    public void Past_dates_are_rejected(string input)
        => Assert.Equal(CurrentStoreMigration.ExpiryPast,
            Assert.Throws<InvalidOperationException>(() => CurrentStoreMigration.ReadExpiry(input, Now)).Message);

    [Fact]
    public void No_date_input_is_not_a_default_duration()
        => Assert.Null(CurrentStoreMigration.ReadExpiry(null, Now));

    [Fact]
    public void Future_active_plan_is_a_noop_even_with_another_requested_expiry()
    {
        var before = Document(Existing());
        before["FuturePayPalField"] = "retain";
        var result = CurrentStoreMigration.Plan("store", before, Now, Now.AddDays(90), Owner);
        Assert.False(result.NeedsExpiry);
        Assert.Null(result.Refusal);
        Assert.False(result.Changes);
        Assert.Equal("retain", before["FuturePayPalField"]!.GetValue<string>());
    }

    [Fact]
    public void Stopped_future_plan_can_be_activated_without_changing_a_live_paypal_arrangement()
    {
        var stored = Existing();
        stored.Status = "stopped";
        var before = Document(stored);
        before["FuturePayPalField"] = new JsonObject { ["keep"] = true };
        var original = before.ToJsonString();
        var result = CurrentStoreMigration.Plan("store", before, Now, null, Owner);
        Assert.Null(result.Refusal);
        Assert.Equal(new[] { "SetAt", "SetBy", "Status" }, result.Patch!.Select(f => f.Key).OrderBy(k => k));
        var after = CurrentStoreMigration.Merge(before, result.Patch!);
        Assert.Equal("active", after["Status"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(CurrentStoreMigration.Fields(before, before.Select(f => f.Key).Except(result.Patch!.Select(f => f.Key))),
            CurrentStoreMigration.Fields(after, before.Select(f => f.Key).Except(result.Patch!.Select(f => f.Key)))));
        Assert.Equal(original, before.ToJsonString());
        Assert.Empty(TenantPlanPolicy.ValidateChange(stored, after.Deserialize<TenantPlan>()!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Expired_live_or_suspended_paypal_plan_blocks_the_whole_application(bool suspended)
    {
        var stored = Existing();
        stored.ExpiresAt = Now.AddTicks(-1);
        if (suspended)
        {
            stored.PayPalSuspendedAt = Now.AddDays(-1);
            stored.RenewalCancelledAt = Now.AddDays(-1);
        }
        Assert.True(TenantPlanPolicy.HoldsLiveSubscription(stored));
        var result = CurrentStoreMigration.Plan("store", Document(stored), Now, Now.AddDays(5), Owner);
        Assert.True(result.NeedsExpiry);
        Assert.Equal(CurrentStoreMigration.LiveSubscription, result.Refusal);
        Assert.False(result.Changes);
    }

    [Fact]
    public void Expired_cancelled_plan_preserves_price_plan_start_and_all_paypal_fields()
    {
        var stored = Existing();
        stored.ExpiresAt = Now.AddDays(-1);
        stored.RenewalCancelledAt = Now.AddDays(-2);
        var before = Document(stored);
        before["FuturePayPalField"] = "unchanged";
        var result = CurrentStoreMigration.Plan("store", before, Now, Now.AddDays(7), Owner);
        Assert.Null(result.Refusal);
        Assert.True(result.NeedsExpiry);
        var after = CurrentStoreMigration.Merge(before, result.Patch!);
        Assert.Equal(stored.Price, after.Deserialize<TenantPlan>()!.Price);
        foreach (var key in before.Select(f => f.Key).Except(new[] { "ExpiresAt", "SetAt", "SetBy" }))
            Assert.True(JsonNode.DeepEquals(before[key], after[key]), key);
    }

    [Fact]
    public void An_identical_rerun_never_recreates_or_retimes_the_plan()
    {
        var first = CurrentStoreMigration.Plan("store", null, Now, Now.AddDays(7), Owner);
        var after = first.Patch!;
        var serialized = after.ToJsonString();
        var repeated = CurrentStoreMigration.Plan("store", after, Now.AddHours(1), Now.AddDays(7), Owner);
        Assert.Null(repeated.Refusal);
        Assert.False(repeated.NeedsExpiry);
        Assert.False(repeated.Changes);
        Assert.Equal(serialized, after.ToJsonString());
    }

    [Fact]
    public void Exact_expiry_boundary_is_still_active_and_needs_no_new_date()
    {
        var stored = Existing();
        stored.ExpiresAt = Now;
        var result = CurrentStoreMigration.Plan("store", Document(stored), Now, null, Owner);
        Assert.False(result.NeedsExpiry);
        Assert.Null(result.Refusal);
        Assert.False(result.Changes);
    }

    [Fact]
    public void Invalid_existing_plan_and_mismatched_identity_fail_closed()
    {
        var stored = Existing();
        Assert.Equal("plan_identity_mismatch", CurrentStoreMigration.Plan("other", Document(stored), Now, null, Owner).Refusal);
        stored.Price = -1m;
        Assert.Equal("plan_period_or_fields_invalid", CurrentStoreMigration.Plan("store", Document(stored), Now, null, Owner).Refusal);
    }

    [Fact]
    public void Store_patch_only_changes_owner_and_channel_and_is_idempotent()
    {
        var before = new JsonObject { ["AuthChannel"] = "phone", ["OwnerUserId"] = Guid.Empty.ToString(),
            ["IsSuspended"] = true, ["BrandColor"] = "#123456", ["Roles"] = new JsonArray() };
        var patch = CurrentStoreMigration.StorePatch(before, Owner);
        Assert.Equal(new[] { "AuthChannel", "OwnerUserId" }, patch.Select(f => f.Key).OrderBy(k => k));
        var after = CurrentStoreMigration.Merge(before, patch);
        Assert.True(after["IsSuspended"]!.GetValue<bool>());
        Assert.Equal("#123456", after["BrandColor"]!.GetValue<string>());
        Assert.Empty(CurrentStoreMigration.StorePatch(after, Owner));
        Assert.Equal("phone", before["AuthChannel"]!.GetValue<string>());
    }

    [Fact]
    public void Rollback_field_guards_distinguish_missing_null_and_later_changes()
    {
        var applied = new JsonObject { ["IsPlatformAdmin"] = true };
        var live = new JsonObject { ["IsPlatformAdmin"] = true, ["LastLoginAt"] = "later" };
        Assert.True(CurrentStoreMigration.AppliedFieldsMatch(live, applied));
        live["IsPlatformAdmin"] = false;
        Assert.False(CurrentStoreMigration.AppliedFieldsMatch(live, applied));
        Assert.False(CurrentStoreMigration.AppliedFieldsMatch(new JsonObject(), new JsonObject { ["AuthChannel"] = null }));
        Assert.True(CurrentStoreMigration.AppliedFieldsMatch(new JsonObject { ["AuthChannel"] = null }, new JsonObject { ["AuthChannel"] = null }));
        Assert.Empty(CurrentStoreMigration.Fields(new JsonObject(), ["OwnerUserId", "AuthChannel"]));
    }

    [Theory]
    [InlineData(0, null, "host", "host", true, "no_stores_checked")]
    [InlineData(3, null, "host", "host", true, "confirm_store_count_mismatch")]
    [InlineData(3, 2, "host", "host", true, "confirm_store_count_mismatch")]
    [InlineData(3, 3, null, "host", true, "expected_host_mismatch")]
    [InlineData(3, 3, "other", "host", true, "expected_host_mismatch")]
    [InlineData(3, 3, "host", "host", false, "email_provider_not_confirmed")]
    [InlineData(3, 3, "HOST", "host", true, null)]
    public void Apply_requires_count_host_and_a_checked_email_provider(int count, int? confirmed,
        string? expected, string actual, bool provider, string? refusal)
        => Assert.Equal(refusal, CurrentStoreMigration.ApplyRefusal(count, confirmed, expected, actual, provider));

    [Fact]
    public void Owner_must_be_one_existing_live_normalized_account_without_merging_or_creating()
    {
        var email = EmailAddress.Normalize("  ACommerce.ECommerce@GMAIL.COM  ");
        Assert.Equal(CurrentStoreMigration.DefaultOwnerEmail, email);
        Assert.Null(CurrentStoreMigration.OwnerRefusal([(Owner, email, false)], email));
        Assert.Equal("owner_account_not_unique_or_missing", CurrentStoreMigration.OwnerRefusal([], email));
        Assert.Equal("owner_account_not_unique_or_missing", CurrentStoreMigration.OwnerRefusal([(Owner, email, false), (Guid.NewGuid(), email, false)], email));
        Assert.Equal("owner_account_deleted_or_invalid", CurrentStoreMigration.OwnerRefusal([(Owner, email, true)], email));
        Assert.Equal("owner_account_deleted_or_invalid", CurrentStoreMigration.OwnerRefusal([(Guid.Empty, email, false)], email));
        Assert.Equal("owner_email_not_stored_normalized", CurrentStoreMigration.OwnerRefusal([(Owner, email.ToUpperInvariant(), false)], email));
        Assert.Equal("owner_email_invalid", CurrentStoreMigration.OwnerRefusal([], "invalid"));
    }

    [Fact]
    public void Email_is_the_new_default_but_explicit_legacy_channels_and_otp_guards_survive()
    {
        Assert.Equal("email", new Tenant().AuthChannel);
        Assert.Equal(StudioAuthMethod.Email, StudioAuthDoor.Active(null, StudioAuthDoor.Offered(true, true)));
        Assert.Equal(StudioAuthMethod.Phone, StudioAuthDoor.Active("phone", StudioAuthDoor.Offered(true, true)));
        Assert.Null(StudioAuthDoor.Active(null, StudioAuthDoor.Offered(false, false)));
        var offered = TenantAuthChannelDoor.Offered(true, true, true);
        Assert.Equal("email", TenantAuthChannelDoor.Default(offered));
        Assert.Equal("phone", TenantAuthChannelDoor.Choose("phone", offered));
        Assert.Equal("nafath", TenantAuthChannelDoor.Choose("nafath", offered));
        Assert.Null(TenantAuthChannelDoor.Default(TenantAuthChannelDoor.Offered(false, false, false)));
        var auth = Source("libs/templates/ACommerce.Templates.Customer.Marketplace/Services/Incubator/StudioAuth.cs");
        Assert.Contains("AuthHandlers.ConsumeAttempt(", auth);
        Assert.Contains("AuthHandlers.TryConsumeVerifyQuota", auth);
        Assert.Contains("OtpSendGuard.SendWithinAsync", auth);
        Assert.Contains("u.Email == subject", auth);
        Assert.Contains($"const string Tenant = \"{CurrentStoreMigration.StudioTenant}\"", auth);
        Assert.Contains("AuthChannelSelection.AssertNoStubsOutsideDevelopment(", Source("apps/V1.App/Program.cs"));
    }

    [Fact]
    public void Default_seed_uses_email_and_does_not_rewrite_existing_stores_on_boot()
    {
        var seed = Source("apps/V1.App/Seed/PlatformSeed.cs");
        Assert.Equal(3, seed.Split("authChannel: \"email\"", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("authChannel: \"phone\"", seed);
        Assert.DoesNotContain("authChannel: \"nafath\"", seed);
        var untouched = seed.IndexOf("if (existing is not null)", StringComparison.Ordinal);
        Assert.True(untouched > 0);
        Assert.Contains("return;", seed[untouched..seed.IndexOf("var tenant = new Tenant", untouched, StringComparison.Ordinal)]);
        var program = Source("apps/V1.App/Program.cs");
        Assert.True(program.IndexOf("await PlatformAdminSeeder.RunAsync", StringComparison.Ordinal)
            < program.IndexOf(".StudioOwnershipSeeder.RunAsync", StringComparison.Ordinal));
        Assert.DoesNotContain("CurrentStoreMigration", program);
        Assert.DoesNotContain("manage-current-stores", program);
        var create = Source("libs/templates/ACommerce.Templates.Customer.Marketplace/Components/Pages/Admin/CreateTenant.razor");
        Assert.Contains("Form?[\"channel\"] is not \"phone\" and not \"nafath\"", create);
    }

    static IReadOnlyList<string> MissingSafetyMarkers(string source)
    {
        string[] markers = ["IsolationLevel.Serializable", "SET TRANSACTION READ ONLY", " FOR UPDATE", "AND data = @before::jsonb",
            "CurrentStoreMigration.ApplyRefusal(stores.Count", "CurrentStoreMigration.OwnerRefusal", "--email-provider-confirmed",
            "information_schema.columns", "mt_doc_tenant", "mt_doc_studiouser", "mt_doc_tenantplan", "mt_deleted",
            "data[\"DeletedAt\"]", "document_identity_mismatch", "data[\"Id\"]", "CurrentStoreMigration.StudioTenant",
            "tenant_id = @studio", "lower(btrim(data->>'Email')) = @email",
            "FileMode.CreateNew", "UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite", "file.Flush(flushToDisk: true)",
            "TenantPlanBefore", "[\"OwnerUserId\", \"AuthChannel\"]", "[\"IsPlatformAdmin\"]", "ROLLBACK SAVED (0600)",
            "IF NOT FOUND THEN RAISE EXCEPTION", "END; $restore$;", "IS NOT DISTINCT FROM", "data = {SqlJson(change.After)}",
            "cmd.Parameters.AddWithValue", "Guid.NewGuid()", "mt_version", "await cmd.ExecuteNonQueryAsync() != 1",
            "await tx.CommitAsync()", "post-transaction verification failed", "IncludeErrorDetail = false", "LogParameters = false"];
        return markers.Where(m => !source.Contains(m, StringComparison.Ordinal)).ToArray();
    }

    [Fact]
    public void Script_is_direct_parameterized_sql_with_fail_closed_guards_private_backup_and_verification()
    {
        var script = Source("scripts/manage-current-stores.cs");
        Assert.True(script.Split('\n').Length > 100);
        Assert.Empty(MissingSafetyMarkers(script));
        Assert.Contains("var guards = table.Name == Plans ? $\"data = {SqlJson(change.After)}\"", script);
        Assert.DoesNotContain("DocumentStore", script);
        Assert.DoesNotContain("AutoCreate", script);
        Assert.DoesNotContain("SaveChangesAsync", script);
        Assert.DoesNotContain("CREATE TABLE", script);
        Assert.DoesNotContain("ALTER TABLE", script);
        Assert.DoesNotContain("Console.WriteLine(cs", script);
        Assert.DoesNotContain("Console.Error.WriteLine(e", script);
        Assert.DoesNotContain("Console.WriteLine(builder", script);
        Assert.DoesNotContain("INSERT INTO platform.mt_doc_studiouser", script);
        Assert.DoesNotContain("new StudioUser", script);
        var backup = script.IndexOf("var backup = Backup(", StringComparison.Ordinal);
        var apply = script.IndexOf("await ApplyAsync(connection, tx, change)", StringComparison.Ordinal);
        var commit = script.IndexOf("await tx.CommitAsync()", StringComparison.Ordinal);
        Assert.True(backup > 0 && apply > backup && commit > apply);
        Assert.Contains("if (!options.Apply)", script[..backup]);
        Assert.Contains("if (refusals.Count > 0)", script[..backup]);
        Assert.Contains("await VerifyAsync(", script[apply..commit]);
        Assert.Contains("await VerifyAsync(", script[commit..]);
        Assert.Contains("if (changes.Count > 0)", script[..backup]);
    }

    [Theory]
    [InlineData(" FOR UPDATE")]
    [InlineData("AND data = @before::jsonb")]
    [InlineData("FileMode.CreateNew")]
    [InlineData("tenant_id = @studio")]
    [InlineData("--email-provider-confirmed")]
    public void Source_safety_checker_rejects_a_removed_guard(string marker)
    {
        var script = Source("scripts/manage-current-stores.cs");
        Assert.Contains(marker, script);
        Assert.Contains(marker, MissingSafetyMarkers(script.Replace(marker, "", StringComparison.Ordinal)));
    }
}
