using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public sealed record StudioDesignBrief(
    string Prompt,
    string StoreName = "",
    string Kind = "",
    string City = "",
    string Color = "",
    string Tagline = "",
    string Audience = "",
    string Goal = "");

public sealed class StudioDesignDraftStore
{
    private sealed record Entry(StudioDesignBrief Brief, DateTime ExpiresUtc);
    private readonly ConcurrentDictionary<string, Entry> _drafts = new(StringComparer.Ordinal);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);
    private const int MaxDrafts = 500;

    public string Put(string prompt) => Put(new StudioDesignBrief(prompt));

    public string Put(StudioDesignBrief brief)
    {
        Prune();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var normalized = new StudioDesignBrief(
            Cut(brief.Prompt, AgentBudgetCatalog.Spark.UserMessageChars),
            Cut(brief.StoreName, 60),
            Cut(brief.Kind, 30),
            Cut(brief.City, 40),
            NormalizeColor(brief.Color),
            Cut(brief.Tagline, 140),
            Cut(brief.Audience, 120),
            Cut(brief.Goal, 160));
        _drafts[token] = new Entry(normalized, DateTime.UtcNow.Add(Lifetime));
        return token;
    }

    public string? TryTake(string? token) => TryTakeBrief(token)?.Prompt;

    public StudioDesignBrief? TryTakeBrief(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        if (!_drafts.TryRemove(token, out var entry)) return null;
        return entry.ExpiresUtc > DateTime.UtcNow ? entry.Brief : null;
    }

    public StudioDesignBrief? TryPeekBrief(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        if (!_drafts.TryGetValue(token, out var entry)) return null;
        return entry.ExpiresUtc > DateTime.UtcNow ? entry.Brief : null;
    }

    private static string Cut(string? value, int max)
    {
        var trimmed = (value ?? "").Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    private static string NormalizeColor(string? value)
    {
        var color = (value ?? "").Trim();
        if (color.Length == 4 && color[0] == '#') color = $"#{color[1]}{color[1]}{color[2]}{color[2]}{color[3]}{color[3]}";
        if (color.Length != 7 || color[0] != '#') return "";
        foreach (var ch in color.AsSpan(1))
            if (!Uri.IsHexDigit(ch)) return "";
        return color.ToLowerInvariant();
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var pair in _drafts)
            if (pair.Value.ExpiresUtc <= now) _drafts.TryRemove(pair.Key, out _);
        if (_drafts.Count < MaxDrafts) return;
        foreach (var pair in _drafts.OrderBy(p => p.Value.ExpiresUtc).ToList())
        {
            if (_drafts.Count < MaxDrafts) break;
            _drafts.TryRemove(pair.Key, out _);
        }
    }
}
