using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services.RuntimeBilling;

/// <summary>ماسِحَةُ فَواتيرِ تَشغيلِ المَتجَرِ وَتَنبيهاتِ رَصيدِه — تَعملُ عِندَ الإقلاعِ ثُمَّ كُلَّ دَقيقتَين.</summary>
public sealed class RuntimeBillingWorker(
    IServiceScopeFactory scopes,
    ILogger<RuntimeBillingWorker> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var billing = scope.ServiceProvider.GetRequiredService<RuntimeBillingService>();
                var alerts = scope.ServiceProvider.GetRequiredService<RuntimeAlertService>();
                var now = DateTime.UtcNow;
                var charged = await billing.SweepUsageAsync(now, stoppingToken);
                var sent = await alerts.SweepAsync(now, stoppingToken);
                if (charged > 0 || sent > 0)
                    log.LogInformation("[runtime] changed={Charged} alerts={Sent}", charged, sent);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                log.LogWarning(e, "[runtime] فَشَلَت دَورَةُ فَواتيرِ تَشغيلِ المَتجَرِ");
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
