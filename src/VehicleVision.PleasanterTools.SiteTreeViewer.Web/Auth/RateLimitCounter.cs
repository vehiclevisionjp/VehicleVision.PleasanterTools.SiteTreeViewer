using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

/// <summary>Core.Web の数え（<see cref="IRateLimitCounter"/>）を、Core.Data の保管先（複数台で共有）へつなぐ。</summary>
internal sealed class RateLimitCounter(IRateLimitStore store) : IRateLimitCounter
{
    public Task<int> HitAsync(string key, long window, CancellationToken cancellationToken = default) =>
        store.HitAsync(key, window, cancellationToken);
}

/// <summary>古い窓の行を定期的に消す。</summary>
internal sealed class RateLimitPurgeService(IRateLimitStore store, TimeProvider time, ILogger<RateLimitPurgeService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30), time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await store.PurgeAsync(time.GetUtcNow().ToUnixTimeSeconds() - 3600, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Failed to purge old rate-limit rows.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 停止
        }
    }
}
