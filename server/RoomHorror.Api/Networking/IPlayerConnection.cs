using System.Net.WebSockets;

namespace RoomHorror.Api.Networking;

/// <summary>The outgoing half of a player's realtime connection. Implementations never block the caller.</summary>
public interface IPlayerConnection
{
    string PlayerId { get; }

    /// <summary>Queues a message in order. A client that cannot keep up is disconnected.</summary>
    void Send(string json);

    /// <summary>Closes the connection after the already queued messages.</summary>
    void RequestClose(WebSocketCloseStatus status, string reason);
}

public static class RealtimeCloseStatus
{
    /// <summary>The same player connected again; the replaced client must not reconnect.</summary>
    public const WebSocketCloseStatus Replaced = (WebSocketCloseStatus)4001;
}
