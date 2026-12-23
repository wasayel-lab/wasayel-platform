using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

/// <summary>يَحفَظُ نَصَّ الزائِرِ مِن صَفحَةِ الهُبوطِ مَرَّةً واحِدَةً حَتّى يَصِلَ بِه إلى وَكيلِ التَّصميمِ بَعدَ الدُخولِ وَالقَبول.</summary>
public sealed class StudioDesignDraftStore
{
    private sealed record Entry(string Prompt, DateTime ExpiresUtc);

    private readonly ConcurrentDictionary<string, Entry> _drafts = new(StringComparer.Ordinal);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(20);
    private const int MaxDrafts = 500;

    public string Put(string prompt)
    {
        Prune();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _drafts[token] = new Entry(prompt, DateTime.UtcNow.Add(Lifetime));
        return token;
    }

    public string? TryTake(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        if (!_drafts.TryRemove(token, out var entry)) return null;
        return entry.ExpiresUtc > DateTime.UtcNow ? entry.Prompt : null;
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var pair in _drafts)
            if (pair.Value.ExpiresUtc <= now) _drafts.TryRemove(pair.Key, out _);
        if (_drafts.Count < MaxDrafts) return;
        foreach (var pair in _drafts.OrderBy(p => p.Value.ExpiresUtc).Take(_drafts.Count - MaxDrafts + 1))
            _drafts.TryRemove(pair.Key, out _);
    }
}
