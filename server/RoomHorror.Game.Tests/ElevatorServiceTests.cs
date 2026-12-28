using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Elevator;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Monsters;
using RoomHorror.Game.Movement;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class ElevatorServiceTests
{
    private readonly WorldGraph _world = new(42UL, 3);
    private readonly WorldGenerator _generator = new();
    private readonly ElevatorService _service;

    public ElevatorServiceTests() => _service = new ElevatorService(_world, _generator);

    [Theory]
    [InlineData(3, ElevatorDirection.Down, 2)]
    [InlineData(2, ElevatorDirection.Up, 3)]
    public void RideGoesExactlyOneFloorBehindClosedDoors(int floor, ElevatorDirection direction, int expected)
    {
        CorridorNode source = _generator.EnsureFloor(_world, floor);
        ElevatorRide ride = _service.Start(source.ElevatorId, direction, usesFuse: true);

        Assert.Equal(expected, ride.Target.FloorNumber);
        Assert.True(ride.UsesFuse);
        Assert.Equal([ElevatorState.Moving, ElevatorState.Moving], [source.Elevator.State, ride.Target.Elevator.State]);

        TimeSpan untilChange = ElevatorService.FloorChangeTime;
        Assert.Empty(_service.Update(untilChange - TimeSpan.FromMilliseconds(50)));
        Assert.Equal(ElevatorRideEvent.FloorChanged, Assert.Single(_service.Update(TimeSpan.FromMilliseconds(50))).Event);
        Assert.Equal(ElevatorState.Moving, ride.Target.Elevator.State);
        Assert.Equal(
            ElevatorRideEvent.Arrived, Assert.Single(_service.Update(ElevatorService.RideDuration - untilChange)).Event);
        Assert.Equal([ElevatorState.Idle, ElevatorState.Idle], [source.Elevator.State, ride.Target.Elevator.State]);
    }

    [Theory]
    [InlineData(3, ElevatorDirection.Up)]
    [InlineData(1, ElevatorDirection.Down)]
    public void EndsOfTheShaftAreRejected(int floor, ElevatorDirection direction)
    {
        CorridorNode source = _generator.EnsureFloor(_world, floor);
        Assert.Throws<InvalidOperationException>(() => _service.Start(source.ElevatorId, direction, false));
        Assert.Equal(ElevatorState.Idle, source.Elevator.State);
    }

    [Fact]
    public void BothStopsAreBusyDuringARide()
    {
        CorridorNode source = _generator.EnsureFloor(_world, 3);
        ElevatorRide ride = _service.Start(source.ElevatorId, ElevatorDirection.Down, false);

        Assert.Throws<InvalidOperationException>(() => _service.Start(source.ElevatorId, ElevatorDirection.Down, false));
        Assert.Throws<InvalidOperationException>(() => _service.Start(ride.Target.ElevatorId, ElevatorDirection.Down, false));
        CorridorNode ground = _generator.EnsureFloor(_world, 1);
        Assert.Throws<InvalidOperationException>(() => _service.Start(ground.ElevatorId, ElevatorDirection.Up, false));

        _service.Update(ElevatorService.RideDuration);
        Assert.Equal(1, _service.Start(ride.Target.ElevatorId, ElevatorDirection.Down, false).Target.FloorNumber);
    }

    [Fact]
    public void ClosedDoorsStopEveryone()
    {
        var balance = new GameBalanceConfig();
        foreach ((float from, float yaw) in new[] { (-16f, 0f), (-18f, MathF.PI) })
        {
            Assert.True(Walk(isClosed: false) is < -17.5f or > -16.5f);
            float stopped = Walk(isClosed: true);
            Assert.True(from > -17f ? stopped >= -16.61f : stopped <= -17.39f, $"{from} -> {stopped}");

            float Walk(bool isClosed)
            {
                var state = new MovementState(new Vector3(0f, 0f, from), 100f, false);
                for (int step = 0; step < 14; step++)
                {
                    state = MovementSimulator.Step(
                        SectionType.Corridor, [], state, yaw, new MovementIntent(1f, 0f, false), balance, out _, isClosed);
                }

                return state.Position.Z;
            }
        }
    }

    [Fact]
    public void NobodyIsCaughtThroughClosedDoors()
    {
        var condition = new MonsterCondition(new GameBalanceConfig());
        var human = new HumanPresence("h", "corridor:3", new Vector3(0f, 0f, -17.45f), 0f, 0f, false, false);
        Assert.False(IsCaught(human with { IsCabinClosed = true }, monsterZ: -16.6f));
        Assert.True(IsCaught(human with { IsCabinClosed = true }, monsterZ: -18.2f));
        Assert.True(IsCaught(human, monsterZ: -16.6f));

        bool IsCaught(HumanPresence target, float monsterZ) => Enumerable.Range(0, 200).Any(_ => condition.Update(
            0.05f, "corridor:3", new Vector3(0f, 0f, monsterZ), monsterZ > target.Position.Z ? 0f : MathF.PI, [target]) == "h");
    }
}
