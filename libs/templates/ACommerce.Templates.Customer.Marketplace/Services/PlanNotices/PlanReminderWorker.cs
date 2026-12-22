using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.PlanNotices;

/// <summary>
/// <para><b>ماسِحَةُ تَنبيهاتِ الانتِهاءِ الدَورِيَّة</b> — تُشَغِّلُ
/// <see cref="PlanReminderService.SweepAsync"/> عِندَ الإقلاعِ ثُمَّ كُلَّ
/// <see cref="Interval"/>. لا تَرمي إلى المُضيف: الفَشَلُ سَطرُ تَحذيرٍ
/// فَتَبقى الخِدمَةُ حَيَّةً وَتُعادُ في الدَورَةِ التالِيَة.</para>
/// </summary>
public sealed class PlanReminderWorker(
    IServiceScopeFactory scopes,
    ILogger<PlanReminderWorker> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<PlanReminderService>();
                var sent = await svc.SweepAsync(DateTime.UtcNow, stoppingToken);
                if (sent > 0)
                    log.LogInformation("[plan-reminder] sent={Sent}", sent);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                log.LogWarning(e, "[plan-reminder] فَشَلَت دَورَةُ تَنبيهاتِ الانتِهاء");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
