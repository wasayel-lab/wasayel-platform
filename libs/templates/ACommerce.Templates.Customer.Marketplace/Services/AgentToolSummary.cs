using System.Text.Json;
using ACommerce.Kit.Roles;
using ACommerce.Modules.Capabilities;

namespace ACommerce.Templates.Customer.Marketplace.Services;

internal static class AgentToolSummary
{
    public static string Describe(string toolName, string inputJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(inputJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fallback(toolName);
            return toolName switch
            {
                "create_tenant" => CreateTenant(root),
                "set_categories" => SetCategories(root),
                "set_branding" => SetBranding(root),
                "set_regions" => SetRegions(root),
                "set_roles" => SetRoles(root),
                "define_role" => DefineRole(root),
                "set_attributes" => SetAttributes(root),
                "set_pwa" => SetPwa(root),
                "set_features" => SetFeatures(root),
                _ => Fallback(toolName)
            };
        }
        catch
        {
            return Fallback(toolName);
        }
    }

    private static string CreateTenant(JsonElement root)
    {
        var slug = Str(root, "slug");
        var name = Str(root, "name");
        var title = string.IsNullOrEmpty(name) ? slug : name;
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(slug)) parts.Add($"الرابط {slug}");
        var color = Str(root, "color");
        if (!string.IsNullOrEmpty(color)) parts.Add($"اللون {color}");
        var channel = Channel(Str(root, "channel"));
        if (!string.IsNullOrEmpty(channel)) parts.Add($"الدخول عبر {channel}");
        var cats = CategoryLabels(root);
        if (!string.IsNullOrEmpty(cats)) parts.Add($"الأقسام: {cats}");
        var body = parts.Count == 0 ? "" : ": " + string.Join("، ", parts);
        return string.IsNullOrEmpty(title)
            ? "إنشاء متجر جديد" + body + "."
            : $"إنشاء متجر «{Clip(title, 80)}»" + body + ".";
    }

    private static string SetCategories(JsonElement root)
    {
        var slug = Str(root, "slug");
        var cats = CategoryLabels(root);
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return string.IsNullOrEmpty(cats)
            ? $"تحديث أقسام {target}."
            : $"تحديث أقسام {target} إلى: {cats}.";
    }

    private static string SetBranding(JsonElement root)
    {
        var slug = Str(root, "slug");
        var parts = new List<string>();
        var name = Str(root, "name");
        if (!string.IsNullOrEmpty(name)) parts.Add($"الاسم «{Clip(name, 80)}»");
        var tagline = Str(root, "tagline");
        if (!string.IsNullOrEmpty(tagline)) parts.Add($"الشعار «{Clip(tagline, 120)}»");
        var city = Str(root, "city");
        if (!string.IsNullOrEmpty(city)) parts.Add($"المدينة «{Clip(city, 60)}»");
        var color = Str(root, "color");
        if (!string.IsNullOrEmpty(color)) parts.Add($"اللون {color}");
        var channel = Channel(Str(root, "channel"));
        if (!string.IsNullOrEmpty(channel)) parts.Add($"الدخول عبر {channel}");
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return parts.Count == 0
            ? $"تحديث هوية {target}."
            : $"تحديث هوية {target}: {string.Join("، ", parts)}.";
    }

    private static string SetRegions(JsonElement root)
    {
        var slug = Str(root, "slug");
        var cities = new List<string>();
        if (root.TryGetProperty("cities", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in arr.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) continue;
                var name = Str(c, "name").Trim();
                if (string.IsNullOrEmpty(name)) continue;
                var districts = 0;
                if (c.TryGetProperty("districts", out var d) && d.ValueKind == JsonValueKind.Array)
                    districts = d.GetArrayLength();
                cities.Add(districts > 0 ? $"{Clip(name, 40)} ({districts} أحياء)" : Clip(name, 40));
                if (cities.Count >= 6) break;
            }
        }
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return cities.Count == 0
            ? $"تحديث مدن وأحياء {target}."
            : $"تحديث مدن وأحياء {target}: {string.Join("، ", cities)}.";
    }

    private static string SetRoles(JsonElement root)
    {
        var slug = Str(root, "slug");
        var labels = new List<string>();
        if (root.TryGetProperty("roles", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in arr.EnumerateArray())
            {
                var rslug = r.ValueKind == JsonValueKind.String
                    ? (r.GetString() ?? "").Trim() : "";
                if (rslug.Length == 0) continue;
                var label = RoleCatalog.Find(rslug)?.Label;
                labels.Add(string.IsNullOrEmpty(label) ? rslug : label);
            }
        }
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        if (labels.Count == 0) return $"تحديث أدوار {target}.";
        var defaultRole = Str(root, "default_role");
        var suffix = "";
        if (!string.IsNullOrEmpty(defaultRole))
        {
            var label = RoleCatalog.Find(defaultRole)?.Label;
            suffix = $"، والدور الافتراضي: {(string.IsNullOrEmpty(label) ? defaultRole : label)}";
        }
        return $"تحديث أدوار {target} إلى: {string.Join("، ", labels.Distinct())}{suffix}.";
    }

    private static string DefineRole(JsonElement root)
    {
        var slug = Str(root, "slug");
        var label = "";
        if (root.TryGetProperty("definition", out var def) && def.ValueKind == JsonValueKind.Object
            && def.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.Object)
            label = Str(l, "ar");
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return string.IsNullOrEmpty(label)
            ? $"إضافة تعريف دور جديد إلى {target} لموافقة المشرف."
            : $"إضافة تعريف دور «{Clip(label, 60)}» إلى {target} لموافقة المشرف.";
    }

    private static string SetAttributes(JsonElement root)
    {
        var slug = Str(root, "slug");
        var names = new List<string>();
        if (root.TryGetProperty("definitions", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var def in arr.EnumerateArray())
            {
                if (def.ValueKind != JsonValueKind.Object) continue;
                var name = Str(def, "name").Trim();
                if (name.Length == 0) continue;
                names.Add(Clip(name, 40));
                if (names.Count >= 8) break;
            }
        }
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return names.Count == 0
            ? $"تحديث الخصائص الديناميكية في {target}."
            : $"تحديث الخصائص الديناميكية في {target}: {string.Join("، ", names)}.";
    }

    private static string SetPwa(JsonElement root)
    {
        var slug = Str(root, "slug");
        var role = Str(root, "role");
        var roleLabel = RoleCatalog.Find(role)?.Label;
        var roleText = string.IsNullOrEmpty(roleLabel)
            ? (string.IsNullOrEmpty(role) ? "الدور المحدد" : role)
            : roleLabel;
        var parts = new List<string>();
        if (root.TryGetProperty("pwa_name", out _))
        {
            var name = Str(root, "pwa_name");
            parts.Add(string.IsNullOrEmpty(name) ? "مسح اسم التطبيق" : $"الاسم «{Clip(name, 60)}»");
        }
        if (root.TryGetProperty("pwa_icon_url", out _))
        {
            var icon = Str(root, "pwa_icon_url");
            parts.Add(string.IsNullOrEmpty(icon) ? "مسح الأيقونة" : "تحديث الأيقونة");
        }
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return parts.Count == 0
            ? $"تحديث تطبيق PWA لدور {roleText} في {target}."
            : $"تحديث تطبيق PWA لدور {roleText} في {target}: {string.Join("، ", parts)}.";
    }

    private static string SetFeatures(JsonElement root)
    {
        var slug = Str(root, "slug");
        var items = new List<string>();
        if (root.TryGetProperty("features", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var key = Str(item, "key");
                if (string.IsNullOrEmpty(key)) continue;
                var feature = FeatureCatalog.Find(key);
                var featureLabel = FeatureLabel(feature, key);
                var providers = new List<string>();
                if (item.TryGetProperty("providers", out var ps) && ps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in ps.EnumerateArray())
                    {
                        var pslug = p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
                        if (pslug.Length == 0) continue;
                        var provider = FeatureCatalog.FindProvider(key, pslug);
                        providers.Add(provider is null ? pslug : FeatureLabel(provider.Label, pslug));
                    }
                }
                items.Add(providers.Count == 0
                    ? featureLabel
                    : $"{featureLabel} ({string.Join("، ", providers)})");
            }
        }
        var target = string.IsNullOrEmpty(slug) ? "المتجر" : $"المتجر «{Clip(slug, 60)}»";
        return items.Count == 0
            ? $"تحديث ميزات {target} ومزوديها."
            : $"اختيار ميزات {target} ومزوديها: {string.Join("؛ ", items)}.";
    }

    private static string FeatureLabel(FeatureDefinition? feature, string fallback)
    {
        if (feature is not null && feature.Label.TryGetValue("ar", out var ar) && !string.IsNullOrWhiteSpace(ar))
            return ar;
        return fallback;
    }

    private static string FeatureLabel(IReadOnlyDictionary<string, string?> labels, string fallback)
        => labels.TryGetValue("ar", out var ar) && !string.IsNullOrWhiteSpace(ar) ? ar : fallback;

    private static string CategoryLabels(JsonElement root)
    {
        var labels = new List<string>();
        if (!root.TryGetProperty("categories", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return "";
        foreach (var c in arr.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object) continue;
            var label = Str(c, "label").Trim();
            if (label.Length == 0) label = Str(c, "slug").Trim();
            if (label.Length == 0) continue;
            labels.Add(Clip(label, 50));
            if (labels.Count >= 10) break;
        }
        return string.Join("، ", labels);
    }

    private static string Channel(string channel) => channel.Trim().ToLowerInvariant() switch
    {
        "phone" => "الجوال",
        "nafath" => "نفاذ",
        "email" => "البريد الإلكتروني",
        "" => "",
        _ => "القناة المحددة"
    };

    private static string Fallback(string toolName) => toolName switch
    {
        "create_tenant" => "إنشاء متجر جديد.",
        "set_categories" => "تحديث أقسام المتجر.",
        "set_branding" => "تحديث هوية المتجر.",
        "set_regions" => "تحديث مدن وأحياء المتجر.",
        "set_roles" => "تحديث أدوار المتجر.",
        "define_role" => "إضافة تعريف دور جديد.",
        "set_attributes" => "تحديث الخصائص الديناميكية للمتجر.",
        "set_pwa" => "تحديث تطبيق PWA للمتجر.",
        "set_features" => "تحديث ميزات المتجر ومزوديها.",
        _ => "تنفيذ إجراء على المتجر."
    };

    private static string Str(JsonElement e, string key)
        => e.ValueKind == JsonValueKind.Object
           && e.TryGetProperty(key, out var v)
           && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static string Clip(string value, int max)
    {
        if (value.Length <= max) return value;
        return max <= 1 ? "…" : value[..(max - 1)] + "…";
    }
}
