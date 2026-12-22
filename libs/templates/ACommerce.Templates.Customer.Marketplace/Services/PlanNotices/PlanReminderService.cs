using ACommerce.Kit.Auth;
using ACommerce.Kit.Culture;
using ACommerce.Kit.Subscriptions;
using ACommerce.Kit.Tenants;
using ACommerce.Platform.I18n;
using ACommerce.Platform.Shared.Metering;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Marten;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.PlanNotices;

/// <summary>
/// <para><b>تَنبيهُ بَريدٍ عِندَ انتِهاءِ باقَةِ المَتجَر</b> — يُرسَلُ مَرَّةً واحِدَةً
/// لِكُلِّ <c>ExpiresAt</c> خِلالَ مُهلَةِ السَماح، إلى بَريدِ مالِكِ المَتجَرِ
/// المُتَحَقَّقِ مِنه (<see cref="StudioUser.Email"/>). والنَصُّ مِن القامُوس
/// وَيَذكُرُ التَطبيقَ وتاريخَ الانتِهاءِ وتاريخَ الإخفاءِ وَرابِطَ الاستوديو.</para>
///
/// <para>لا تَرسَلُ عِندَ غِيابِ قَناةِ البَريدِ أَو بَريدِ المالِك، ولا تَعلَمُ
/// الخُطَّةَ مُرسَلَةً إلّا بَعدَ نَجاحِ <see cref="IEmailOtpChannel.SendNoticeAsync"/>.
/// وَتُحفَظُ الخُطَّةُ بِالمِفتاحِ في الجَلسَةِ العامَّةِ لِأَنَّ <see cref="TenantPlan"/>
/// <c>SingleTenanted</c>.</para>
/// </summary>
public sealed class PlanReminderService
{
    public const string StudioUrl = "https://wasayel.com/studio";

    private readonly IDocumentStore _store;
    private readonly IEmailOtpChannel? _email;
    private readonly ILogger<PlanReminderService>? _log;

    public PlanReminderService(
        IDocumentStore store,
        IEmailOtpChannel? email = null,
        ILogger<PlanReminderService>? log = null)
    {
        _store = store;
        _email = email;
        _log = log;
    }

    public async Task<int> SweepAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        await using var q = _store.QuerySession();
        var plans = await q.Query<TenantPlan>().ToListAsync(ct);
        return await RunAsync(plans, nowUtc, ct);
    }

    public async Task<int> RunAsync(
        IReadOnlyList<TenantPlan> plans, DateTime nowUtc, CancellationToken ct = default)
    {
        var sent = 0;
        foreach (var plan in plans)
        {
            if (!PlanReminderPolicy.IsDue(plan, nowUtc)) continue;
            try
            {
                if (!await NotifyAsync(plan, ct)) continue;
                PlanReminderPolicy.MarkSent(plan);
                await using var s = _store.LightweightSession();
                s.Store(plan);
                await s.SaveChangesAsync(ct);
                sent++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                _log?.LogWarning(e,
                    "[plan-reminder] فَشَلَ تَنبيهُ انتِهاءِ الباقَةِ لِلمَتجَرِ {Slug}", plan.Id);
            }
        }
        return sent;
    }

    private async Task<bool> NotifyAsync(TenantPlan plan, CancellationToken ct)
    {
        if (_email is not { } email) return false;

        Tenant? tenant;
        await using (var q = _store.QuerySession())
            tenant = await q.LoadAsync<Tenant>(plan.Id, ct);
        if (tenant is null || tenant.OwnerUserId == Guid.Empty) return false;

        string? to;
        await using (var qs = _store.QuerySession(StudioAuth.Tenant))
            to = (await qs.LoadAsync<StudioUser>(tenant.OwnerUserId, ct))?.Email;
        if (string.IsNullOrWhiteSpace(to)) return false;

        var expires = CultureTime.FormatTime(plan.ExpiresAt, "yyyy-MM-dd");
        var hiddenAt = TenantPlanPolicy.HiddenAt(plan);
        var hidden = hiddenAt is { } h ? CultureTime.FormatTime(h, "yyyy-MM-dd") : "";

        var subject = LocaleCatalog.Text(LocaleCatalog.Arabic, "plan.reminder.subject");
        var template = LocaleCatalog.Text(LocaleCatalog.Arabic, "plan.reminder.body");
        var text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            template, tenant.Name, expires, hidden, StudioUrl);

        var call = ProviderCall.ForChannel(OutboundUnits.NoticeEmailSend, plan.Id, PlanReminderPolicy.KeyFor(plan));
        await OtpSendGuard.SendWithinAsync(t => email.SendNoticeAsync(call, to, subject, text, t), ct);

        _log?.LogInformation("[plan-reminder] {Line}", string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            LocaleCatalog.Text(LocaleCatalog.Arabic, "plan.reminder.sent_at"), tenant.Name));
        return true;
    }
}
