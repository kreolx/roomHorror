using System.Security.Cryptography;
using System.Text;
using RoomHorror.Api.Protocol;

namespace RoomHorror.Api.Lobby;

/// <summary>The persistent profile behind a player and the name it had when the player joined.</summary>
public sealed record PlayerIdentity(string ProfileId, string Name);

public sealed class RoomPlayer
{
    public RoomPlayer(string playerId, PlayerRole role, PlayerIdentity? identity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        PlayerId = playerId;
        Role = role;
        Identity = identity;
        DisconnectedSinceUtc = DateTimeOffset.UtcNow;
    }

    /// <summary>A public identifier which other participants can see.</summary>
    public string PlayerId { get; }

    /// <summary>The secret which authorizes the realtime connection. Only its owner ever receives it.</summary>
    public string SessionToken { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public PlayerRole Role { get; }
    public PlayerIdentity? Identity { get; }
    public bool IsReady { get; internal set; }

    /// <summary>When the player lost (or has not yet established) the connection; null while connected.</summary>
    public DateTimeOffset? DisconnectedSinceUtc { get; internal set; }
}

public sealed class Room
{
    public const int MaxPlayers = 8;
    public const int DefaultStartFloor = 10;

    internal readonly object SyncRoot = new();
    private readonly Dictionary<string, RoomPlayer> _players = new(StringComparer.Ordinal);

    internal Room(string code, string ownerId, int startFloor, ulong seed)
    {
        Code = code;
        OwnerId = ownerId;
        StartFloor = startFloor;
        Seed = seed;
        MatchId = $"match-{Guid.NewGuid():N}";
        CreatedAtUtc = DateTimeOffset.UtcNow;
        State = MatchState.Waiting;
    }

    public string Code { get; }
    public string OwnerId { get; private set; }
    public int StartFloor { get; }
    public ulong Seed { get; }
    public string MatchId { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public MatchState State { get; internal set; }

    public int PlayerCount
    {
        get
        {
            lock (SyncRoot)
            {
                return _players.Count;
            }
        }
    }

    internal Dictionary<string, RoomPlayer> Players => _players;

    public bool ContainsPlayer(string playerId)
    {
        lock (SyncRoot)
        {
            return _players.ContainsKey(playerId);
        }
    }

    public RoomPlayer? GetPlayer(string playerId)
    {
        lock (SyncRoot)
        {
            return _players.TryGetValue(playerId, out RoomPlayer? player) ? player : null;
        }
    }

    /// <summary>Finds the player who owns a realtime session token.</summary>
    public RoomPlayer? FindPlayerByToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        byte[] candidate = Encoding.UTF8.GetBytes(token);
        lock (SyncRoot)
        {
            return _players.Values.FirstOrDefault(player =>
                CryptographicOperations.FixedTimeEquals(candidate, Encoding.UTF8.GetBytes(player.SessionToken)));
        }
    }

    public RoomPlayerSnapshot[] GetPlayers()
    {
        lock (SyncRoot)
        {
            return _players.Values
                .OrderBy(player => player.PlayerId, StringComparer.Ordinal)
                .Select(player => new RoomPlayerSnapshot(player.PlayerId, player.Role, player.IsReady, player.Identity?.Name))
                .ToArray();
        }
    }

    internal void SetConnected(string playerId, bool isConnected)
    {
        lock (SyncRoot)
        {
            if (_players.TryGetValue(playerId, out RoomPlayer? player))
            {
                player.DisconnectedSinceUtc = isConnected ? null : DateTimeOffset.UtcNow;
            }
        }
    }

    /// <summary>Starts the match if it is waiting, everyone is ready, and at least one human plays.</summary>
    internal bool TryBeginLoading()
    {
        lock (SyncRoot)
        {
            if (State != MatchState.Waiting || !_players.Values.All(player => player.IsReady) ||
                !_players.Values.Any(player => player.Role == PlayerRole.Human))
            {
                return false;
            }

            State = MatchState.Loading;
            return true;
        }
    }

    /// <summary>Removes players of a waiting room who have been disconnected since before the deadline.</summary>
    internal string[] RemoveExpiredWaitingPlayers(DateTimeOffset deadline)
    {
        lock (SyncRoot)
        {
            if (State != MatchState.Waiting)
            {
                return [];
            }

            string[] expired = _players.Values
                .Where(player => player.DisconnectedSinceUtc < deadline)
                .Select(player => player.PlayerId)
                .ToArray();
            foreach (string playerId in expired)
            {
                _players.Remove(playerId);
            }

            if (_players.Count > 0 && !_players.ContainsKey(OwnerId))
            {
                OwnerId = _players.Keys.Min(StringComparer.Ordinal)!;
            }

            return expired;
        }
    }

    internal bool IsAbandonedSince(DateTimeOffset deadline)
    {
        lock (SyncRoot)
        {
            return _players.Values.All(player => player.DisconnectedSinceUtc < deadline);
        }
    }
}

public sealed record RoomPlayerSnapshot(string PlayerId, PlayerRole Role, bool IsReady, string? Name);

public sealed record CreateRoomRequest
{
    public int StartFloor { get; init; } = Room.DefaultStartFloor;
    public PlayerRole Role { get; init; } = PlayerRole.Human;
}

public sealed record JoinRoomRequest
{
    public PlayerRole Role { get; init; } = PlayerRole.Human;
}

public sealed record RoomJoinResponse
{
    public required string RoomCode { get; init; }
    public required string PlayerId { get; init; }
    public required string OwnerId { get; init; }
    public required string MatchId { get; init; }
    public required int StartFloor { get; init; }
    public required PlayerRole Role { get; init; }
    public required string WebSocketPath { get; init; }
}

public sealed record RoomSummaryResponse
{
    public required string RoomCode { get; init; }
    public required string OwnerId { get; init; }
    public required string MatchId { get; init; }
    public required int StartFloor { get; init; }
    public required int PlayerCount { get; init; }
    public required MatchState State { get; init; }
    public required IReadOnlyList<RoomPlayerSnapshot> Players { get; init; }
}
