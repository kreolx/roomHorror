namespace RoomHorror.Api.Networking;

/// <summary>Periodically removes abandoned rooms so that they do not accumulate in memory.</summary>
public sealed class RoomCleanupService(ConnectionManager connections, ILogger<RoomCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                connections.RemoveAbandoned(DateTimeOffset.UtcNow);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Room cleanup failed.");
            }
        }
    }
}
