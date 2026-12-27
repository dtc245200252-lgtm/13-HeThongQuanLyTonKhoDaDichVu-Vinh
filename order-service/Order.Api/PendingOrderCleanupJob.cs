namespace Order.Api;

// 4.5: Scheduler quét đơn PENDING quá hạn, gọi ReleaseStock và chuyển REJECTED (PENDING_TIMEOUT)
public sealed class PendingOrderCleanupJob(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<PendingOrderCleanupJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("PendingCleanup:Enabled", true))
        {
            logger.LogInformation("PendingOrderCleanupJob is disabled.");
            return;
        }

        var intervalSeconds = Math.Max(5, config.GetValue("PendingCleanup:IntervalSeconds", 60));
        var timeoutMinutes = Math.Max(1, config.GetValue("PendingCleanup:TimeoutMinutes", 5));

        logger.LogInformation("PendingOrderCleanupJob started (interval={Interval}s, timeout={Timeout}m)",
            intervalSeconds, timeoutMinutes);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<OrderService>();
                var cleaned = await svc.CleanupExpiredPendingOrdersAsync(
                    TimeSpan.FromMinutes(timeoutMinutes), stoppingToken);

                if (cleaned > 0)
                    logger.LogInformation("PendingOrderCleanupJob cleaned {Count} expired PENDING orders", cleaned);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PendingOrderCleanupJob encountered an error");
            }
        }
    }
}

