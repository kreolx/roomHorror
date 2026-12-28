using RoomHorror.Api.Lobby;
using RoomHorror.Api.Protocol;
using Xunit;

namespace RoomHorror.Api.Tests;

public sealed class LobbyManagerTests
{
    [Fact]
    public void CreateRoomWithoutRequestReturnsDefaultsAndWebSocketPath()
    {
        var lobby = new LobbyManager();

        RoomJoinResponse response = lobby.CreateRoom();

        Assert.Equal(6, response.RoomCode.Length);
        Assert.Matches("^[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{6}$", response.RoomCode);
        Assert.False(string.IsNullOrWhiteSpace(response.PlayerId));
        Assert.Equal(response.PlayerId, response.OwnerId);
        Assert.False(string.IsNullOrWhiteSpace(response.MatchId));
        Assert.Equal(Room.DefaultStartFloor, response.StartFloor);
        Assert.Equal(10, response.StartFloor);
        Assert.Equal(PlayerRole.Human, response.Role);
        Assert.Equal($"/ws?roomCode={response.RoomCode}&token={TokenOf(lobby, response)}", response.WebSocketPath);

        RoomSummaryResponse summary = lobby.GetSummary(response.RoomCode);
        Assert.Equal(response.RoomCode, summary.RoomCode);
        Assert.Equal(1, summary.PlayerCount);
        Assert.Equal(MatchState.Waiting, summary.State);
    }

    [Theory]
    [InlineData(1, PlayerRole.Human)]
    [InlineData(10, PlayerRole.Monster)]
    [InlineData(42, PlayerRole.Monster)]
    public void CreateRoomHonorsRequestedStartFloorAndRole(int startFloor, PlayerRole role)
    {
        var lobby = new LobbyManager();

        RoomJoinResponse response = lobby.CreateRoom(new CreateRoomRequest
        {
            StartFloor = startFloor,
            Role = role
        });

        Assert.Equal(startFloor, response.StartFloor);
        Assert.Equal(role, response.Role);
        Assert.Equal(response.PlayerId, response.OwnerId);
        Assert.Equal($"/ws?roomCode={response.RoomCode}&token={TokenOf(lobby, response)}", response.WebSocketPath);

        RoomSummaryResponse summary = lobby.GetSummary(response.RoomCode);
        Assert.Equal(startFloor, summary.StartFloor);
        Assert.Single(summary.Players);
        Assert.Equal(role, summary.Players[0].Role);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void CreateRoomWithStartFloorBelowOneThrows(int startFloor)
    {
        var lobby = new LobbyManager();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            lobby.CreateRoom(new CreateRoomRequest { StartFloor = startFloor }));
    }

    [Fact]
    public void CreateRoomWithInvalidRoleThrows()
    {
        var lobby = new LobbyManager();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            lobby.CreateRoom(new CreateRoomRequest { Role = (PlayerRole)999 }));
    }

    [Fact]
    public void CreateRoomAllocatesUniqueCodesAcrossManyRooms()
    {
        var lobby = new LobbyManager();
        const int roomCount = 250;
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var matchIds = new HashSet<string>(StringComparer.Ordinal);
        var ownerIds = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < roomCount; i++)
        {
            RoomJoinResponse response = lobby.CreateRoom();
            Assert.True(codes.Add(response.RoomCode), $"Duplicate room code '{response.RoomCode}'.");
            Assert.True(matchIds.Add(response.MatchId), $"Duplicate match id '{response.MatchId}'.");
            Assert.True(ownerIds.Add(response.OwnerId), $"Duplicate owner id '{response.OwnerId}'.");
        }

        Assert.Equal(roomCount, codes.Count);
        Assert.Equal(roomCount, lobby.GetRooms().Count);
    }

    [Fact]
    public void JoinRoomAddsPlayerAndIncrementsSummaryPlayerCount()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();
        Assert.Equal(1, lobby.GetSummary(owner.RoomCode).PlayerCount);

        RoomJoinResponse joined = lobby.JoinRoom(owner.RoomCode, new JoinRoomRequest { Role = PlayerRole.Monster });

        Assert.Equal(owner.RoomCode, joined.RoomCode);
        Assert.NotEqual(owner.PlayerId, joined.PlayerId);
        Assert.Equal(owner.PlayerId, joined.OwnerId);
        Assert.Equal(owner.MatchId, joined.MatchId);
        Assert.Equal(PlayerRole.Monster, joined.Role);
        Assert.Equal($"/ws?roomCode={owner.RoomCode}&token={TokenOf(lobby, joined)}", joined.WebSocketPath);

        RoomSummaryResponse summary = lobby.GetSummary(owner.RoomCode);
        Assert.Equal(2, summary.PlayerCount);
        Assert.Equal(2, summary.Players.Count);
        Assert.Contains(summary.Players, p => p.PlayerId == joined.PlayerId && p.Role == PlayerRole.Monster);
    }

    [Fact]
    public void JoinRoomOnFullRoomThrowsInvalidOperationException()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();

        for (int i = 1; i < Room.MaxPlayers; i++)
        {
            lobby.JoinRoom(owner.RoomCode);
        }

        Assert.Equal(Room.MaxPlayers, lobby.GetSummary(owner.RoomCode).PlayerCount);
        Assert.Throws<InvalidOperationException>(() => lobby.JoinRoom(owner.RoomCode));
        Assert.Equal(Room.MaxPlayers, lobby.GetSummary(owner.RoomCode).PlayerCount);
    }

    [Fact]
    public void JoinRoomOnMissingCodeThrowsKeyNotFoundException()
    {
        var lobby = new LobbyManager();

        Assert.Throws<KeyNotFoundException>(() => lobby.JoinRoom("ZZZZZZ"));
    }

    [Fact]
    public void JoinRoomWithInvalidRoleThrows()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            lobby.JoinRoom(owner.RoomCode, new JoinRoomRequest { Role = (PlayerRole)(-1) }));
        Assert.Equal(1, lobby.GetSummary(owner.RoomCode).PlayerCount);
    }

    [Fact]
    public void SetReadyAndAreAllPlayersReadyTrackReadiness()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();
        RoomJoinResponse guest = lobby.JoinRoom(owner.RoomCode);

        Assert.False(lobby.AreAllPlayersReady(owner.RoomCode));

        Assert.True(lobby.SetReady(owner.RoomCode, owner.PlayerId, true));
        Assert.False(lobby.AreAllPlayersReady(owner.RoomCode));

        Assert.True(lobby.SetReady(owner.RoomCode, guest.PlayerId, true));
        Assert.True(lobby.AreAllPlayersReady(owner.RoomCode));

        Assert.True(lobby.SetReady(owner.RoomCode, guest.PlayerId, false));
        Assert.False(lobby.AreAllPlayersReady(owner.RoomCode));
    }

    [Fact]
    public void SetReadyForUnknownPlayerThrowsKeyNotFoundException()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();

        Assert.Throws<KeyNotFoundException>(() =>
            lobby.SetReady(owner.RoomCode, Guid.NewGuid().ToString("D"), true));
    }

    [Fact]
    public void SetReadyReturnsFalseWhenMatchIsNotWaiting()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();
        RoomJoinResponse guest = lobby.JoinRoom(owner.RoomCode);
        Assert.True(lobby.SetReady(owner.RoomCode, guest.PlayerId, true));

        lobby.SetMatchState(owner.RoomCode, MatchState.Running);

        Assert.False(lobby.SetReady(owner.RoomCode, owner.PlayerId, true));
        Assert.False(lobby.AreAllPlayersReady(owner.RoomCode));
        Assert.Equal(MatchState.Running, lobby.GetSummary(owner.RoomCode).State);
        Assert.NotNull(lobby.JoinRoom(owner.RoomCode)); // Late players are welcome until the match is over.
    }

    [Fact]
    public void GetRoomNormalizesCaseAndWhitespace()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();
        string paddedLowerCode = $"  {owner.RoomCode.ToLowerInvariant()}\t";

        Room? room = lobby.GetRoom(paddedLowerCode);

        Assert.NotNull(room);
        Assert.Equal(owner.RoomCode, room.Code);
        Assert.Same(room, lobby.GetRequiredRoom(paddedLowerCode));
        Assert.Equal(owner.RoomCode, lobby.GetSummary(paddedLowerCode).RoomCode);

        RoomJoinResponse joined = lobby.JoinRoom(paddedLowerCode);
        Assert.Equal(owner.RoomCode, joined.RoomCode);
        Assert.Equal(2, lobby.GetSummary(owner.RoomCode).PlayerCount);
    }

    [Fact]
    public void GetRoomReturnsNullForBlankOrUnknownCode()
    {
        var lobby = new LobbyManager();
        lobby.CreateRoom();

        Assert.Null(lobby.GetRoom(null));
        Assert.Null(lobby.GetRoom("   "));
        Assert.Null(lobby.GetRoom("ZZZZZZ"));
    }

    [Fact]
    public void SessionTokenIsSecretAndIdentifiesItsOwner()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();
        Room room = lobby.GetRequiredRoom(owner.RoomCode);

        Assert.Equal(owner.PlayerId, room.FindPlayerByToken(TokenOf(lobby, owner))?.PlayerId);
        Assert.Null(room.FindPlayerByToken(owner.PlayerId));
        Assert.Null(room.FindPlayerByToken(null));
        string summary = System.Text.Json.JsonSerializer.Serialize(lobby.GetSummary(owner.RoomCode));
        Assert.DoesNotContain(TokenOf(lobby, owner), summary);
    }

    private static string TokenOf(LobbyManager lobby, RoomJoinResponse join) =>
        lobby.GetRequiredRoom(join.RoomCode).GetPlayer(join.PlayerId)!.SessionToken;
}
