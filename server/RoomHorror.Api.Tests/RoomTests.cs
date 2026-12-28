using RoomHorror.Api.Lobby;
using RoomHorror.Api.Protocol;
using Xunit;

namespace RoomHorror.Api.Tests;

public sealed class RoomTests
{
    [Fact]
    public void MaxPlayersIsEight()
    {
        Assert.Equal(8, Room.MaxPlayers);
    }

    [Fact]
    public void PlayerCountAndContainsPlayerReflectJoinedPlayers()
    {
        (LobbyManager lobby, Room room, RoomJoinResponse owner) = CreateRoomWithOwner();

        Assert.Equal(1, room.PlayerCount);
        Assert.True(room.ContainsPlayer(owner.PlayerId));
        Assert.False(room.ContainsPlayer("missing-player"));

        RoomJoinResponse guest = lobby.JoinRoom(room.Code);

        Assert.Equal(2, room.PlayerCount);
        Assert.True(room.ContainsPlayer(owner.PlayerId));
        Assert.True(room.ContainsPlayer(guest.PlayerId));
        Assert.False(room.ContainsPlayer(owner.PlayerId.ToUpperInvariant()));
    }

    [Fact]
    public void GetPlayerReturnsPlayerWithRoleAndReadinessAndNullForUnknown()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom(new CreateRoomRequest { Role = PlayerRole.Monster });
        Room room = lobby.GetRequiredRoom(owner.RoomCode);
        RoomJoinResponse guest = lobby.JoinRoom(room.Code, new JoinRoomRequest { Role = PlayerRole.Human });

        RoomPlayer? ownerPlayer = room.GetPlayer(owner.PlayerId);
        Assert.NotNull(ownerPlayer);
        Assert.Equal(owner.PlayerId, ownerPlayer.PlayerId);
        Assert.Equal(PlayerRole.Monster, ownerPlayer.Role);
        Assert.False(ownerPlayer.IsReady);

        RoomPlayer? guestPlayer = room.GetPlayer(guest.PlayerId);
        Assert.NotNull(guestPlayer);
        Assert.Equal(PlayerRole.Human, guestPlayer.Role);

        Assert.True(lobby.SetReady(room.Code, owner.PlayerId, true));
        Assert.True(room.GetPlayer(owner.PlayerId)!.IsReady);

        Assert.Null(room.GetPlayer("unknown-player"));
    }

    [Fact]
    public void GetPlayersReturnsSnapshotsSortedByPlayerIdOrdinal()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom(new CreateRoomRequest { Role = PlayerRole.Monster });
        var expectedRoles = new Dictionary<string, PlayerRole>(StringComparer.Ordinal)
        {
            [owner.PlayerId] = PlayerRole.Monster
        };

        for (int i = 0; i < 5; i++)
        {
            PlayerRole role = i % 2 == 0 ? PlayerRole.Human : PlayerRole.Monster;
            RoomJoinResponse joined = lobby.JoinRoom(owner.RoomCode, new JoinRoomRequest { Role = role });
            expectedRoles.Add(joined.PlayerId, role);
        }

        Assert.True(lobby.SetReady(owner.RoomCode, owner.PlayerId, true));
        Room room = lobby.GetRequiredRoom(owner.RoomCode);

        RoomPlayerSnapshot[] snapshots = room.GetPlayers();

        Assert.Equal(expectedRoles.Count, snapshots.Length);
        Assert.Equal(room.PlayerCount, snapshots.Length);

        string[] actualIds = snapshots.Select(snapshot => snapshot.PlayerId).ToArray();
        string[] expectedSortedIds = expectedRoles.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedSortedIds, actualIds);

        foreach (RoomPlayerSnapshot snapshot in snapshots)
        {
            Assert.Equal(expectedRoles[snapshot.PlayerId], snapshot.Role);
            Assert.Equal(snapshot.PlayerId == owner.PlayerId, snapshot.IsReady);
        }
    }

    [Fact]
    public void GetPlayersReturnsDetachedSnapshots()
    {
        (LobbyManager lobby, Room room, RoomJoinResponse owner) = CreateRoomWithOwner();

        RoomPlayerSnapshot[] beforeReady = room.GetPlayers();
        Assert.True(lobby.SetReady(room.Code, owner.PlayerId, true));

        Assert.False(beforeReady[0].IsReady);
        Assert.True(room.GetPlayers()[0].IsReady);

        beforeReady[0] = beforeReady[0] with { IsReady = false };
        Assert.True(room.GetPlayers()[0].IsReady);
    }

    private static (LobbyManager Lobby, Room Room, RoomJoinResponse Owner) CreateRoomWithOwner()
    {
        var lobby = new LobbyManager();
        RoomJoinResponse owner = lobby.CreateRoom();
        Room room = lobby.GetRequiredRoom(owner.RoomCode);
        return (lobby, room, owner);
    }
}
