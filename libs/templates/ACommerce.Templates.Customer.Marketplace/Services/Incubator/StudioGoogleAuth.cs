using System.Text.Json;
using ACommerce.Kit.Auth;
using ACommerce.Platform.Shared.Metering;
using Marten;
using Microsoft.AspNetCore.Http;

namespace ACommerce.Templates.Customer.Marketplace.Services.Incubator;

public sealed class StudioGoogleAuth
{
    public const string ErrorUnavailable = "google_unavailable";
    public const string ErrorFailed = "google_failed";
    public const string ErrorState = "google_state";
    public const string ErrorEmail = "google_email";
    public const string ErrorUnverified = "google_email_unverified";

    private const string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";
    private const string UserInfoUrl = "https://openidconnect.googleapis.com/v1/userinfo";
    private const string TokenInfoUrl = "https://oauth2.googleapis.com/tokeninfo";
    private static readonly ProviderHelper Helper = new(ProviderNames.Google, ProviderHelperReasons.OauthToken);

    private readonly StudioGoogleConfig _config;
    private readonly StudioGoogleStateStore _states;
    private readonly ProviderHttp<StudioGoogleAuth> _http;
    private readonly IDocumentStore _store;

    public StudioGoogleAuth(
        StudioGoogleConfig config,
        StudioGoogleStateStore states,
        ProviderHttp<StudioGoogleAuth> http,
        IDocumentStore store)
    {
        _config = config;
        _states = states;
        _http = http;
        _store = store;
    }

    public bool IsConfigured => _config.IsConfigured;
    public bool IsMobileConfigured => _config.ClientId.Length > 0;
    public string ClientId => _config.ClientId;

    public string? Start(string? next, HttpRequest request)
    {
        if (!_config.IsConfigured) return null;
        var redirectUri = _config.RedirectFor(request);
        var safeNext = LocalRedirect.Resolve(next, "");
        var verifier = StudioGoogleStateStore.NewVerifier();
        var state = _states.Put(verifier, safeNext, redirectUri);
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = _config.ClientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["state"] = state,
            ["code_challenge"] = StudioGoogleStateStore.ChallengeFor(verifier),
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        return AuthorizeUrl + "?" + string.Join("&", query.Select(p =>
            $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value ?? "")}"));
    }

    public async Task<StudioGoogleResult> CompleteAsync(
        HttpRequest request, HttpResponse response, string? state, string? code, CancellationToken ct)
    {
        if (!_config.IsConfigured) return StudioGoogleResult.Fail(ErrorUnavailable);
        var entry = _states.Take(state);
        if (entry is null) return StudioGoogleResult.Fail(ErrorState);
        if (string.IsNullOrWhiteSpace(code)) return StudioGoogleResult.Fail(ErrorFailed);

        var accessToken = await ExchangeAsync(entry, code, ct);
        if (accessToken is null) return StudioGoogleResult.Fail(ErrorFailed);

        var profile = await ReadProfileAsync(accessToken, ct);
        if (profile is null) return StudioGoogleResult.Fail(ErrorFailed);
        if (!profile.Verified) return StudioGoogleResult.Fail(ErrorUnverified);

        var email = EmailAddress.Normalize(profile.Email);
        if (email.Length == 0) return StudioGoogleResult.Fail(ErrorEmail);
        if (!EmailAddress.IsValid(email)) return StudioGoogleResult.Fail(ErrorEmail);

        await using var session = _store.LightweightSession(StudioAuth.Tenant);
        var existing = (await session.Query<StudioUser>().Where(u => u.Email == email).ToListAsync(ct))
            .FirstOrDefault();
        var user = existing ?? new StudioUser { Id = Guid.NewGuid(), Email = email };
        if (existing is null) StudioTrialPolicy.StartTrial(user, DateTime.UtcNow);
        if (!string.IsNullOrWhiteSpace(profile.Name) && (existing is null || user.FullName == "صاحِب المَشروع"))
            user.FullName = profile.Name!.Trim();
        user.LastLoginAt = DateTime.UtcNow;
        session.Store(user);
        await session.SaveChangesAsync(ct);

        StudioAuth.WriteCookie(response, user);
        return StudioGoogleResult.Success(user.Id, entry.Next);
    }

    public async Task<StudioGoogleIdentity?> VerifyIdTokenAsync(string idToken, CancellationToken ct)
    {
        if (!IsMobileConfigured || string.IsNullOrWhiteSpace(idToken)) return null;
        var url = TokenInfoUrl + "?id_token=" + Uri.EscapeDataString(idToken.Trim());
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        try
        {
            using var response = await _http.SendHelperAsync(Helper, request, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            var aud = root.TryGetProperty("aud", out var a) && a.ValueKind == JsonValueKind.String
                ? a.GetString() ?? ""
                : "";
            if (!string.Equals(aud, _config.ClientId, StringComparison.Ordinal)) return null;
            var iss = root.TryGetProperty("iss", out var i) && i.ValueKind == JsonValueKind.String
                ? i.GetString() ?? ""
                : "";
            if (iss != "accounts.google.com" && iss != "https://accounts.google.com") return null;
            var exp = root.TryGetProperty("exp", out var expEl) && expEl.ValueKind == JsonValueKind.String
                ? long.TryParse(expEl.GetString(), out var parsed) ? parsed : 0
                : expEl.ValueKind == JsonValueKind.Number && expEl.TryGetInt64(out var expNum) ? expNum : 0;
            if (exp <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
            var email = root.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String
                ? e.GetString() ?? ""
                : "";
            var verified = root.TryGetProperty("email_verified", out var v) && v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.String => string.Equals(v.GetString(), "true", StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString() ?? ""
                : "";
            if (name.Length > 80) name = name[..80];
            var picture = root.TryGetProperty("picture", out var p) && p.ValueKind == JsonValueKind.String
                ? p.GetString() ?? ""
                : "";
            if (picture.Length > 500) picture = picture[..500];
            var subject = root.TryGetProperty("sub", out var subEl) && subEl.ValueKind == JsonValueKind.String
                ? subEl.GetString() ?? ""
                : "";
            if (email.Length == 0) return null;
            return new StudioGoogleIdentity(email, verified, name, picture, subject);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<string?> ExchangeAsync(StudioGoogleStateStore.Entry entry, string code, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = _config.ClientId,
                ["client_secret"] = _config.ClientSecret,
                ["redirect_uri"] = entry.RedirectUri,
                ["grant_type"] = "authorization_code",
                ["code_verifier"] = entry.Verifier,
            }),
        };
        try
        {
            using var response = await _http.SendHelperAsync(Helper, request, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return json.RootElement.TryGetProperty("access_token", out var token)
                ? token.GetString()
                : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<GoogleProfile?> ReadProfileAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UserInfoUrl);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            using var response = await _http.SendHelperAsync(Helper, request, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            var email = root.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String
                ? e.GetString() ?? ""
                : "";
            var verified = root.TryGetProperty("email_verified", out var v) && v.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.String => string.Equals(v.GetString(), "true", StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString() ?? ""
                : "";
            if (name.Length > 80) name = name[..80];
            return new GoogleProfile(email, verified, name);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private sealed record GoogleProfile(string Email, bool Verified, string Name);
}

public sealed record StudioGoogleIdentity(string Email, bool Verified, string Name, string Picture, string Subject);

public sealed record StudioGoogleResult(bool Ok, Guid? UserId, string? Next, string? Error)
{
    public static StudioGoogleResult Success(Guid userId, string next) => new(true, userId, next, null);
    public static StudioGoogleResult Fail(string error) => new(false, null, null, error);
}
