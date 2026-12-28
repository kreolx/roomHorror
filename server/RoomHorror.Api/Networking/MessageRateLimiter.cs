namespace RoomHorror.Api.Networking;

/// <summary>A token bucket for incoming messages. A regular client sends 20 inputs per second plus rare commands.</summary>
public sealed class MessageRateLimiter(TimeProvider timeProvider)
{
    private const double MessagesPerSecond = 60;
    private const double Burst = 240;

    private double _tokens = Burst;
    private long _lastTimestamp = timeProvider.GetTimestamp();

    public bool TryAcquire()
    {
        long now = timeProvider.GetTimestamp();
        double elapsedSeconds = timeProvider.GetElapsedTime(_lastTimestamp, now).TotalSeconds;
        _lastTimestamp = now;
        _tokens = Math.Min(Burst, _tokens + (elapsedSeconds * MessagesPerSecond));
        if (_tokens < 1d)
        {
            return false;
        }

        _tokens -= 1d;
        return true;
    }
}
