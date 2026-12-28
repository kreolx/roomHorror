using RoomHorror.Game.Core;
using RoomHorror.Game.Elevator;
using RoomHorror.Game.Generation;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class ElevatorServiceTests
{
    [Fact]
    public void DownMovesExactlyOneFloorAndReturnsServerFloor()
    {
        ElevatorFixture fixture = CreateFixture(startFloor: 3, sourceFloor: 3);

        int result = fixture.Service.MoveDown(fixture.Corridor.ElevatorId, new[] { fixture.Player });

        Assert.Equal(2, result);
        Assert.Equal(2, fixture.Player.CurrentFloor);
        Assert.Equal(fixture.World.Floors[2].Id, fixture.Player.CurrentSectionId);
        Assert.Equal(3, fixture.Corridor.Elevator.Floor);
        Assert.Equal(2, fixture.World.Floors[2].Elevator.Floor);
        Assert.True(fixture.World.Floors[2].Elevator.CanGoUp);
        Assert.True(fixture.World.Floors[2].Elevator.CanGoDown);
    }

    [Fact]
    public void UpMovesExactlyOneFloor()
    {
        ElevatorFixture fixture = CreateFixture(startFloor: 3, sourceFloor: 2);

        int result = fixture.Service.MoveUp(fixture.Corridor.ElevatorId, new[] { fixture.Player });

        Assert.Equal(3, result);
        Assert.Equal(3, fixture.Player.CurrentFloor);
        Assert.True(fixture.World.Floors[3].Elevator.CanGoDown);
        Assert.False(fixture.World.Floors[3].Elevator.CanGoUp);
        Assert.False(fixture.World.Floors[3].HasStreetExit);
    }

    [Fact]
    public void UpIsBlockedAtStartFloor()
    {
        ElevatorFixture fixture = CreateFixture(startFloor: 3, sourceFloor: 3);

        Assert.False(fixture.Corridor.Elevator.CanGoUp);
        Assert.Throws<InvalidOperationException>(() =>
            fixture.Service.MoveUp(fixture.Corridor.ElevatorId, new[] { fixture.Player }));
        Assert.Equal(3, fixture.Player.CurrentFloor);
    }

    [Fact]
    public void DownIsBlockedAtFloorOne()
    {
        ElevatorFixture fixture = CreateFixture(startFloor: 3, sourceFloor: 1);

        Assert.False(fixture.Corridor.Elevator.CanGoDown);
        Assert.Throws<InvalidOperationException>(() =>
            fixture.Service.MoveDown(fixture.Corridor.ElevatorId, new[] { fixture.Player }));
        Assert.Equal(1, fixture.Player.CurrentFloor);
    }

    [Fact]
    public void AllOccupantsMoveAsOneGroup()
    {
        var world = new WorldGraph(9UL, 4);
        var generator = new WorldGenerator();
        CorridorNode corridor = generator.EnsureFloor(world, 4);
        var first = new PlayerRef("first", corridor.Id, 4, new System.Numerics.Vector3(1f, 0f, 2f));
        var second = new PlayerRef("second", corridor.Id, 4, new System.Numerics.Vector3(-1f, 0f, 2f));
        var service = new ElevatorService(world, generator);

        int result = service.MoveDown(corridor.ElevatorId, new[] { first, second });

        Assert.Equal(3, result);
        Assert.All(new[] { first, second }, player =>
        {
            Assert.Equal(3, player.CurrentFloor);
            Assert.Equal(world.Floors[3].Id, player.CurrentSectionId);
        });
        Assert.Equal(new System.Numerics.Vector3(1f, 0f, 2f), first.LocalPosition);
        Assert.Equal(new System.Numerics.Vector3(-1f, 0f, 2f), second.LocalPosition);
    }

    [Fact]
    public void MixedSourceGroupIsRejectedWithoutPartialMove()
    {
        var world = new WorldGraph(9UL, 4);
        var generator = new WorldGenerator();
        CorridorNode corridor = generator.EnsureFloor(world, 4);
        CorridorNode other = generator.EnsureFloor(world, 3);
        var inside = new PlayerRef("inside", corridor.Id, 4, System.Numerics.Vector3.Zero);
        var outside = new PlayerRef("outside", other.Id, 3, System.Numerics.Vector3.Zero);
        var service = new ElevatorService(world, generator);

        Assert.Throws<InvalidOperationException>(() => service.MoveDown(corridor.ElevatorId, new[] { inside, outside }));
        Assert.Equal(4, inside.CurrentFloor);
        Assert.Equal(corridor.Id, inside.CurrentSectionId);
        Assert.Equal(ElevatorState.Idle, corridor.Elevator.State);
    }

    [Fact]
    public void PlayerLeftBehindStillMovesOnlyOneFloor()
    {
        ElevatorFixture fixture = CreateFixture(startFloor: 10, sourceFloor: 10);
        var leftBehind = new PlayerRef("late", fixture.Corridor.Id, 10, System.Numerics.Vector3.Zero);

        fixture.Service.MoveDown(fixture.Corridor.ElevatorId, new[] { fixture.Player });
        fixture.Service.Update(ElevatorService.RideDuration);

        Assert.Equal(9, fixture.Service.MoveDown(fixture.Corridor.ElevatorId, new[] { leftBehind }));
    }

    [Fact]
    public void SimultaneousRequestsDoNotSkipAFloor()
    {
        ElevatorFixture fixture = CreateFixture(startFloor: 10, sourceFloor: 10);
        fixture.Service.MoveDown(fixture.Corridor.ElevatorId, new[] { fixture.Player });
        string arrivalElevatorId = fixture.World.Floors[9].ElevatorId;

        Assert.Throws<InvalidOperationException>(() =>
            fixture.Service.MoveDown(arrivalElevatorId, new[] { fixture.Player }));
        Assert.Equal(2, fixture.Service.Update(ElevatorService.RideDuration).Count);
        Assert.Equal(8, fixture.Service.MoveDown(arrivalElevatorId, new[] { fixture.Player }));
    }

    private static ElevatorFixture CreateFixture(int startFloor, int sourceFloor)
    {
        var world = new WorldGraph(42UL, startFloor);
        var generator = new WorldGenerator();
        CorridorNode corridor = generator.EnsureFloor(world, sourceFloor);
        var player = new PlayerRef("player", corridor.Id, sourceFloor, new System.Numerics.Vector3(1f, 0f, 0f));
        var service = new ElevatorService(world, generator);
        return new ElevatorFixture(world, corridor, player, service);
    }

    private sealed record ElevatorFixture(
        WorldGraph World,
        CorridorNode Corridor,
        PlayerRef Player,
        ElevatorService Service);
}
