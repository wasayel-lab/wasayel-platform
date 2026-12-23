using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Providers.Brevo;
using ACommerce.Kit.Auth.Providers.Smtp;
using ACommerce.Kit.Auth.Providers.Twilio;
using ACommerce.Platform.Providers;
using ACommerce.Platform.Shared.Metering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ACommerce.Templates.Customer.Marketplace.Services.Features;

public sealed record FeatureDeliveryResult(
    string FeatureKey, string ProviderSlug, bool Ok, string? Error);

public sealed class FeatureDispatchService
{
    private readonly TenantFeatureService _features;
    private readonly ProviderVault _vault;
    private readonly IServiceProvider _sp;
    private readonly ILoggerFactory _loggers;

    public FeatureDispatchService(
        TenantFeatureService features,
        ProviderVault vault,
        IServiceProvider sp,
        ILoggerFactory loggers)
    {
        _features = features;
        _vault = vault;
        _sp = sp;
        _loggers = loggers;
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendSmsNoticeAsync(
        string tenantSlug, string phone, string text, CancellationToken ct = default)
    {
        var entries = await _features.ActiveAsync(tenantSlug, FeatureKeys.Sms, ct);
        var tasks = entries.Select(entry => SendOneSmsAsync(tenantSlug, entry, phone, text, ct)).ToList();
        return await Task.WhenAll(tasks);
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendEmailNoticeAsync(
        string tenantSlug, string email, string subject, string text, CancellationToken ct = default)
    {
        var entries = await _features.ActiveAsync(tenantSlug, FeatureKeys.Email, ct);
        var tasks = entries.Select(entry => SendOneEmailAsync(tenantSlug, entry, email, subject, text, ct)).ToList();
        return await Task.WhenAll(tasks);
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendNotificationAsync(
        string tenantSlug, string? phone, string? email, string subject, string text,
        CancellationToken ct = default)
    {
        var entries = await _features.ActiveAsync(tenantSlug, FeatureKeys.Notifications, ct);
        var tasks = new List<Task<IReadOnlyList<FeatureDeliveryResult>>>();
        foreach (var entry in entries)
        {
            if (entry.ProviderSlug == FeatureProviderSlugs.NotificationsSms && !string.IsNullOrWhiteSpace(phone))
                tasks.Add(SendSmsNoticeAsync(tenantSlug, phone, text, ct));
            else if (entry.ProviderSlug == FeatureProviderSlugs.NotificationsEmail && !string.IsNullOrWhiteSpace(email))
                tasks.Add(SendEmailNoticeAsync(tenantSlug, email, subject, text, ct));
            else
                tasks.Add(Task.FromResult<IReadOnlyList<FeatureDeliveryResult>>(
                [
                    new FeatureDeliveryResult(FeatureKeys.Notifications, entry.ProviderSlug, false, "destination_missing")
                ]));
        }

        var all = await Task.WhenAll(tasks);
        return all.SelectMany(x => x).ToList();
    }

    private async Task<FeatureDeliveryResult> SendOneSmsAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        try
        {
            var accountSid = Require(entry, "account_sid", tenantSlug);
            var authToken = Require(entry, "auth_token", tenantSlug);
            var fromNumber = Require(entry, "from_number", tenantSlug);
            var opts = Options.Create(new TwilioOptions
            {
                AccountSid = accountSid,
                AuthToken = authToken,
                FromNumber = fromNumber
            });
            var http = _sp.GetRequiredService<ProviderHttp<TwilioSmsChannel>>();
            var channel = new TwilioSmsChannel(opts, http, _loggers.CreateLogger<TwilioSmsChannel>());
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeSmsSend, tenantSlug, ProviderCall.FreshRequestId());
            await OtpSendGuard.SendWithinAsync(t => channel.SendNoticeAsync(call, phone, text, t), ct);
            return new(FeatureKeys.Sms, entry.ProviderSlug, true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(FeatureKeys.Sms, entry.ProviderSlug, false, ex.GetType().Name);
        }
    }

    private async Task<FeatureDeliveryResult> SendOneEmailAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
    {
        try
        {
            IEmailOtpChannel channel = entry.ProviderSlug switch
            {
                FeatureProviderSlugs.EmailBrevo => BuildBrevo(entry, tenantSlug),
                FeatureProviderSlugs.EmailSmtp => BuildSmtp(entry, tenantSlug),
                _ => throw new InvalidOperationException("email_provider_unknown")
            };
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeEmailSend, tenantSlug, ProviderCall.FreshRequestId());
            await OtpSendGuard.SendWithinAsync(t => channel.SendNoticeAsync(call, email, subject, text, t), ct);
            return new(FeatureKeys.Email, entry.ProviderSlug, true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(FeatureKeys.Email, entry.ProviderSlug, false, ex.GetType().Name);
        }
    }

    private IEmailOtpChannel BuildBrevo(FeatureBindingEntry entry, string tenantSlug)
    {
        var opts = Options.Create(new BrevoEmailOptions
        {
            ApiKey = Require(entry, "api_key", tenantSlug),
            From = Require(entry, "from_email", tenantSlug),
            FromName = Optional(entry, "from_name", tenantSlug) ?? ""
        });
        var http = _sp.GetRequiredService<ProviderHttp<BrevoEmailChannel>>();
        return new BrevoEmailChannel(opts, http, _loggers.CreateLogger<BrevoEmailChannel>());
    }

    private IEmailOtpChannel BuildSmtp(FeatureBindingEntry entry, string tenantSlug)
    {
        var port = int.TryParse(Optional(entry, "port", tenantSlug), out var parsed) ? parsed : 587;
        var opts = Options.Create(new SmtpEmailOptions
        {
            Host = Require(entry, "host", tenantSlug),
            Port = port,
            Username = Optional(entry, "username", tenantSlug) ?? "",
            Password = Optional(entry, "password", tenantSlug) ?? "",
            From = Require(entry, "from_email", tenantSlug),
            FromName = Optional(entry, "from_name", tenantSlug) ?? ""
        });
        var calls = _sp.GetRequiredService<ProviderCalls>();
        return new SmtpEmailChannel(opts, calls, _loggers.CreateLogger<SmtpEmailChannel>());
    }

    private string Require(FeatureBindingEntry entry, string fieldCode, string tenantSlug)
        => Optional(entry, fieldCode, tenantSlug) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"feature_field_missing:{fieldCode}");

    private string? Optional(FeatureBindingEntry entry, string fieldCode, string tenantSlug)
        => TenantFeatureService.Unseal(entry, fieldCode, _vault, tenantSlug);
}
