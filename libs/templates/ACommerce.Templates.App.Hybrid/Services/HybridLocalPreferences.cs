namespace ACommerce.Templates.App.Hybrid.Services;

public sealed class HybridLocalPreferences
{
    private const string NotificationsKey = "hybrid.notifications.enabled";

    public bool NotificationsEnabled(bool configDefault)
        => Preferences.Default.ContainsKey(NotificationsKey)
            ? Preferences.Default.Get(NotificationsKey, configDefault)
            : configDefault;

    public void SetNotificationsEnabled(bool enabled)
        => Preferences.Default.Set(NotificationsKey, enabled);
}
