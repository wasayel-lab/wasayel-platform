using System.Globalization;

namespace ACommerce.Kit.Subscriptions;

public sealed record OperatingRate(
    Guid Id, string Unit, decimal UnitPrice, string EffectiveFrom,
    DateTime PublishedAtUtc, Guid PublishedBy);

public static class OperatingRatePolicy
{
    // A quantity is a bigint; even its maximum must fit when multiplied by a rate.
    public static readonly decimal MaxUnitPrice = decimal.Floor(decimal.MaxValue / long.MaxValue);

    public static string? Validate(
        bool knownUnit, string unit, decimal? price, string effectiveFrom,
        DateOnly today, IReadOnlyList<OperatingRate> history)
    {
        if (!knownUnit) return "unit_unknown";
        if (price is null or < 0 || price > MaxUnitPrice) return "price_invalid";
        if (!DateOnly.TryParseExact(effectiveFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day)) return "date_invalid";
        if (day < today) return "date_past";
        if (history.Any(r => r.Unit == unit && r.EffectiveFrom == effectiveFrom))
            return "date_published";
        return null;
    }

    public static OperatingRate? At(IReadOnlyList<OperatingRate> history, string unit, string day)
        => history.Where(r => r.Unit == unit && string.CompareOrdinal(r.EffectiveFrom, day) <= 0)
            .OrderByDescending(r => r.EffectiveFrom, StringComparer.Ordinal).FirstOrDefault();
}
