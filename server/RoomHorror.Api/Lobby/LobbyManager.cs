using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using RoomHorror.Api.Protocol;

namespace RoomHorror.Api.Lobby;

public sealed class LobbyManager
{
    private const int InviteCodeLength = 6;
    private const string InviteAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public RoomJoinResponse CreateRoom(CreateRoomRequest? request = null, PlayerIdentity? identity = null)
    {
        request ??= new CreateRoomRequest();
        if (request.StartFloor < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request.StartFloor), "The start floor must be at least one.");
        }

        if (!Enum.IsDefined(request.Role))
        {
            throw new ArgumentOutOfRangeException(nameof(request.Role), "The requested player role is invalid.");
        }

        string playerId = NewPlayerId();
        string code = AllocateInviteCode();
        var room = new Room(code, playerId, request.StartFloor, CreateSeed());
        lock (room.SyncRoot)
        {
            room.Players.Add(playerId, new RoomPlayer(playerId, request.Role, identity));
        }

        if (!_rooms.TryAdd(code, room))
        {
            throw new InvalidOperationException("Could not allocate a unique room code.");
        }

        return CreateJoinResponse(room, room.Players[playerId]);
    }

    public RoomJoinResponse JoinRoom(string code, JoinRoomRequest? request = null, PlayerIdentity? identity = null)
    {
        request ??= new JoinRoomRequest();
        if (!Enum.IsDefined(request.Role))
        {
            throw new ArgumentOutOfRangeException(nameof(request.Role), "The requested player role is invalid.");
        }

        Room room = GetRequiredRoom(code);
        lock (room.SyncRoot)
        {
            // A running match accepts late players too: otherwise a host who is ready first locks everyone out.
            if (room.State == MatchState.Finished)
            {
                throw new InvalidOperationException("This match is over. Create a new room.");
            }

            if (room.Players.Count >= Room.MaxPlayers)
            {
                throw new InvalidOperationException("The room is full.");
            }

            string playerId = NewPlayerId();


            // A second tab of the same browser may play too, but nobody earns coins or uses a stash twice.
            bool isAlreadyHere = identity is not null &&
                room.Players.Values.Any(other => other.Identity?.ProfileId == identity.ProfileId);
            var player = new RoomPlayer(playerId, request.Role, isAlreadyHere ? null : identity);
            room.Players.Add(playerId, player);
            return CreateJoinResponse(room, player);
        }
    }

    public Room? GetRoom(string? code)
    {
        string normalized = NormalizeCode(code);
        return normalized.Length == 0 ? null : _rooms.GetValueOrDefault(normalized);
    }

    public Room GetRequiredRoom(string code) =>
        GetRoom(code) ?? throw new KeyNotFoundException($"Room '{NormalizeCode(code)}' does not exist.");

    public IReadOnlyList<Room> GetRooms() => _rooms.Values.OrderBy(room => room.CreatedAtUtc).ToArray();

    /// <summary>Removes a room and rejects requests which still hold a reference to it.</summary>
    public bool RemoveRoom(Room room)
    {
        lock (room.SyncRoot)
        {
            room.State = MatchState.Finished;
        }

        return _rooms.TryRemove(new KeyValuePair<string, Room>(room.Code, room));
    }

    public RoomSummaryResponse GetSummary(string code) => CreateSummary(GetRequiredRoom(code));

    public bool SetReady(string code, string playerId, bool ready)
    {
        Room room = GetRequiredRoom(code);
        lock (room.SyncRoot)
        {
            if (room.State != MatchState.Waiting)
            {
                return false;
            }

            if (!room.Players.TryGetValue(playerId, out RoomPlayer? player))
            {
                throw new KeyNotFoundException($"Player '{playerId}' is not in room '{room.Code}'.");
            }

            player.IsReady = ready;
            return true;
        }
    }

    public bool AreAllPlayersReady(string code)
    {
        Room room = GetRequiredRoom(code);
        lock (room.SyncRoot)
        {
            return room.Players.Count > 0 && room.Players.Values.All(player => player.IsReady);
        }
    }

    public void SetMatchState(string code, MatchState state)
    {
        Room room = GetRequiredRoom(code);
        lock (room.SyncRoot)
        {
            room.State = state;
        }
    }

    private static RoomSummaryResponse CreateSummary(Room room) => new()
    {
        RoomCode = room.Code,
        OwnerId = room.OwnerId,
        MatchId = room.MatchId,
        StartFloor = room.StartFloor,
        PlayerCount = room.PlayerCount,
        State = room.State,
        Players = room.GetPlayers()
    };

    private static RoomJoinResponse CreateJoinResponse(Room room, RoomPlayer player) => new()
    {
        RoomCode = room.Code,
        PlayerId = player.PlayerId,
        OwnerId = room.OwnerId,
        MatchId = room.MatchId,
        StartFloor = room.StartFloor,
        Role = player.Role,
        WebSocketPath = $"/ws?roomCode={room.Code}&token={player.SessionToken}"
    };

    private string AllocateInviteCode()
    {
        Span<char> characters = stackalloc char[InviteCodeLength];
        for (int attempt = 0; attempt < 128; attempt++)
        {
            for (int index = 0; index < characters.Length; index++)
            {
                characters[index] = InviteAlphabet[RandomNumberGenerator.GetInt32(InviteAlphabet.Length)];
            }

            string code = new(characters);
            if (!_rooms.ContainsKey(code))
            {
                return code;
            }
        }

        throw new InvalidOperationException("The room-code space is temporarily exhausted.");
    }

    private static string NewPlayerId() => Guid.NewGuid().ToString("D");

    private static ulong CreateSeed()
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        RandomNumberGenerator.Fill(bytes);
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }

    private static string NormalizeCode(string? code) =>
        string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim().ToUpperInvariant();
}
