using RoomHorror.Api.Economy;
using RoomHorror.Api.Lobby;
using RoomHorror.Api.Match;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Config;

namespace RoomHorror.Api.Networking;

/// <summary>Routes connections to matches and owns the lifetime of rooms and matches.</summary>
public sealed class ConnectionManager : IDisposable
{
    /// <summary>How long a player who is not connected keeps a place in a waiting room.</summary>
    public static readonly TimeSpan LobbyDisconnectGrace = TimeSpan.FromSeconds(30);

    /// <summary>How long a started match without any connected player is kept for reconnects.</summary>
    public static readonly TimeSpan AbandonedMatchGrace = TimeSpan.FromMinutes(2);

    private readonly object _lifecycleGate = new();
    private readonly Dictionary<string, MatchOrchestrator> _matches = new(StringComparer.OrdinalIgnoreCase);
    private readonly LobbyManager _lobby;
    private readonly EnvelopeSerializer _serializer;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ConnectionManager> _logger;
    private readonly GameBalanceConfig _balance;
    private readonly ProfileStore? _profiles;
    private bool _disposed;

    public ConnectionManager(
        LobbyManager lobby,
        EnvelopeSerializer serializer,
        ILoggerFactory loggerFactory,
        GameBalanceConfig balance,
        ProfileStore? profiles = null)
    {
        _profiles = profiles;
        _balance = balance;
        _lobby = lobby;
        _serializer = serializer;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<ConnectionManager>();
    }

    /// <summary>Connects a player to the match of the room.</summary>
    /// <returns><see langword="false"/> when the room or the player's place in it no longer exists.</returns>
    public bool Attach(RoomConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_lifecycleGate)
        {
            Room room = connection.Room;
            if (_disposed || !ReferenceEquals(_lobby.GetRoom(room.Code), room) || !room.ContainsPlayer(connection.PlayerId))
            {
                return false;
            }

            if (!_matches.TryGetValue(room.Code, out MatchOrchestrator? match))
            {
                match = new MatchOrchestrator(
                    room, _lobby, _serializer, _loggerFactory.CreateLogger<MatchOrchestrator>(), _balance, profiles: _profiles);
                _matches.Add(room.Code, match);
            }

            match.Attach(connection);
            return true;
        }
    }

    public void Dispatch(RoomConnection connection, MessageEnvelope envelope) =>
        FindMatch(connection)?.ProcessCommand(connection, envelope);

    public void RejectMalformed(RoomConnection connection, string commandId, string code, string message) =>
        FindMatch(connection)?.RejectUnparsedCommand(connection, commandId, code, message);

    public void Detach(RoomConnection connection) => FindMatch(connection)?.Detach(connection);

    /// <summary>Frees places of players who left the lobby and removes abandoned rooms with their matches.</summary>
    public void RemoveAbandoned(DateTimeOffset now)
    {
        var removed = new List<MatchOrchestrator>();
        lock (_lifecycleGate)
        {
            foreach (Room room in _lobby.GetRooms())
            {
                _matches.TryGetValue(room.Code, out MatchOrchestrator? match);
                bool isEmpty;
                if (room.State == MatchState.Waiting)
                {
                    string[] expired = room.RemoveExpiredWaitingPlayers(now - LobbyDisconnectGrace);
                    if (expired.Length > 0)
                    {
                        match?.RemoveWaitingPlayers(expired);
                    }

                    isEmpty = room.PlayerCount == 0;
                }
                else
                {
                    isEmpty = room.IsAbandonedSince(now - AbandonedMatchGrace);
                }

                if (isEmpty && _lobby.RemoveRoom(room))
                {
                    _logger.LogInformation("Removed abandoned room with match {MatchId}.", room.MatchId);
                    if (_matches.Remove(room.Code) && match is not null)
                    {
                        removed.Add(match);
                    }
                }
            }
        }

        foreach (MatchOrchestrator match in removed)
        {
            match.Dispose();
        }
    }

    public void Dispose()
    {
        MatchOrchestrator[] matches;
        lock (_lifecycleGate)
        {
            _disposed = true;
            matches = _matches.Values.ToArray();
            _matches.Clear();
        }

        foreach (MatchOrchestrator match in matches)
        {
            match.Dispose();
        }
    }

    private MatchOrchestrator? FindMatch(RoomConnection connection)
    {
        lock (_lifecycleGate)
        {
            return _matches.TryGetValue(connection.Room.Code, out MatchOrchestrator? match) &&
                match.MatchId == connection.Room.MatchId
                    ? match
                    : null;
        }
    }
}
