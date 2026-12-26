using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ACommerce.Kit.Auth;
using ACommerce.Kit.Auth.Providers.Brevo;
using ACommerce.Kit.Auth.Providers.Smtp;
using ACommerce.Kit.Auth.Providers.Twilio;
using ACommerce.Platform.Providers;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Modules.Capabilities;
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
    private readonly ProviderHttp<FeatureDispatchService>? _http;
    private readonly CapabilityDispatcher? _dispatcher;

    public FeatureDispatchService(
        TenantFeatureService features,
        ProviderVault vault,
        IServiceProvider sp,
        ILoggerFactory loggers,
        ProviderHttp<FeatureDispatchService>? http = null,
        CapabilityDispatcher? dispatcher = null)
    {
        _features = features;
        _vault = vault;
        _sp = sp;
        _loggers = loggers;
        _http = http;
        _dispatcher = dispatcher;
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendSmsNoticeAsync(
        string tenantSlug, string phone, string text, CancellationToken ct = default)
    {
        var entries = await _features.ActiveAsync(tenantSlug, FeatureKeys.Sms, ct);
        var tasks = entries.Select(entry => SendSmsEntryAsync(tenantSlug, entry, phone, text, ct)).ToList();
        return await Task.WhenAll(tasks);
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendEmailNoticeAsync(
        string tenantSlug, string email, string subject, string text, CancellationToken ct = default)
    {
        var entries = await _features.ActiveAsync(tenantSlug, FeatureKeys.Email, ct);
        var tasks = entries.Select(entry => SendEmailEntryAsync(tenantSlug, entry, email, subject, text, ct)).ToList();
        return await Task.WhenAll(tasks);
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendNotificationAsync(
        string tenantSlug, string? phone, string? email, string subject, string text,
        CancellationToken ct = default)
    {
        var entries = await _features.ActiveAsync(tenantSlug, FeatureKeys.Notifications, ct);
        var tasks = new List<Task<IReadOnlyList<FeatureDeliveryResult>>>();
        foreach (var entry in entries)
            tasks.Add(SendNotificationEntryAsync(tenantSlug, entry, phone, email, subject, text, ct));

        var all = await Task.WhenAll(tasks);
        return all.SelectMany(x => x).ToList();
    }

    internal Task<FeatureDeliveryResult> SendSmsViaProviderAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
        => SendOneSmsAsync(tenantSlug, entry, phone, text, ct);

    internal Task<FeatureDeliveryResult> SendEmailViaProviderAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
        => SendOneEmailAsync(tenantSlug, entry, email, subject, text, ct);

    internal async Task<IReadOnlyList<FeatureDeliveryResult>> SendNotificationViaProviderAsync(
        string tenantSlug, FeatureBindingEntry entry, string? phone, string? email, string subject, string text,
        CancellationToken ct)
    {
        if (entry.ProviderSlug == FeatureProviderSlugs.NotificationsSms && !string.IsNullOrWhiteSpace(phone))
            return await SendSmsNoticeAsync(tenantSlug, phone, text, ct);
        if (entry.ProviderSlug == FeatureProviderSlugs.NotificationsEmail && !string.IsNullOrWhiteSpace(email))
            return await SendEmailNoticeAsync(tenantSlug, email, subject, text, ct);
        return [new FeatureDeliveryResult(FeatureKeys.Notifications, entry.ProviderSlug, false, "destination_missing")];
    }

    private async Task<FeatureDeliveryResult> SendSmsEntryAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        if (_dispatcher is not { } dispatcher || !dispatcher.CanHandle(FeatureKeys.Sms, entry.ProviderSlug))
            return await SendOneSmsAsync(tenantSlug, entry, phone, text, ct);

        var call = new CapabilityCall(FeatureKeys.Sms, entry.ProviderSlug, tenantSlug, CapabilityOperations.SmsSend,
            new Dictionary<string, object?> { ["entry"] = entry, ["phone"] = phone, ["text"] = text });
        var result = await dispatcher.DispatchAsync(call, ct);
        return result.Output as FeatureDeliveryResult
               ?? new FeatureDeliveryResult(FeatureKeys.Sms, entry.ProviderSlug, result.Ok, result.Error);
    }

    private async Task<FeatureDeliveryResult> SendEmailEntryAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
    {
        if (_dispatcher is not { } dispatcher || !dispatcher.CanHandle(FeatureKeys.Email, entry.ProviderSlug))
            return await SendOneEmailAsync(tenantSlug, entry, email, subject, text, ct);

        var call = new CapabilityCall(FeatureKeys.Email, entry.ProviderSlug, tenantSlug, CapabilityOperations.EmailSend,
            new Dictionary<string, object?>
            {
                ["entry"] = entry, ["email"] = email, ["subject"] = subject, ["text"] = text
            });
        var result = await dispatcher.DispatchAsync(call, ct);
        return result.Output as FeatureDeliveryResult
               ?? new FeatureDeliveryResult(FeatureKeys.Email, entry.ProviderSlug, result.Ok, result.Error);
    }

    private async Task<IReadOnlyList<FeatureDeliveryResult>> SendNotificationEntryAsync(
        string tenantSlug, FeatureBindingEntry entry, string? phone, string? email, string subject, string text,
        CancellationToken ct)
    {
        if (_dispatcher is not { } dispatcher || !dispatcher.CanHandle(FeatureKeys.Notifications, entry.ProviderSlug))
        {
            if (entry.ProviderSlug == FeatureProviderSlugs.NotificationsSms && !string.IsNullOrWhiteSpace(phone))
                return await SendSmsNoticeAsync(tenantSlug, phone, text, ct);
            if (entry.ProviderSlug == FeatureProviderSlugs.NotificationsEmail && !string.IsNullOrWhiteSpace(email))
                return await SendEmailNoticeAsync(tenantSlug, email, subject, text, ct);
            return [new FeatureDeliveryResult(FeatureKeys.Notifications, entry.ProviderSlug, false, "destination_missing")];
        }

        var call = new CapabilityCall(FeatureKeys.Notifications, entry.ProviderSlug, tenantSlug,
            CapabilityOperations.NotificationDeliver,
            new Dictionary<string, object?>
            {
                ["entry"] = entry, ["phone"] = phone, ["email"] = email, ["subject"] = subject, ["text"] = text
            });
        var result = await dispatcher.DispatchAsync(call, ct);
        return result.Output as IReadOnlyList<FeatureDeliveryResult>
               ?? [new FeatureDeliveryResult(FeatureKeys.Notifications, entry.ProviderSlug, result.Ok, result.Error)];
    }

    public async Task<IReadOnlyList<FeatureDeliveryResult>> SendDealNoticeAsync(
        string tenantSlug, string? phone, string? email, string subject, string text,
        CancellationToken ct = default)
    {
        var notifications = await _features.ActiveAsync(tenantSlug, FeatureKeys.Notifications, ct);
        if (notifications.Count > 0)
            return await SendNotificationAsync(tenantSlug, phone, email, subject, text, ct);

        var results = new List<FeatureDeliveryResult>();
        if (!string.IsNullOrWhiteSpace(phone))
            results.AddRange(await SendSmsNoticeAsync(tenantSlug, phone, text, ct));
        if (!string.IsNullOrWhiteSpace(email))
            results.AddRange(await SendEmailNoticeAsync(tenantSlug, email, subject, text, ct));
        return results;
    }

    private async Task<FeatureDeliveryResult> SendOneSmsAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        try
        {
            switch (entry.ProviderSlug)
            {
                case FeatureProviderSlugs.SmsTwilioPrimary:
                case FeatureProviderSlugs.SmsTwilioSecondary:
                    await SendTwilioAsync(tenantSlug, entry, phone, text, ct);
                    break;
                case FeatureProviderSlugs.SmsUnifonic:
                    await SendUnifonicAsync(tenantSlug, entry, phone, text, ct);
                    break;
                case FeatureProviderSlugs.SmsMsegat:
                    await SendMsegatAsync(tenantSlug, entry, phone, text, ct);
                    break;
                case FeatureProviderSlugs.SmsVonage:
                    await SendVonageAsync(tenantSlug, entry, phone, text, ct);
                    break;
                case FeatureProviderSlugs.SmsInfobip:
                    await SendInfobipAsync(tenantSlug, entry, phone, text, ct);
                    break;
                default:
                    throw new InvalidOperationException("sms_provider_unknown");
            }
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
            IEmailOtpChannel? channel = entry.ProviderSlug switch
            {
                FeatureProviderSlugs.EmailBrevo => BuildBrevo(entry, tenantSlug),
                FeatureProviderSlugs.EmailSmtp => BuildSmtp(entry, tenantSlug),
                _ => null
            };

            if (channel is not null)
            {
                var call = ProviderCall.ForChannel(
                    OutboundUnits.NoticeEmailSend, tenantSlug, ProviderCall.FreshRequestId());
                await OtpSendGuard.SendWithinAsync(t => channel.SendNoticeAsync(call, email, subject, text, t), ct);
            }
            else
            {
                switch (entry.ProviderSlug)
                {
                    case FeatureProviderSlugs.EmailSendGrid:
                        await SendSendGridAsync(tenantSlug, entry, email, subject, text, ct);
                        break;
                    case FeatureProviderSlugs.EmailMailgun:
                        await SendMailgunAsync(tenantSlug, entry, email, subject, text, ct);
                        break;
                    case FeatureProviderSlugs.EmailResend:
                        await SendResendAsync(tenantSlug, entry, email, subject, text, ct);
                        break;
                    case FeatureProviderSlugs.EmailPostmark:
                        await SendPostmarkAsync(tenantSlug, entry, email, subject, text, ct);
                        break;
                    default:
                        throw new InvalidOperationException("email_provider_unknown");
                }
            }
            return new(FeatureKeys.Email, entry.ProviderSlug, true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(FeatureKeys.Email, entry.ProviderSlug, false, ex.GetType().Name);
        }
    }

    private async Task SendTwilioAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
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
    }

    private async Task SendUnifonicAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        var appSid = Require(entry, "app_sid", tenantSlug);
        var sender = Require(entry, "sender_id", tenantSlug);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://el.cloud.unifonic.com/rest/SMS/messages")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["AppSid"] = appSid,
                ["SenderID"] = sender,
                ["Recipient"] = phone,
                ["Body"] = text
            })
        };
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeSmsSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Unifonic);
            using var response = await Http().SendAsync(call, request, t);
            await EnsureSmsSuccessAsync(response, "unifonic", async body =>
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("success", out var success))
                {
                    var ok = success.ValueKind == JsonValueKind.True ||
                             (success.ValueKind == JsonValueKind.String &&
                              string.Equals(success.GetString(), "true", StringComparison.OrdinalIgnoreCase));
                    if (!ok) throw new InvalidOperationException("unifonic_rejected");
                }
            }, t);
        }, ct);
    }

    private async Task SendMsegatAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        var userName = Require(entry, "username", tenantSlug);
        var apiKey = Require(entry, "api_key", tenantSlug);
        var sender = Require(entry, "sender", tenantSlug);
        using var request = JsonPost("https://www.msegat.com/gw/sendsms.php", new
        {
            userName,
            apiKey,
            numbers = phone,
            userSender = sender,
            msg = text
        });
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeSmsSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Msegat);
            using var response = await Http().SendAsync(call, request, t);
            await EnsureSmsSuccessAsync(response, "msegat", async body =>
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("code", out var code))
                {
                    var value = code.ValueKind == JsonValueKind.Number ? code.GetRawText() : code.GetString();
                    if (!string.Equals(value, "1", StringComparison.Ordinal))
                        throw new InvalidOperationException("msegat_rejected");
                }
            }, t);
        }, ct);
    }

    private async Task SendVonageAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        var apiKey = Require(entry, "api_key", tenantSlug);
        var apiSecret = Require(entry, "api_secret", tenantSlug);
        var from = Require(entry, "from", tenantSlug);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://rest.nexmo.com/sms/json")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["api_key"] = apiKey,
                ["api_secret"] = apiSecret,
                ["to"] = phone.TrimStart('+'),
                ["from"] = from,
                ["text"] = text
            })
        };
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeSmsSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Vonage);
            using var response = await Http().SendAsync(call, request, t);
            await EnsureSmsSuccessAsync(response, "vonage", async body =>
            {
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("messages", out var messages) ||
                    messages.ValueKind != JsonValueKind.Array || messages.GetArrayLength() == 0)
                    throw new InvalidOperationException("vonage_rejected");
                var first = messages[0];
                var status = first.TryGetProperty("status", out var s)
                    ? (s.ValueKind == JsonValueKind.Number ? s.GetRawText() : s.GetString())
                    : null;
                if (!string.Equals(status, "0", StringComparison.Ordinal))
                    throw new InvalidOperationException("vonage_rejected");
            }, t);
        }, ct);
    }

    private async Task SendInfobipAsync(
        string tenantSlug, FeatureBindingEntry entry, string phone, string text, CancellationToken ct)
    {
        var baseUrl = Require(entry, "base_url", tenantSlug).TrimEnd('/');
        var apiKey = Require(entry, "api_key", tenantSlug);
        var sender = Require(entry, "sender", tenantSlug);
        using var request = JsonPost($"{baseUrl}/sms/2/text/advanced", new
        {
            messages = new[]
            {
                new
                {
                    destinations = new[] { new { to = phone } },
                    from = sender,
                    text
                }
            }
        });
        request.Headers.Authorization = new AuthenticationHeaderValue("App", apiKey);
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeSmsSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Infobip);
            using var response = await Http().SendAsync(call, request, t);
            await EnsureSmsSuccessAsync(response, "infobip", async body =>
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("messages", out var messages) &&
                    messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0 &&
                    messages[0].TryGetProperty("status", out var status) &&
                    status.TryGetProperty("groupId", out var group))
                {
                    var g = group.ValueKind == JsonValueKind.Number ? group.GetInt32() : -1;
                    if (g != 1) throw new InvalidOperationException("infobip_rejected");
                }
            }, t);
        }, ct);
    }

    private async Task SendSendGridAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
    {
        var apiKey = Require(entry, "api_key", tenantSlug);
        var fromEmail = Require(entry, "from_email", tenantSlug);
        var fromName = Optional(entry, "from_name", tenantSlug);
        using var request = JsonPost("https://api.sendgrid.com/v3/mail/send", new
        {
            personalizations = new[] { new { to = new[] { new { email } } } },
            from = new { email = fromEmail, name = string.IsNullOrWhiteSpace(fromName) ? null : fromName },
            subject,
            content = new[]
            {
                new { type = "text/plain", value = text },
                new { type = "text/html", value = ACommerce.Kit.Auth.EmailLayout.NoticeHtml(subject, text) }
            }
        });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeEmailSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.SendGrid);
            using var response = await Http().SendAsync(call, request, t);
            EnsureSuccess(response, "sendgrid");
            await Task.CompletedTask;
        }, ct);
    }

    private async Task SendMailgunAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
    {
        var apiKey = Require(entry, "api_key", tenantSlug);
        var domain = Require(entry, "domain", tenantSlug);
        var fromEmail = Require(entry, "from_email", tenantSlug);
        var fromName = Optional(entry, "from_name", tenantSlug);
        var from = string.IsNullOrWhiteSpace(fromName) ? fromEmail : $"{fromName} <{fromEmail}>";
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"https://api.mailgun.net/v3/{Uri.EscapeDataString(domain)}/messages")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["from"] = from,
                ["to"] = email,
                ["subject"] = subject,
                ["text"] = text,
                ["html"] = ACommerce.Kit.Auth.EmailLayout.NoticeHtml(subject, text)
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"api:{apiKey}")));
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeEmailSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Mailgun);
            using var response = await Http().SendAsync(call, request, t);
            EnsureSuccess(response, "mailgun");
            await Task.CompletedTask;
        }, ct);
    }

    private async Task SendResendAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
    {
        var apiKey = Require(entry, "api_key", tenantSlug);
        var fromEmail = Require(entry, "from_email", tenantSlug);
        var fromName = Optional(entry, "from_name", tenantSlug);
        var from = string.IsNullOrWhiteSpace(fromName) ? fromEmail : $"{fromName} <{fromEmail}>";
        using var request = JsonPost("https://api.resend.com/emails", new
        {
            from,
            to = new[] { email },
            subject,
            text,
            html = ACommerce.Kit.Auth.EmailLayout.NoticeHtml(subject, text)
        });
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeEmailSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Resend);
            using var response = await Http().SendAsync(call, request, t);
            EnsureSuccess(response, "resend");
            await Task.CompletedTask;
        }, ct);
    }

    private async Task SendPostmarkAsync(
        string tenantSlug, FeatureBindingEntry entry, string email, string subject, string text, CancellationToken ct)
    {
        var token = Require(entry, "server_token", tenantSlug);
        var fromEmail = Require(entry, "from_email", tenantSlug);
        var fromName = Optional(entry, "from_name", tenantSlug);
        var from = string.IsNullOrWhiteSpace(fromName) ? fromEmail : $"{fromName} <{fromEmail}>";
        using var request = JsonPost("https://api.postmarkapp.com/email", new
        {
            From = from,
            To = email,
            Subject = subject,
            TextBody = text,
            HtmlBody = ACommerce.Kit.Auth.EmailLayout.NoticeHtml(subject, text)
        });
        request.Headers.Add("X-Postmark-Server-Token", token);
        await OtpSendGuard.SendWithinAsync(async t =>
        {
            var call = ProviderCall.ForChannel(
                OutboundUnits.NoticeEmailSend, tenantSlug, ProviderCall.FreshRequestId()).By(ProviderNames.Postmark);
            using var response = await Http().SendAsync(call, request, t);
            EnsureSuccess(response, "postmark");
            await Task.CompletedTask;
        }, ct);
    }

    private ProviderHttp<FeatureDispatchService> Http()
        => _http ?? throw new InvalidOperationException("feature_http_missing");

    private static HttpRequestMessage JsonPost(string url, object payload)
        => new(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private static void EnsureSuccess(HttpResponseMessage response, string provider)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"{provider}_http_{(int)response.StatusCode}");
    }

    private static async Task EnsureSmsSuccessAsync(
        HttpResponseMessage response, string provider, Func<string, Task> check, CancellationToken ct)
    {
        EnsureSuccess(response, provider);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body)) return;
        try
        {
            await check(body);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"{provider}_invalid_response");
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
