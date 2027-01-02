using ACommerce.Templates.App.Hybrid.Core;

namespace ACommerce.Templates.App.Hybrid.Services;

public sealed class HybridLauncher
{
    public async Task<bool> OpenAsync(string? url)
    {
        var safe = SafeUrl(url);
        if (safe is null) return false;
        try
        {
            await Launcher.Default.OpenAsync(safe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Uri? SafeUrl(string? url)
    {
        var value = url?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return null;
        return uri.Scheme is "https" or "http" ? uri : null;
    }
}
