namespace ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;

/// <summary>
/// <para><b>حدّ التغطية الجغرافية الإنتاجية.</b> يرفض الكتالوجات الهزيلة
/// (مدينتان وحيّان، أو مدينة بلا أحياء) بينما يقبل النطاق المحدد
/// الصريح إذا كان كافياً: مدينة واحدة بأربعة أحياء، أو مدينتان بثمانية
/// أحياء موزعة، أو ثلاث مدن فأكثر بحيّين على الأقل لكل مدينة.</para>
/// </summary>
public static class RegionsCoverage
{
    public const int MinSingleCityDistricts = 4;
    public const int MinTwoCityDistricts = 8;
    public const int MinDistrictsPerCity = 2;

    public static bool IsProductionReady(IReadOnlyList<ParsedCity> cities)
    {
        var byCity = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var city in cities)
        {
            var name = city.Name?.Trim() ?? "";
            if (name.Length == 0) continue;
            if (!byCity.TryGetValue(name, out var districts))
            {
                districts = new HashSet<string>(StringComparer.Ordinal);
                byCity[name] = districts;
            }
            foreach (var d in city.Districts)
            {
                var district = d?.Trim() ?? "";
                if (district.Length > 0) districts.Add(district);
            }
        }

        var cityCount = byCity.Count;
        if (cityCount == 0) return false;

        var totalDistricts = byCity.Values.Sum(d => d.Count);
        var withDistricts = byCity.Values.Count(d => d.Count > 0);

        if (cityCount == 1) return totalDistricts >= MinSingleCityDistricts;
        if (cityCount == 2)
            return withDistricts == cityCount && totalDistricts >= MinTwoCityDistricts;

        return withDistricts == cityCount
               && byCity.Values.All(d => d.Count >= MinDistrictsPerCity)
               && totalDistricts >= cityCount * MinDistrictsPerCity;
    }
}
