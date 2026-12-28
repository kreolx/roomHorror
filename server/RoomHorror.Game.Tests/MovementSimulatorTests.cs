using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Doors;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Movement;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class MovementSimulatorTests
{
    private static readonly GameBalanceConfig Balance = new();
    private static readonly DoorEndpoint[] NoDoors = [];

    [Theory]
    [InlineData(0f)]
    [InlineData(0.7f)]
    [InlineData(1.9f)]
    [InlineData(3.6f)]
    [InlineData(5.1f)]
    public void WallsStopThePlayer(float yaw)
    {
        foreach (SectionType section in Enum.GetValues<SectionType>())
        {
            MovementState state = Walk(section, NoDoors, new Vector3(0f, 0f, 0.3f), yaw, 400, out _);
            Assert.True(SectionGeometry.IsWalkable(section, NoDoors, state.Position), $"{section}: {state.Position}");
        }
    }

    [Fact]
    public void ElevatorCabinIsReachableOnlyThroughItsOpening()
    {
        MovementState inside = Walk(SectionType.Corridor, NoDoors, new Vector3(0f, 0f, -14f), 0f, 100, out _);
        Assert.True(SectionGeometry.IsInsideElevator(SectionType.Corridor, inside.Position));

        MovementState beside = Walk(SectionType.Corridor, NoDoors, new Vector3(1.5f, 0f, -14f), 0f, 100, out _);
        Assert.False(SectionGeometry.IsInsideElevator(SectionType.Corridor, beside.Position));
    }

    [Fact]
    public void ClosedDoorStopsAndHeldDoorLetsThrough()
    {
        var world = new WorldGraph(5UL, 3);
        var generator = new WorldGenerator();
        CorridorNode corridor = generator.EnsureFloor(world, 3);
        DoorEndpoint[] doors = corridor.DoorEndpointIds.Select(id => world.Endpoints[id]).ToArray();
        DoorEndpoint door = doors.First(candidate => candidate.LinkId is null && candidate.LocalTransform.LocalPosition.X < 0f);
        var start = new Vector3(0f, 0f, door.LocalTransform.LocalPosition.Z);
        const float FacingLeft = MathF.PI / 2f;

        MovementState stopped = Walk(SectionType.Corridor, doors, start, FacingLeft, 60, out DoorEndpoint? crossed);
        Assert.Null(crossed);
        Assert.InRange(stopped.Position.X, -1.62f, -1.5f);

        var machine = new DoorStateMachine(world, generator);
        machine.Interact(door.Id, DoorInteraction.Open);
        machine.OnAnimationCompleted(door.Id);
        machine.SetHold(door.Id, true);
        machine.Interact(door.Id, DoorInteraction.Close);
        Assert.Equal(DoorState.Blocked, door.State);

        Walk(SectionType.Corridor, doors, start, FacingLeft, 60, out crossed);
        Assert.Same(door, crossed);
    }

    [Fact]
    public void SprintIsLimitedByStamina()
    {
        var state = new MovementState(new Vector3(0f, 0f, 16f), Balance.StaminaMax, false);
        float distance = 0f;
        int steps = (int)(Balance.StaminaMax / Balance.StaminaDrainPerSecond / MovementSimulator.StepSeconds) + 10;
        for (int index = 0; index < steps; index++)
        {
            Vector3 before = state.Position;
            state = MovementSimulator.Step(
                SectionType.Corridor, NoDoors, state, 0f, new MovementIntent(1f, 0f, true), Balance, out _);
            distance = Vector3.Distance(before, state.Position);
        }

        Assert.True(state.SprintExhausted);
        Assert.Equal(Balance.WalkSpeed * MovementSimulator.StepSeconds, distance, 3);
    }

    private static MovementState Walk(
        SectionType section, DoorEndpoint[] doors, Vector3 start, float yaw, int steps, out DoorEndpoint? crossed)
    {
        var state = new MovementState(start, Balance.StaminaMax, false);
        crossed = null;
        for (int index = 0; index < steps && crossed is null; index++)
        {
            state = MovementSimulator.Step(section, doors, state, yaw, new MovementIntent(1f, 0f, false), Balance, out crossed);
        }

        return state;
    }
}
