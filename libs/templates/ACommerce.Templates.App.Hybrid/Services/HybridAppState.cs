using System.Text.Json;
using ACommerce.Templates.App.Hybrid.Core;

namespace ACommerce.Templates.App.Hybrid.Services;

public sealed class HybridAppState
{
    private readonly object _gate = new();

    public HybridAppConfig Config { get; private set; } = HybridAppConfigNormalizer.Normalize(HybridAppConfigDefaults.Platform());
    public HybridBuildOptions Build { get; private set; } = new();
    public bool Loaded { get; private set; }
    public bool LoadedFromServer { get; private set; }
    public bool UsedFallback { get; private set; }
    public event Action? Changed;

    public async Task LoadAsync()
    {
        if (Loaded) return;

        Build = await ReadBuildOptionsAsync();
        var fallbackMode = HybridAppModes.Normalize(Build.Mode);
        var fallback = Build.Fallback ?? HybridAppConfigDefaults.ForMode(fallbackMode);
        Config = HybridAppConfigNormalizer.Normalize(fallback);
        LoadedFromServer = false;
        UsedFallback = true;

        var url = Build.ResolveConfigUrl();
        if (!string.IsNullOrEmpty(url))
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(7) };
                using var response = await http.GetAsync(url);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync();
                    var remote = HybridAppConfigJson.Deserialize(body, Config);
                    Config = HybridAppConfigNormalizer.Normalize(remote);
                    LoadedFromServer = true;
                    UsedFallback = false;
                }
            }
            catch (Exception)
            {
                // Keep the embedded config; the UI never surfaces raw transport errors.
            }
        }

        Loaded = true;
        Changed?.Invoke();
    }

    public async Task ReloadAsync()
    {
        Loaded = false;
        LoadedFromServer = false;
        await LoadAsync();
    }

    private static async Task<HybridBuildOptions> ReadBuildOptionsAsync()
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync("app.config.json");
            using var reader = new StreamReader(stream);
            var json = await reader.ReadToEndAsync();
            var options = JsonSerializer.Deserialize<HybridBuildOptions>(json, HybridAppConfigJson.Options);
            return options ?? new HybridBuildOptions();
        }
        catch (Exception)
        {
            return new HybridBuildOptions();
        }
    }
}
