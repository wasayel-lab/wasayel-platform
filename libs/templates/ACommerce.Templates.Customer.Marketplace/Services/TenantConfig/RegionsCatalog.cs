using System.Reflection;
using System.Text.Json;
using ACommerce.Platform.Shared;

namespace ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;

/// <summary>
/// <para><b>الكتالوج السعودي الكامل للمدن والأحياء — مورد مضمّن في
/// القالب.</b> كل متجر جديد يُزرَع له هذا الكتالوج افتراضياً ما لم
/// تحدد المطالبة نطاقاً مختلفاً، فلا يبدأ متجر إنتاجي بمدينتين وحيّين.</para>
/// </summary>
public static class RegionsCatalog
{
    private const string ResourceName =
        "ACommerce.Templates.Customer.Marketplace.Data.saudi-regions.json";

    private static readonly Lazy<IReadOnlyList<ParsedCity>> Cached = new(Load);

    public static IReadOnlyList<ParsedCity> Cities => Cached.Value;

    public static List<ImportedRecord> Records(DateTime now)
        => RegionsSaveService.ToRecords(Cities, now);

    private static IReadOnlyList<ParsedCity> Load()
    {
        try
        {
            using var stream = typeof(RegionsCatalog).Assembly.GetManifestResourceStream(ResourceName);
            if (stream is null) return Array.Empty<ParsedCity>();
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("cities", out var cities) ||
                cities.ValueKind != JsonValueKind.Array)
                return Array.Empty<ParsedCity>();

            var result = new List<ParsedCity>();
            foreach (var item in cities.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString()?.Trim() ?? "" : "";
                if (name.Length == 0) continue;
                var districts = new List<string>();
                if (item.TryGetProperty("districts", out var ds) && ds.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in ds.EnumerateArray())
                    {
                        var district = d.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(district)) districts.Add(district);
                    }
                }
                result.Add(new ParsedCity(name, districts));
            }
            return result;
        }
        catch (JsonException)
        {
            return Array.Empty<ParsedCity>();
        }
    }
}
