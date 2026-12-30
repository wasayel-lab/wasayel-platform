using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ACommerce.Platform.Shared.Metering;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed record GooglePlayPurchaseResult(
    bool Ok,
    string? Error,
    string? ProductId = null,
    string? Tier = null,
    DateTime? ExpiresAtUtc = null,
    string? ObfuscatedAccountId = null,
    bool NeedsAcknowledge = false);

public sealed class GooglePlayBillingClient
{
    private static readonly ProviderHelper TokenHelper = new(ProviderNames.Google, ProviderHelperReasons.OauthToken);
    private static readonly ProviderHelper StatusHelper = new(ProviderNames.Google, ProviderHelperReasons.StatusPoll);

    private readonly GooglePlayBillingOptions _options;
    private readonly ProviderHttp<GooglePlayBillingClient> _http;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string _accessToken = "";
    private DateTime _accessTokenExpiresAtUtc = DateTime.MinValue;

    public GooglePlayBillingClient(
        GooglePlayBillingOptions options,
        ProviderHttp<GooglePlayBillingClient> http)
    {
        _options = options;
        _http = http;
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<GooglePlayPurchaseResult> VerifyAsync(
        string purchaseToken, string? expectedProductId, string expectedObfuscatedAccountId,
        CancellationToken ct = default)
    {
        if (!_options.IsConfigured || string.IsNullOrWhiteSpace(_options.PackageName))
            return Fail("google_play_not_configured");
        if (string.IsNullOrWhiteSpace(purchaseToken) || purchaseToken.Length > 4096)
            return Fail("invalid_request");

        var accessToken = await AccessTokenAsync(ct);
        if (accessToken is null) return Fail("google_unavailable");

        var url = $"{_options.ApiBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(_options.PackageName)}" +
                  $"/purchases/subscriptionsv2/tokens/{Uri.EscapeDataString(purchaseToken)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            using var response = await _http.SendHelperAsync(StatusHelper, request, ct);
            if ((int)response.StatusCode == 404) return Fail("purchase_not_found");
            if (!response.IsSuccessStatusCode) return Fail("google_unavailable");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return ParseSubscription(json.RootElement, expectedProductId, expectedObfuscatedAccountId);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return Fail("google_unavailable");
        }
    }

    public async Task<bool> AcknowledgeAsync(
        string productId, string purchaseToken, CancellationToken ct = default)
    {
        if (!_options.IsConfigured || string.IsNullOrWhiteSpace(productId) || string.IsNullOrWhiteSpace(purchaseToken))
            return false;
        var accessToken = await AccessTokenAsync(ct);
        if (accessToken is null) return false;
        var url = $"{_options.ApiBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(_options.PackageName)}" +
                  $"/purchases/subscriptions/{Uri.EscapeDataString(productId)}" +
                  $"/tokens/{Uri.EscapeDataString(purchaseToken)}:acknowledge";
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            using var response = await _http.SendHelperAsync(StatusHelper, request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private GooglePlayPurchaseResult ParseSubscription(
        JsonElement root, string? expectedProductId, string expectedAccountId)
    {
        var state = root.TryGetProperty("subscriptionState", out var st) && st.ValueKind == JsonValueKind.String
            ? st.GetString() ?? ""
            : "";
        var now = DateTime.UtcNow;
        var activeState = state switch
        {
            "SUBSCRIPTION_STATE_ACTIVE" => true,
            "SUBSCRIPTION_STATE_IN_GRACE_PERIOD" => true,
            "SUBSCRIPTION_STATE_CANCELED" => true,
            _ => false,
        };
        if (!activeState) return Fail("purchase_inactive");

        var accountId = "";
        if (root.TryGetProperty("externalAccountIdentifiers", out var ext) &&
            ext.ValueKind == JsonValueKind.Object &&
            ext.TryGetProperty("obfuscatedExternalAccountId", out var obf) &&
            obf.ValueKind == JsonValueKind.String)
            accountId = obf.GetString() ?? "";
        if (accountId.Length == 0 || !string.Equals(accountId, expectedAccountId, StringComparison.Ordinal))
            return Fail("account_mismatch");

        string? bestProduct = null;
        string? bestTier = null;
        DateTime? bestExpiry = null;
        if (root.TryGetProperty("lineItems", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var productId = item.TryGetProperty("productId", out var pid) && pid.ValueKind == JsonValueKind.String
                    ? pid.GetString() ?? ""
                    : "";
                var tier = _options.TierForProduct(productId);
                if (tier is null) continue;
                if (!string.IsNullOrWhiteSpace(expectedProductId) &&
                    !string.Equals(productId, expectedProductId, StringComparison.Ordinal))
                    continue;
                var expiryText = item.TryGetProperty("expiryTime", out var exp) && exp.ValueKind == JsonValueKind.String
                    ? exp.GetString() ?? ""
                    : "";
                if (!DateTimeOffset.TryParse(expiryText, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var expiry))
                    continue;
                if (expiry.UtcDateTime <= now) continue;
                if (bestExpiry is null || expiry.UtcDateTime > bestExpiry ||
                    (expiry.UtcDateTime == bestExpiry && _options.Rank(tier) > _options.Rank(bestTier)))
                {
                    bestProduct = productId;
                    bestTier = tier;
                    bestExpiry = expiry.UtcDateTime;
                }
            }
        }
        if (bestProduct is null || bestTier is null || bestExpiry is null)
            return Fail("purchase_expired_or_unknown");

        var ackState = root.TryGetProperty("acknowledgementState", out var ack) &&
                       ack.ValueKind == JsonValueKind.String
            ? ack.GetString() ?? ""
            : "";
        var needsAck = !string.Equals(ackState, "ACKNOWLEDGEMENT_STATE_ACKNOWLEDGED", StringComparison.Ordinal);
        return new GooglePlayPurchaseResult(
            true, null, bestProduct, bestTier, bestExpiry, accountId, needsAck);
    }

    private async Task<string?> AccessTokenAsync(CancellationToken ct)
    {
        if (_accessToken.Length > 0 && DateTime.UtcNow < _accessTokenExpiresAtUtc)
            return _accessToken;
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_accessToken.Length > 0 && DateTime.UtcNow < _accessTokenExpiresAtUtc)
                return _accessToken;
            var account = LoadServiceAccount();
            if (account is null) return null;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var tokenUrl = string.IsNullOrWhiteSpace(account.TokenUri) ? _options.TokenUrl : account.TokenUri;
            var header = B64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
            var payloadJson = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["iss"] = account.ClientEmail,
                ["scope"] = "https://www.googleapis.com/auth/androidpublisher",
                ["aud"] = tokenUrl,
                ["iat"] = now,
                ["exp"] = now + 3600,
            });
            var payload = B64Url(Encoding.UTF8.GetBytes(payloadJson));
            var unsigned = header + "." + payload;
            using var rsa = RSA.Create();
            rsa.ImportFromPem(account.PrivateKey);
            var signature = rsa.SignData(
                Encoding.UTF8.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var assertion = unsigned + "." + B64Url(signature);
            using var request = new HttpRequestMessage(HttpMethod.Post, tokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = assertion,
                }),
            };
            using var response = await _http.SendHelperAsync(TokenHelper, request, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var token = json.RootElement.TryGetProperty("access_token", out var t) &&
                        t.ValueKind == JsonValueKind.String
                ? t.GetString() ?? ""
                : "";
            if (token.Length == 0) return null;
            var expiresIn = json.RootElement.TryGetProperty("expires_in", out var e) &&
                            e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var seconds)
                ? seconds
                : 3600;
            _accessToken = token;
            _accessTokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(30, expiresIn - 60));
            return _accessToken;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private ServiceAccount? LoadServiceAccount()
    {
        try
        {
            var raw = _options.ServiceAccountJson;
            if (string.IsNullOrWhiteSpace(raw) && !string.IsNullOrWhiteSpace(_options.ServiceAccountJsonPath))
                raw = File.ReadAllText(_options.ServiceAccountJsonPath);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            var email = root.TryGetProperty("client_email", out var ce) && ce.ValueKind == JsonValueKind.String
                ? ce.GetString() ?? ""
                : "";
            var key = root.TryGetProperty("private_key", out var pk) && pk.ValueKind == JsonValueKind.String
                ? pk.GetString() ?? ""
                : "";
            var tokenUri = root.TryGetProperty("token_uri", out var tu) && tu.ValueKind == JsonValueKind.String
                ? tu.GetString() ?? ""
                : "";
            if (email.Length == 0 || key.Length == 0) return null;
            return new ServiceAccount(email, key, tokenUri);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string B64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static GooglePlayPurchaseResult Fail(string error) => new(false, error);

    private sealed record ServiceAccount(string ClientEmail, string PrivateKey, string TokenUri);
}
