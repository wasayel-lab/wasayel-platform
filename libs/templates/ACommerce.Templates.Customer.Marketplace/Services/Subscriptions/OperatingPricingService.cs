using System.Globalization;
using ACommerce.Kit.Subscriptions;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using Marten;

namespace ACommerce.Templates.Customer.Marketplace.Services.Subscriptions;

public sealed record UsageCostLine(
    string Day, string App, string Unit, string Side, long Quantity,
    Guid? RateId, decimal? UnitPrice, decimal? Amount, bool Excluded);

public sealed record UsageCostReading(IReadOnlyList<UsageCostLine> Lines)
{
    public decimal Operations => Lines.Where(l => l.Side == MeterSides.Operation).Sum(l => l.Amount ?? 0);
    public decimal Technology => Lines.Where(l => l.Side == MeterSides.Technology).Sum(l => l.Amount ?? 0);
    public int UnpricedRows => Lines.Count(l => !l.Excluded && l.Amount is null);
    public int ExcludedRows => Lines.Count(l => l.Excluded);
}

public sealed class OperatingPricingService(IDocumentStore store)
{
    public static DateOnly Today(DateTime utcNow) => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeFromUtc(utcNow, TimeZoneInfo.FindSystemTimeZoneById(MeterSql.DayZone)));

    public async Task<IReadOnlyList<OperatingRate>> RatesAsync(CancellationToken ct = default)
    {
        await using var s = store.QuerySession();
        var settings = await s.LoadAsync<PlatformSettings>(PlatformSettings.SingletonId, ct);
        return settings?.OperatingRates ?? [];
    }

    public async Task<string?> PublishAsync(
        string unit, string price, string effectiveFrom, Guid actor, DateTime utcNow,
        CancellationToken ct = default)
    {
        decimal? value = decimal.TryParse(price, NumberStyles.Float,
            CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        await using var s = store.LightweightSession();
        var settings = await s.LoadAsync<PlatformSettings>(PlatformSettings.SingletonId, ct)
            ?? new PlatformSettings();
        var error = OperatingRatePolicy.Validate(MeterUnitCatalog.Default.Find(unit) is not null,
            unit, value, effectiveFrom, Today(utcNow), settings.OperatingRates);
        if (error is not null) return error;
        var rate = new OperatingRate(Guid.NewGuid(), unit, value!.Value, effectiveFrom, utcNow, actor);
        settings.OperatingRates.Add(rate);
        settings.UpdatedAt = utcNow;
        settings.UpdatedBy = actor.ToString();
        s.Store(settings);
        try
        {
            await s.SaveChangesAsync(ct);
        }
        catch (JasperFx.ConcurrencyException)
        {
            return "conflict";
        }
        return null;
    }

    public static UsageCostReading Calculate(MeterReading reading, IReadOnlyList<OperatingRate> history)
    {
        var lines = reading.Rows.Select(row =>
        {
            var unit = MeterUnitCatalog.Default.Find(row.Unit);
            var excluded = row.Role is MeterSentinels.Seed or MeterSentinels.Unresolved
                || !Guid.TryParse(row.Entrepreneur, out var owner) || owner == Guid.Empty;
            var rate = excluded ? null : OperatingRatePolicy.At(history, row.Unit, row.Day);
            return new UsageCostLine(row.Day, row.App, row.Unit, unit?.Side ?? MeterSides.Operation,
                row.Quantity, rate?.Id, rate?.UnitPrice,
                rate is null ? null : row.Quantity * rate.UnitPrice, excluded);
        }).ToList();
        return new UsageCostReading(lines);
    }
}
