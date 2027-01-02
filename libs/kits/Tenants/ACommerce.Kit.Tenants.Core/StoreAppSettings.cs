namespace ACommerce.Kit.Tenants;

/// <summary>
/// تَخَصيصُ تَطبيقِ الجَوّالِ المُرَكَّبِ لِمَتجَرٍ واحِد. يُخَزَّنُ داخِلَ
/// <see cref="Tenant"/> كَحُقولٍ فَارِغَةِ القِيَمِ حَتّى يَبقى الافتِراضيّ
/// مَصدراً واحِداً، ويُبنى مِنه <c>HybridAppConfig</c> عِندَ الطَلَب.
/// </summary>
public sealed class StoreAppSettings
{
    public string? AppName { get; set; }
    public bool? ExploreEnabled { get; set; }
    public bool? AgentEnabled { get; set; }
    public bool? NotificationsEnabled { get; set; }
    public bool? ComplaintsEnabled { get; set; }
    public bool? SettingsEnabled { get; set; }
    public string? HomeLayout { get; set; }
    public string? HeroHeadline { get; set; }
    public string? HeroSubheadline { get; set; }
    public string? PrimaryCta { get; set; }
    public string? SecondaryCta { get; set; }
    public string? AgentTitle { get; set; }
    public string? AgentSubtitle { get; set; }
    public string? AgentWelcome { get; set; }
    public string? AgentPlaceholder { get; set; }
    public string? AgentEndpoint { get; set; }
    public string? SupportUrl { get; set; }
}
