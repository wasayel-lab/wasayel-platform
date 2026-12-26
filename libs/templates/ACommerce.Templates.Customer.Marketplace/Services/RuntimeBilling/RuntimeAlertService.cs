using ACommerce.Kit.Auth;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Marten;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.RuntimeBilling;

/// <summary>
/// تَنبيهاتُ رَصيدِ تَشغيلِ المَتجَرِ بِالبَريد: قَبلَ نَفادِ الرَصيد، عِندَ تَوَقُّفِ التَشغيل،
/// وَعِندَ عَودَتِه بَعدَ الشَحن. تُرسَلُ مَرَّةً واحِدَةً لِكُلِّ حالَةٍ (‏<c>LastAlertState</c>)
/// فَلا تُغرِقُ صُندوقَ المالِكِ في كُلِّ دَورَةِ مَسح.
/// </summary>
public sealed class RuntimeAlertService
{
    public const string TopUpUrl = "https://wasayel.com/pricing/checkout";

    public const string AlertLow = "low";
    public const string AlertStopped = "stopped";
    public const string AlertToppedUp = "topped_up";

    private readonly IDocumentStore _store;
    private readonly IEmailOtpChannel? _email;
    private readonly ILogger<RuntimeAlertService>? _log;

    public RuntimeAlertService(
        IDocumentStore store,
        IEmailOtpChannel? email = null,
        ILogger<RuntimeAlertService>? log = null)
    {
        _store = store;
        _email = email;
        _log = log;
    }

    public async Task<int> SweepAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        await using var q = _store.QuerySession();
        var wallets = await q.Query<RuntimeWallet>().ToListAsync(ct);
        return await RunAsync(wallets, nowUtc, ct);
    }

    public async Task<int> RunAsync(
        IReadOnlyList<RuntimeWallet> wallets, DateTime nowUtc, CancellationToken ct = default)
    {
        if (_email is null) return 0;
        var sent = 0;
        foreach (var wallet in wallets)
        {
            var state = RuntimeBillingPolicy.StateOf(wallet);
            var kind = AlertFor(wallet.LastAlertState, state);
            if (kind is null) continue;
            try
            {
                if (!await NotifyAsync(wallet, kind, ct)) continue;
                if (!await MarkAsync(wallet, kind, state, ct)) continue;
                sent++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                _log?.LogWarning(e, "[runtime-alert] فَشَلَ إرسالُ تَنبيهِ الرَصيدِ لِلمَتجَرِ {Slug}", wallet.TenantSlug);
            }
        }
        return sent;
    }

    /// <summary>الحالَةُ الَّتي تَستَوجِبُ رِسالَةً — أَو <c>null</c> إِن كانَت قَد أُشعِرَت.</summary>
    public static string? AlertFor(string? lastAlertState, string currentState)
    {
        var last = Normalize(lastAlertState);
        return currentState switch
        {
            RuntimeBillingStates.Stopped => last == AlertStopped ? null : AlertStopped,
            RuntimeBillingStates.Low => last == AlertStopped ? AlertToppedUp
                : last == AlertLow || last == AlertToppedUp ? null
                : AlertLow,
            RuntimeBillingStates.Active when last is AlertStopped or AlertLow => AlertToppedUp,
            _ => null
        };
    }

    private static string Normalize(string? state)
        => state is AlertLow or AlertStopped or AlertToppedUp ? state! : "";

    private async Task<bool> NotifyAsync(
        RuntimeWallet wallet, string kind, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(wallet.TenantSlug)) return false;

        Tenant? tenant;
        await using (var q = _store.QuerySession())
            tenant = await q.LoadAsync<Tenant>(wallet.TenantSlug, ct);
        string? to = null;
        if (tenant is { OwnerUserId: var ownerId } && ownerId != Guid.Empty)
        {
            await using var qs = _store.QuerySession(StudioAuth.Tenant);
            to = (await qs.LoadAsync<StudioUser>(ownerId, ct))?.Email;
        }
        if (string.IsNullOrWhiteSpace(to))
        {
            _log?.LogInformation("[runtime-alert] لا بَريدَ لِمالِكِ المَتجَرِ {Slug} — تُجاوِزُ الرِسالَة", wallet.TenantSlug);
            return false;
        }

        var name = string.IsNullOrWhiteSpace(tenant?.Name) ? wallet.TenantSlug : tenant!.Name;
        var balance = RuntimeBillingPolicy.FormatUsd(wallet.BalanceCents);
        var (subjectKey, bodyKey) = kind switch
        {
            AlertLow => ("studio.runtime.email_low_subject", "studio.runtime.email_low_body"),
            AlertStopped => ("studio.runtime.email_stopped_subject", "studio.runtime.email_stopped_body"),
            _ => ("studio.runtime.email_topped_up_subject", "studio.runtime.email_topped_up_body")
        };
        var subject = LocaleCatalog.Text(LocaleCatalog.Arabic, subjectKey);
        var template = LocaleCatalog.Text(LocaleCatalog.Arabic, bodyKey);
        var text = kind switch
        {
            AlertLow => string.Format(System.Globalization.CultureInfo.InvariantCulture, template, name, balance, TopUpUrl),
            AlertStopped => string.Format(System.Globalization.CultureInfo.InvariantCulture, template, name, TopUpUrl),
            _ => string.Format(System.Globalization.CultureInfo.InvariantCulture, template, name, balance)
        };

        var call = ProviderCall.ForChannel(
            OutboundUnits.NoticeEmailSend, wallet.TenantSlug,
            $"runtime-{kind}-{wallet.UpdatedAt.Ticks}");
        await OtpSendGuard.SendWithinAsync(t => _email!.SendNoticeAsync(call, to, subject, text, t), ct);

        _log?.LogInformation("[runtime-alert] {Kind} · {Slug} · balance={Balance}", kind, wallet.TenantSlug, balance);
        return true;
    }

    private async Task<bool> MarkAsync(RuntimeWallet wallet, string kind, string state, CancellationToken ct)
    {
        await using var s = _store.LightweightSession();
        var latest = await s.LoadAsync<RuntimeWallet>(wallet.Id, ct);
        if (latest is null || RuntimeBillingPolicy.StateOf(latest) != state)
        {
            wallet.LastAlertState = kind;
            return false;
        }
        latest.LastAlertState = kind;
        s.Store(latest);
        await s.SaveChangesAsync(ct);
        wallet.LastAlertState = kind;
        return true;
    }
}
