using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public sealed class StudioGoogleStateStore
{
    public sealed record Entry(string Verifier, string Next, string RedirectUri, DateTime ExpiresUtc);

    private readonly ConcurrentDictionary<string, Entry> _states = new(StringComparer.Ordinal);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int MaxStates = 500;

    public string Put(string verifier, string next, string redirectUri)
    {
        Prune();
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        _states[state] = new Entry(verifier, next, redirectUri, DateTime.UtcNow.Add(Lifetime));
        return state;
    }

    public Entry? Peek(string? state)
    {
        if (string.IsNullOrWhiteSpace(state)) return null;
        if (!_states.TryGetValue(state, out var entry)) return null;
        return entry.ExpiresUtc > DateTime.UtcNow ? entry : null;
    }

    public Entry? Take(string? state)
    {
        if (string.IsNullOrWhiteSpace(state)) return null;
        if (!_states.TryRemove(state, out var entry)) return null;
        return entry.ExpiresUtc > DateTime.UtcNow ? entry : null;
    }

    public static string NewVerifier() => Base64Url(RandomNumberGenerator.GetBytes(48));

    public static string ChallengeFor(string verifier)
        => Base64Url(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));

    public static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var pair in _states)
            if (pair.Value.ExpiresUtc <= now) _states.TryRemove(pair.Key, out _);
        if (_states.Count < MaxStates) return;
        foreach (var pair in _states.OrderBy(p => p.Value.ExpiresUtc).ToList())
        {
            if (_states.Count < MaxStates) break;
            _states.TryRemove(pair.Key, out _);
        }
    }
}
