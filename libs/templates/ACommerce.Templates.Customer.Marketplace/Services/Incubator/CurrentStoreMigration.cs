using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ACommerce.Kit.Auth;
using ACommerce.Kit.Culture;
using ACommerce.Kit.Subscriptions;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public static class CurrentStoreMigration
{
    public const string DefaultOwnerEmail = "acommerce.ecommerce@gmail.com";
    public const string StudioTenant = "_studio";
    public const string ExpiryRequired = "expires_at_required";
    public const string ExpiryInvalid = "expires_at_invalid";
    public const string ExpiryPast = "expires_at_past";
    public const string LiveSubscription = "live_subscription_needs_expiry";

    public sealed record Activation(bool NeedsExpiry, JsonObject? Patch, string? Refusal)
    {
        public bool Changes => Patch is { Count: > 0 };
    }

    public static DateTime? ReadExpiry(string? text, DateTime now)
    {
        if (text is null) return null;
        text = text.Trim();
        DateTime at;
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day))
            at = CultureTime.EndOfDayUtc(day);
        else if (Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|[+-]\d{2}:\d{2})$")
                 && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                     DateTimeStyles.None, out var instant))
            at = instant.UtcDateTime;
        else throw new InvalidOperationException(ExpiryInvalid);
        if (at < now) throw new InvalidOperationException(ExpiryPast);
        return at;
    }

    public static string? ApplyRefusal(int stores, int? confirmed, string? expectedHost,
        string? actualHost, bool emailProviderConfirmed)
    {
        if (stores == 0) return "no_stores_checked";
        if (confirmed != stores) return "confirm_store_count_mismatch";
        if (string.IsNullOrWhiteSpace(expectedHost)
            || !string.Equals(expectedHost, actualHost, StringComparison.OrdinalIgnoreCase))
            return "expected_host_mismatch";
        return emailProviderConfirmed ? null : "email_provider_not_confirmed";
    }

    public static string? OwnerRefusal(IReadOnlyList<(Guid Id, string Email, bool Deleted)> matches,
        string normalizedEmail)
    {
        if (!EmailAddress.IsValid(normalizedEmail)) return "owner_email_invalid";
        if (matches.Count != 1) return "owner_account_not_unique_or_missing";
        if (matches[0].Id == Guid.Empty || matches[0].Deleted) return "owner_account_deleted_or_invalid";
        // The login query uses exact normalized equality; do not silently repair an identity.
        return matches[0].Email == normalizedEmail ? null : "owner_email_not_stored_normalized";
    }

    public static Activation Plan(string storeId, JsonObject? before, DateTime now,
        DateTime? expiresAt, Guid ownerId)
    {
        if (expiresAt < now) return new(false, null, ExpiryPast);
        var stored = before?.Deserialize<TenantPlan>();
        if (before is not null && (stored is null || stored.Id != storeId))
            return new(false, null, "plan_identity_mismatch");
        var needsExpiry = stored is null || stored.ExpiresAt < now;
        if (needsExpiry && TenantPlanPolicy.HoldsLiveSubscription(stored))
            return new(true, null, LiveSubscription);
        if (needsExpiry && expiresAt is null) return new(true, null, ExpiryRequired);

        if (stored is null)
        {
            var next = new TenantPlan
            {
                Id = storeId, PlanId = "manual", Status = PlatformPlanStatuses.Active,
                StartsAt = now, ExpiresAt = expiresAt!.Value, Price = 0m,
                SetBy = ownerId.ToString(), SetAt = now
            };
            return TenantPlanPolicy.IsValid(next)
                ? new(true, JsonSerializer.SerializeToNode(next)!.AsObject(), null)
                : new(true, null, "plan_period_or_fields_invalid");
        }

        var patch = new JsonObject();
        if (stored.Status != PlatformPlanStatuses.Active) patch["Status"] = PlatformPlanStatuses.Active;
        if (needsExpiry) patch["ExpiresAt"] = JsonValue.Create(expiresAt!.Value);
        var candidate = Merge(before!, patch).Deserialize<TenantPlan>()!;
        if (!TenantPlanPolicy.IsValid(candidate)) return new(needsExpiry, null, "plan_period_or_fields_invalid");
        if (patch.Count > 0)
        {
            patch["SetBy"] = ownerId.ToString();
            patch["SetAt"] = JsonValue.Create(now);
        }
        return new(needsExpiry, patch, null);
    }

    public static JsonObject StorePatch(JsonObject before, Guid ownerId)
    {
        var patch = new JsonObject();
        if (before["OwnerUserId"]?.GetValue<string>() != ownerId.ToString())
            patch["OwnerUserId"] = ownerId.ToString();
        if (before["AuthChannel"]?.GetValue<string>() != AuthChannels.Email)
            patch["AuthChannel"] = AuthChannels.Email;
        return patch;
    }

    public static JsonObject Merge(JsonObject before, JsonObject patch)
    {
        var result = before.DeepClone().AsObject();
        foreach (var field in patch) result[field.Key] = field.Value?.DeepClone();
        return result;
    }

    public static JsonObject Fields(JsonObject document, IEnumerable<string> fields)
    {
        var result = new JsonObject();
        foreach (var field in fields)
            if (document.TryGetPropertyValue(field, out var value)) result[field] = value?.DeepClone();
        return result;
    }

    public static bool AppliedFieldsMatch(JsonObject live, JsonObject applied)
        => JsonNode.DeepEquals(Fields(live, applied.Select(f => f.Key)), applied);
}
