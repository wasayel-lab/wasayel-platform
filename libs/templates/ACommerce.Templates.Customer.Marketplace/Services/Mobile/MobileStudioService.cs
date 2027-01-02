using System.Security.Cryptography;
using System.Text;
using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Server;
using ACommerce.Templates.Customer.Marketplace.Api;
using ACommerce.Templates.Customer.Marketplace.Services.Audit;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using ACommerce.Templates.Customer.Marketplace.Services.Queries;
using ACommerce.Templates.Customer.Marketplace.Services.TenantConfig;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace ACommerce.Templates.Customer.Marketplace.Services.Mobile;

public sealed class MobileStudioService
{
    private static readonly SemaphoreSlim PlayGate = new(1, 1);

    private readonly IDocumentStore _store;
    private readonly AgentService _agent;
    private readonly AgentToolExecutor _executor;
    private readonly StudioAgentSwitch _switch;
    private readonly StudioQueries _studio;
    private readonly TenantDirectory _tenants;
    private readonly MobileStudioQueries _mobile;
    private readonly AuditWriter _audit;
    private readonly GooglePlayBillingClient _play;
    private readonly GooglePlayBillingOptions _playOptions;
    private readonly StudioGoogleAuth _google;
    private readonly PlayReviewOptions _review;
    private readonly IServiceProvider _services;

    public MobileStudioService(
        IDocumentStore store,
        AgentService agent,
        AgentToolExecutor executor,
        StudioAgentSwitch agentSwitch,
        StudioQueries studio,
        TenantDirectory tenants,
        MobileStudioQueries mobile,
        AuditWriter audit,
        GooglePlayBillingClient play,
        GooglePlayBillingOptions playOptions,
        StudioGoogleAuth google,
        PlayReviewOptions review,
        IServiceProvider services)
    {
        _store = store;
        _agent = agent;
        _executor = executor;
        _switch = agentSwitch;
        _studio = studio;
        _tenants = tenants;
        _mobile = mobile;
        _audit = audit;
        _play = play;
        _playOptions = playOptions;
        _google = google;
        _review = review;
        _services = services;
    }

    public async Task<ApiOutcome> SendCodeAsync(MobileSendCodeRequest? body, CancellationToken ct)
    {
        if (body is null) return Invalid("body_required");
        var phoneChannel = _services.GetService<IOtpChannel>();
        var emailChannel = _services.GetService<IEmailOtpChannel>();
        var offered = StudioAuthDoor.Offered(phoneChannel is not null, emailChannel is not null);
        var method = StudioAuthDoor.Active(body.Channel, offered);
        if (method is null)
            return ApiOutcome.Error(ApiErrorCatalog.ValidationFailed,
                new { reason = "channel_unavailable" });
        var subject = StudioAuth.NormalizeSubject(method.Value, body.Subject);
        if (subject.Length == 0) return Invalid("subject_required");
        if (method == StudioAuthMethod.Email && !EmailAddress.IsValid(subject))
            return Invalid("email_invalid");
        try
        {
            if (method == StudioAuthMethod.Phone)
                await StudioAuth.SendPhoneCodeAsync(phoneChannel!, subject, ct);
            else
                await StudioAuth.SendEmailCodeAsync(emailChannel!, subject, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return Invalid("send_failed");
        }
        return ApiOutcome.Ok(new
        {
            ok = true,
            channel = StudioAuthDoor.Slug(method.Value),
        });
    }

    public async Task<ApiOutcome> VerifyCodeAsync(MobileVerifyCodeRequest? body, CancellationToken ct)
    {
        if (body is null) return Invalid("body_required");
        var method = StudioAuthDoor.Parse(body.Channel) ?? StudioAuthMethod.Phone;
        var subject = StudioAuth.NormalizeSubject(method, body.Subject);
        var code = (body.Code ?? "").Trim();
        if (subject.Length == 0 || code.Length == 0) return Invalid("code_required");
        var user = await StudioAuth.VerifyUserAsync(_store, method, subject, code, ct);
        if (user is null) return Invalid("code_invalid");
        var token = AuthHandlers.MakeToken(user.Id, StudioAuth.Tenant, user.SessionVersion);
        var consented = await _studio.HasConsentedAsync(user.Id, ConsentPolicy.CurrentVersion, ct);
        var reason = _mobile.AgentReason();
        return ApiOutcome.Ok(new
        {
            ok = true,
            token,
            user_id = user.Id,
            play_account_id = user.Id.ToString("N"),
            full_name = user.FullName,
            picture_url = user.PictureUrl,
            consented,
            agent_available = reason is null,
            agent_reason = reason,
        });
    }

    public async Task<ApiOutcome> GoogleAsync(MobileGoogleRequest? body, CancellationToken ct)
    {
        if (body is null) return Invalid("body_required");
        var idToken = (body.IdToken ?? "").Trim();
        if (idToken.Length == 0) return Invalid("id_token_required");
        if (!_google.IsMobileConfigured) return Invalid("google_not_configured");
        var profile = await _google.VerifyIdTokenAsync(idToken, ct);
        if (profile is null) return Invalid("google_invalid");
        if (!profile.Verified) return Invalid("google_email_unverified");
        var email = EmailAddress.Normalize(profile.Email);
        if (!EmailAddress.IsValid(email)) return Invalid("google_email");

        await using var session = _store.LightweightSession(StudioAuth.Tenant);
        var existing = (await session.Query<StudioUser>().Where(u => u.Email == email).ToListAsync(ct))
            .FirstOrDefault();
        var user = existing ?? new StudioUser { Id = Guid.NewGuid(), Email = email };
        if (existing is null) StudioTrialPolicy.StartTrial(user, DateTime.UtcNow);
        if (!string.IsNullOrWhiteSpace(profile.Name) && (existing is null || user.FullName == "صاحِب المَشروع"))
            user.FullName = profile.Name.Trim();
        if (!string.IsNullOrWhiteSpace(profile.Picture)) user.PictureUrl = profile.Picture.Trim();
        user.LastLoginAt = DateTime.UtcNow;
        session.Store(user);
        await session.SaveChangesAsync(ct);

        var token = AuthHandlers.MakeToken(user.Id, StudioAuth.Tenant, user.SessionVersion);
        var consented = await _studio.HasConsentedAsync(user.Id, ConsentPolicy.CurrentVersion, ct);
        var reason = _mobile.AgentReason();
        return ApiOutcome.Ok(new
        {
            ok = true,
            token,
            user_id = user.Id,
            play_account_id = user.Id.ToString("N"),
            full_name = user.FullName,
            picture_url = user.PictureUrl,
            email = user.Email,
            consented,
            agent_available = reason is null,
            agent_reason = reason,
        });
    }

    public async Task<ApiOutcome> PasswordLoginAsync(
        MobilePasswordLoginRequest? body, string? ip, CancellationToken ct)
    {
        if (body is null) return Invalid("body_required");
        if (!_review.Enabled) return Invalid("password_login_unavailable");
        var email = EmailAddress.Normalize(body.Email ?? "");
        if (email.Length == 0 || string.IsNullOrEmpty(body.Password)) return Invalid("credentials_required");
        if (!AuthHandlers.TryConsumeVerifyQuota($"{StudioAuth.Tenant}|password|{email}")
            || (!string.IsNullOrWhiteSpace(ip)
                && !AuthHandlers.TryConsumeVerifyQuota($"{StudioAuth.Tenant}|password-ip|{ip}")))
            return Invalid("rate_limited");
        if (!_review.Matches(email, body.Password)) return Invalid("credentials_invalid");

        await using var session = _store.LightweightSession(StudioAuth.Tenant);
        var existing = (await session.Query<StudioUser>().Where(u => u.Email == email).ToListAsync(ct))
            .FirstOrDefault();
        var user = existing ?? new StudioUser { Id = Guid.NewGuid(), Email = email };
        user.IsReviewAccount = true;
        if (string.IsNullOrWhiteSpace(user.FullName) || user.FullName == "صاحِب المَشروع")
            user.FullName = _review.FullName;
        user.LastLoginAt = DateTime.UtcNow;
        session.Store(user);
        await session.SaveChangesAsync(ct);

        var token = AuthHandlers.MakeToken(user.Id, StudioAuth.Tenant, user.SessionVersion);
        var consented = await _studio.HasConsentedAsync(user.Id, ConsentPolicy.CurrentVersion, ct);
        var reason = _mobile.AgentReason();
        return ApiOutcome.Ok(new
        {
            ok = true,
            token,
            user_id = user.Id,
            play_account_id = user.Id.ToString("N"),
            full_name = user.FullName,
            picture_url = user.PictureUrl,
            email = user.Email,
            consented,
            agent_available = reason is null,
            agent_reason = reason,
        });
    }

    public async Task<ApiOutcome> AcceptConsentAsync(
        MobileStudioSession session, string? ip, string? userAgent, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (await _studio.HasConsentedAsync(session.UserId, ConsentPolicy.CurrentVersion, ct))
            return ApiOutcome.Ok(new { ok = true, consented = true });
        await using var s = _store.LightweightSession(StudioAuth.Tenant);
        s.Store(new ConsentRecord
        {
            Id = Guid.NewGuid(),
            UserId = session.UserId,
            Version = ConsentPolicy.CurrentVersion,
            At = DateTime.UtcNow,
            Ip = ip ?? "",
            UserAgent = userAgent ?? "",
        });
        await s.SaveChangesAsync(ct);
        return ApiOutcome.Ok(new { ok = true, consented = true });
    }

    public async Task<ApiOutcome> SaveSettingsAsync(
        MobileStudioSession session, string slug, MobileSettingsRequest? body,
        string? ip, string? userAgent, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (body is null) return Invalid("body_required");
        slug = (slug ?? "").Trim().ToLowerInvariant();
        if (slug.Length == 0) return Invalid("slug_required");
        var tenant = await _tenants.FindAsync(slug, ct);
        if (tenant is null) return ApiOutcome.Error(ApiErrorCatalog.NotFound);
        if (tenant.OwnerUserId != session.UserId)
            return ApiOutcome.Error(ApiErrorCatalog.EntitlementDenied,
                new { reason = "store_not_owned" });

        await using var s = _store.LightweightSession();
        var request = new BrandingSaveRequest(
            body.Name ?? "", body.TagLine ?? "", body.City ?? "", body.BrandColor ?? "",
            body.AuthChannel, body.CartMode);
        var result = await BrandingSaveService.SaveAsync(s, slug, request, ct);
        if (result.Status == TenantConfigStatus.Rejected)
            return ApiOutcome.Error(ApiErrorCatalog.ValidationFailed,
                new { code = result.Code });
        if (result.Status == TenantConfigStatus.TenantMissing)
            return ApiOutcome.Error(ApiErrorCatalog.NotFound);
        await s.SaveChangesAsync(ct);
        var actor = await _studio.ActorNameAsync(session.UserId, ct) ?? "studio-user";
        await _audit.WriteAsync(
            slug, session.UserId, actor, BrandingSaveService.AuditAction,
            "tenant", slug, ip: ip, userAgent: userAgent, ct: ct);
        return ApiOutcome.Ok(new { ok = true, saved = true, slug });
    }

    public async Task<ApiOutcome> AgentAskAsync(
        MobileStudioSession session, string? message, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (_mobile.AgentReason() is { } reason) return AgentClosed(reason);
        var text = (message ?? "").Trim();
        if (text.Length == 0) return Invalid("message_required");
        var scope = ScopeOf(session.UserId);
        var sessionState = await _agent.AskAsync(text, scope, ct);
        return ApiOutcome.Ok(new
        {
            ok = true,
            available = true,
            session = AgentService.ForMobileClient(sessionState),
        });
    }

    public async Task<ApiOutcome> AgentApplyAsync(
        MobileStudioSession session, string? toolId, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (_mobile.AgentReason() is { } reason) return AgentClosed(reason);
        toolId = (toolId ?? "").Trim();
        if (toolId.Length == 0) return Invalid("tool_id_required");
        var scope = ScopeOf(session.UserId);
        var current = await _agent.LoadSessionAsync(scope, ct);
        var turn = current.Turns.LastOrDefault(t => t.Tool?.Id == toolId);
        if (turn?.Tool is null) return ApiOutcome.Error(ApiErrorCatalog.NotFound);
        if (!string.Equals(turn.Tool.Status, "pending", StringComparison.Ordinal))
            return Invalid("tool_not_pending");
        var (ok, message) = await _executor.ExecuteAsync(
            turn.Tool.Name, turn.Tool.InputJson, session.UserId, ct);
        await _agent.UpdateToolStatusAsync(
            toolId, ok ? "applied" : "error", message, scope, ct);
        var next = await _agent.ContinueAfterToolAsync(scope, ct);
        var displayMessage = AgentErrorPresentation.Clean(
            message, AgentErrorPresentation.ToolFailed);
        return ApiOutcome.Ok(new
        {
            ok = true,
            applied = ok,
            message = displayMessage,
            session = AgentService.ForMobileClient(next),
        });
    }

    public async Task<ApiOutcome> AgentRejectAsync(
        MobileStudioSession session, string? toolId, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (_mobile.AgentReason() is { } reason) return AgentClosed(reason);
        toolId = (toolId ?? "").Trim();
        if (toolId.Length == 0) return Invalid("tool_id_required");
        var scope = ScopeOf(session.UserId);
        var current = await _agent.LoadSessionAsync(scope, ct);
        var turn = current.Turns.LastOrDefault(t => t.Tool?.Id == toolId);
        if (turn?.Tool is null) return ApiOutcome.Error(ApiErrorCatalog.NotFound);
        if (!string.Equals(turn.Tool.Status, "pending", StringComparison.Ordinal))
            return Invalid("tool_not_pending");
        await _agent.UpdateToolStatusAsync(toolId, "rejected", null, scope, ct);
        var next = await _agent.ContinueAfterToolAsync(scope, ct);
        return ApiOutcome.Ok(new
        {
            ok = true,
            rejected = true,
            session = AgentService.ForMobileClient(next),
        });
    }

    public async Task<ApiOutcome> AgentResetAsync(
        MobileStudioSession session, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (_mobile.AgentReason() is { } reason) return AgentClosed(reason);
        var scope = ScopeOf(session.UserId);
        await _agent.ResetAsync(scope, ct);
        var next = await _agent.LoadSessionAsync(scope, ct);
        return ApiOutcome.Ok(new { ok = true, session = AgentService.ForMobileClient(next) });
    }

    public async Task<ApiOutcome> VerifyPlayAsync(
        MobileStudioSession session, MobilePlayVerifyRequest? body,
        string? ip, string? userAgent, CancellationToken ct)
    {
        if (!await StillOpenAsync(session, ct))
            return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
        if (body is null) return Invalid("body_required");
        var token = (body.PurchaseToken ?? "").Trim();
        if (token.Length == 0) return Invalid("purchase_token_required");
        if (!_playOptions.IsConfigured || !_play.IsConfigured)
            return ApiOutcome.Error(ApiErrorCatalog.EntitlementDenied,
                new { reason = "google_play_not_configured" });

        var accountId = session.UserId.ToString("N");
        var verified = await _play.VerifyAsync(token, body.ProductId, accountId, ct);
        if (!verified.Ok)
        {
            return verified.Error == "invalid_request"
                ? Invalid("invalid_request")
                : ApiOutcome.Error(ApiErrorCatalog.EntitlementDenied,
                    new { reason = verified.Error ?? "google_play_rejected" });
        }
        var hash = HashToken(token);
        await PlayGate.WaitAsync(ct);
        try
        {
            if (!await StillOpenAsync(session, ct))
                return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
            await using var q = _store.QuerySession(StudioAuth.Tenant);
            var owners = await q.Query<StudioUser>()
                .Where(u => u.PlayPurchaseTokenHash == hash)
                .Select(u => u.Id)
                .ToListAsync(ct);
            if (owners.Any(id => id != session.UserId))
                return ApiOutcome.Error(ApiErrorCatalog.EntitlementDenied,
                    new { reason = "purchase_token_bound_elsewhere" });

            var closed = false;
            var updated = await AccountWrites.UpdateAsync<StudioUser>(
                _store, StudioAuth.Tenant, session.UserId, u =>
                {
                    if (!SessionVersionGate.StudioStillOpen(u, session.Token))
                    {
                        closed = true;
                        return false;
                    }
                    u.PlayTier = verified.Tier!;
                    u.PlayTierExpiresAtUtc = verified.ExpiresAtUtc!.Value;
                    u.PlayProductId = verified.ProductId!;
                    u.PlayPurchaseTokenHash = hash;
                    u.PlayLastVerifiedAtUtc = DateTime.UtcNow;
                    return true;
                }, ct);
            if (closed) return ApiOutcome.Error(ApiErrorCatalog.AuthInvalid);
            if (updated is null) return ApiOutcome.Error(ApiErrorCatalog.NotFound);
        }
        finally
        {
            PlayGate.Release();
        }

        var acknowledged = false;
        if (verified.NeedsAcknowledge)
            acknowledged = await _play.AcknowledgeAsync(verified.ProductId!, token, ct);
        var actor = await _studio.ActorNameAsync(session.UserId, ct) ?? "studio-user";
        await _audit.WriteAsync(
            StudioAuth.Tenant, session.UserId, actor, "studio.play.verify",
            "studio_user", session.UserId.ToString("N"),
            note: $"tier={verified.Tier};product={verified.ProductId};expires={verified.ExpiresAtUtc:O}",
            ip: ip, userAgent: userAgent, ct: ct);
        return ApiOutcome.Ok(new
        {
            ok = true,
            active = true,
            tier = verified.Tier,
            product_id = verified.ProductId,
            expires_at = verified.ExpiresAtUtc,
            acknowledged,
        });
    }

    private async Task<bool> StillOpenAsync(MobileStudioSession session, CancellationToken ct)
        => await SessionVersionGate.StudioStillOpenAsync(
            _store, session.Token, session.UserId, ct);

    private static string ScopeOf(Guid userId) => "studio-" + userId.ToString("N");

    private static ApiOutcome Invalid(string reason)
        => ApiOutcome.Error(ApiErrorCatalog.ValidationFailed, new { reason });

    private static ApiOutcome AgentClosed(string reason)
        => ApiOutcome.Error(ApiErrorCatalog.EntitlementDenied, new { reason });

    private static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
