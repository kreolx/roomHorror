using System.Numerics;
using RoomHorror.Game.Core;
using RoomHorror.Game.Doors;
using RoomHorror.Game.Generation;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class DoorStateMachineTests
{
    [Fact]
    public void OpenInteractionAndAnimationReachOpen()
    {
        DoorFixture fixture = CreateFixture();
        DoorStateMachine fsm = fixture.StateMachine;

        Assert.True(fsm.Interact(fixture.Door.Id, DoorInteraction.Open));
        Assert.Equal(DoorState.Opening, fixture.Door.State);
        Assert.True(fsm.OnAnimationCompleted(fixture.Door.Id));

        Assert.Equal(DoorState.Open, fixture.Door.State);
        Assert.Equal(fixture.Link.Id, fixture.Door.LinkId);
    }

    [Fact]
    public void OpenDoorStartsAutoCloseAfterExactlyFifteenSeconds()
    {
        DoorFixture fixture = CreateFixture();
        Open(fixture.StateMachine, fixture.Door);

        fixture.StateMachine.Update(14.999d);
        Assert.Equal(DoorState.Open, fixture.Door.State);
        fixture.StateMachine.Update(0.001d);

        Assert.Equal(DoorState.Closing, fixture.Door.State);
        Assert.Equal(fixture.Link.Id, fixture.Door.LinkId);
    }

    [Fact]
    public void BodyInDoorwayBlocksAndClearingItResumesClosing()
    {
        var bodies = new List<BlockingBody>();
        DoorFixture fixture = CreateFixture(bodies);
        Open(fixture.StateMachine, fixture.Door);
        bodies.Add(new BlockingBody(
            fixture.Door.SectionId,
            fixture.Door.LocalTransform.LocalPosition,
            radius: 0.4f,
            height: 1.8f));

        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Close);
        Assert.Equal(DoorState.Blocked, fixture.Door.State);
        fixture.StateMachine.OnAnimationCompleted(fixture.Door.Id);
        Assert.Equal(DoorState.Blocked, fixture.Door.State);

        bodies.Clear();
        fixture.StateMachine.Update(0d);
        Assert.Equal(DoorState.Closing, fixture.Door.State);
        fixture.StateMachine.OnAnimationCompleted(fixture.Door.Id);
        Assert.Equal(DoorState.Closed, fixture.Door.State);
    }

    [Fact]
    public void HoldPreventsCloseUntilReleased()
    {
        DoorFixture fixture = CreateFixture();
        Open(fixture.StateMachine, fixture.Door);

        Assert.True(fixture.StateMachine.SetHold(fixture.Door.Id, true));
        fixture.StateMachine.Update(15d);
        Assert.Equal(DoorState.Blocked, fixture.Door.State);
        fixture.StateMachine.Update(60d);
        Assert.Equal(DoorState.Blocked, fixture.Door.State);

        Assert.True(fixture.StateMachine.SetHold(fixture.Door.Id, false));
        Assert.Equal(DoorState.Closing, fixture.Door.State);
        fixture.StateMachine.OnAnimationCompleted(fixture.Door.Id);
        Assert.Equal(DoorState.Closed, fixture.Door.State);
    }

    [Fact]
    public void ReopenDuringClosingKeepsTheSameLinkWithoutReassignment()
    {
        DoorFixture fixture = CreateFixture();
        Open(fixture.StateMachine, fixture.Door);
        string originalLinkId = fixture.Link.Id;
        string originalTargetId = fixture.OtherDoor.Id;
        int originalResolutionVersion = fixture.Door.ResolutionVersion;

        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Close);
        Assert.Equal(DoorState.Closing, fixture.Door.State);
        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Open);
        fixture.StateMachine.OnAnimationCompleted(fixture.Door.Id);

        Assert.Equal(DoorState.Open, fixture.Door.State);
        Assert.Equal(originalLinkId, fixture.Door.LinkId);
        Assert.Equal(originalTargetId, fixture.World.GetOtherEndpoint(fixture.World.Links[originalLinkId], fixture.Door.Id).Id);
        Assert.Equal(originalResolutionVersion, fixture.Door.ResolutionVersion);
        Assert.True(fixture.World.Links.ContainsKey(originalLinkId));
    }

    [Fact]
    public void DuplicateCloseCommitEventsReassignExactlyOnce()
    {
        DoorFixture fixture = CreateFixture();
        Open(fixture.StateMachine, fixture.Door);
        string oldLinkId = fixture.Link.Id;
        int initialLinkCount = fixture.World.Links.Count;

        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Close);
        Assert.True(fixture.StateMachine.OnAnimationCompleted(fixture.Door.Id));
        Assert.Equal(DoorState.Closed, fixture.Door.State);
        Assert.False(fixture.World.Links.ContainsKey(oldLinkId));
        Assert.Equal(initialLinkCount - 1, fixture.World.Links.Count);
        Assert.Null(fixture.Door.LinkId);
        Assert.Null(fixture.OtherDoor.LinkId);
        Assert.Equal(1, fixture.Door.ResolutionVersion);
        Assert.Equal(1, fixture.OtherDoor.ResolutionVersion);

        int doorRevision = fixture.Door.Revision;
        int otherRevision = fixture.OtherDoor.Revision;
        int linkCount = fixture.World.Links.Count;
        Assert.False(fixture.StateMachine.OnAnimationCompleted(fixture.Door.Id));
        Assert.False(fixture.StateMachine.CommitClosed(fixture.Door.Id));
        Assert.False(fixture.StateMachine.CommitClosed(fixture.OtherDoor.Id));

        Assert.Equal(linkCount, fixture.World.Links.Count);
        Assert.Equal(doorRevision, fixture.Door.Revision);
        Assert.Equal(otherRevision, fixture.OtherDoor.Revision);
        Assert.Equal(1, fixture.Door.ResolutionVersion);
        Assert.Equal(1, fixture.OtherDoor.ResolutionVersion);
    }

    [Fact]
    public void StableCorridorLoopIsNotReassignedOnClose()
    {
        var world = new WorldGraph(77UL, 4);
        var generator = new WorldGenerator();
        CorridorNode corridor = generator.EnsureFloor(world, 4);
        DoorEndpoint door = corridor.DoorEndpointIds.Select(id => world.Endpoints[id]).First(endpoint => endpoint.LinkId is not null);
        string stableLinkId = door.LinkId!;
        var fsm = new DoorStateMachine(world, generator);

        Open(fsm, door);
        fsm.Interact(door.Id, DoorInteraction.Close);
        fsm.OnAnimationCompleted(door.Id);

        Assert.Equal(DoorState.Closed, door.State);
        Assert.Equal(stableLinkId, door.LinkId);
        Assert.Equal(LinkKind.CorridorLoop, world.Links[stableLinkId].Kind);
    }

    [Fact]
    public void ServerUpdateCompletesAnimationsAndCloseCommitWithoutCallbacks()
    {
        DoorFixture fixture = CreateFixture();
        string oldLinkId = fixture.Link.Id;

        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Open);
        fixture.StateMachine.Update(0.5d);
        Assert.Equal(DoorState.Open, fixture.Door.State);
        fixture.StateMachine.Update(15d);
        Assert.Equal(DoorState.Closing, fixture.Door.State);
        fixture.StateMachine.Update(0.5d);

        Assert.Equal(DoorState.Closed, fixture.Door.State);
        Assert.Null(fixture.Door.LinkId);
        Assert.False(fixture.World.Links.ContainsKey(oldLinkId));
    }

    [Fact]
    public void BodyOutsideDoorwayDoesNotBlock()
    {
        DoorFixture fixture = CreateFixture();
        var body = new BlockingBody(
            fixture.Door.SectionId,
            fixture.Door.LocalTransform.LocalPosition + new Vector3(5f, 0f, 0f),
            0.4f,
            1.8f);

        Assert.False(fixture.StateMachine.IsBodyBlockingDoorway(body, fixture.Door));
    }

    [Fact]
    public void BothSidesOfADoorShareStateTimerAndHold()
    {
        DoorFixture fixture = CreateFixture();
        Open(fixture.StateMachine, fixture.Door);
        Assert.Equal(DoorState.Open, fixture.OtherDoor.State);

        // Holding one side must keep the other side from closing and breaking the link.
        fixture.StateMachine.SetHold(fixture.OtherDoor.Id, true);
        fixture.StateMachine.Update(15d);
        fixture.StateMachine.Update(5d);

        Assert.Equal(DoorState.Blocked, fixture.Door.State);
        Assert.Equal(DoorState.Blocked, fixture.OtherDoor.State);
        Assert.Equal(fixture.Link.Id, fixture.Door.LinkId);
    }

    [Fact]
    public void BodyOnTheOtherSideBlocksClosing()
    {
        var bodies = new List<BlockingBody>();
        DoorFixture fixture = CreateFixture(bodies);
        Open(fixture.StateMachine, fixture.Door);
        bodies.Add(new BlockingBody(
            fixture.OtherDoor.SectionId, fixture.OtherDoor.LocalTransform.LocalPosition, 0.3f, 1.8f));

        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Close);

        Assert.Equal(DoorState.Blocked, fixture.Door.State);
    }

    [Theory]
    [InlineData(0.3f, 0.6f, true)] // close to the door plane, near the frame
    [InlineData(0.7f, 0f, false)] // a step into the room, right in front of the door
    public void DoorwayIsShallowAndWide(float intoRoom, float alongWall, bool blocks)
    {
        DoorFixture fixture = CreateFixture();
        Vector3 offset = Vector3.Transform(new Vector3(intoRoom, 0f, alongWall), fixture.Door.LocalTransform.LocalRotation);
        var body = new BlockingBody(
            fixture.Door.SectionId, fixture.Door.LocalTransform.LocalPosition + offset, 0.3f, 1.8f);

        Assert.Equal(blocks, fixture.StateMachine.IsBodyBlockingDoorway(body, fixture.Door));
    }

    [Fact]
    public void ClosingAFloorLeavesOnlyHeldDoorsOpen()
    {
        DoorFixture fixture = CreateFixture();
        DoorEndpoint second = fixture.World.Floors[8].DoorEndpointIds
            .Select(id => fixture.World.Endpoints[id]).First(door => door.LinkId is null);
        Open(fixture.StateMachine, fixture.Door);
        fixture.StateMachine.Interact(second.Id, DoorInteraction.Open);
        fixture.StateMachine.SetHold(fixture.OtherDoor.Id, true);

        Assert.Equal(0, fixture.StateMachine.CloseFloor(7));
        Assert.Equal(2, fixture.StateMachine.CloseFloor(8));
        fixture.StateMachine.Update(0.6d);
        Assert.Equal(DoorState.Closed, second.State);
        Assert.Equal(DoorState.Blocked, fixture.Door.State);

        fixture.StateMachine.SetHold(fixture.OtherDoor.Id, false);
        fixture.StateMachine.Update(0.6d);
        Assert.Equal(DoorState.Closed, fixture.Door.State);
    }

    [Fact]
    public void BlockedDoorCanBeReopened()
    {
        DoorFixture fixture = CreateFixture();
        Open(fixture.StateMachine, fixture.Door);
        fixture.StateMachine.SetHold(fixture.Door.Id, true);
        fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Close);
        Assert.Equal(DoorState.Blocked, fixture.Door.State);

        Assert.True(fixture.StateMachine.Interact(fixture.Door.Id, DoorInteraction.Open));
        Assert.Equal(DoorState.Opening, fixture.Door.State);
        Assert.Equal(fixture.Link.Id, fixture.Door.LinkId);
    }

    private static DoorFixture CreateFixture(List<BlockingBody>? bodies = null)
    {
        var world = new WorldGraph(123456UL, 8);
        var generator = new WorldGenerator(new WorldGenerationConfig { MinEscapeDepth = 1, MaxEscapeDepth = 2 });
        CorridorNode corridor = generator.EnsureFloor(world, 8);
        DoorEndpoint door = corridor.DoorEndpointIds.Select(id => world.Endpoints[id]).First(endpoint => endpoint.LinkId is null);
        DoorLink link = generator.ResolveDoor(world, door);
        DoorEndpoint other = world.GetOtherEndpoint(link, door.Id);
        List<BlockingBody> bodyList = bodies ?? new List<BlockingBody>();
        var stateMachine = new DoorStateMachine(world, generator, () => bodyList);
        return new DoorFixture(world, stateMachine, door, other, link);
    }

    private static void Open(DoorStateMachine fsm, DoorEndpoint door)
    {
        Assert.True(fsm.Interact(door.Id, DoorInteraction.Open));
        Assert.True(fsm.OnAnimationCompleted(door.Id));
        Assert.Equal(DoorState.Open, door.State);
    }

    private sealed record DoorFixture(
        WorldGraph World,
        DoorStateMachine StateMachine,
        DoorEndpoint Door,
        DoorEndpoint OtherDoor,
        DoorLink Link);
}
