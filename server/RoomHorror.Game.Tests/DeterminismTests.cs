using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class DeterminismTests
{
    [Fact]
    public void SameSeedAndResolveSequenceProduceIdenticalSectionAndLinkGraphs()
    {
        var config = new WorldGenerationConfig
        {
            MinEscapeDepth = 0,
            MaxEscapeDepth = 3,
            LoopChance = 0.65d,
        };
        var firstWorld = new WorldGraph(987654321UL, 6);
        var secondWorld = new WorldGraph(987654321UL, 6);
        var firstGenerator = new WorldGenerator(config);
        var secondGenerator = new WorldGenerator(config);
        firstGenerator.EnsureFloor(firstWorld, 6);
        secondGenerator.EnsureFloor(secondWorld, 6);

        for (int step = 0; step < 16; step++)
        {
            DoorEndpoint[] available = firstWorld.Endpoints.Values
                .Where(endpoint => endpoint.LinkId is null &&
                    endpoint.Purpose is DoorPurpose.AnomalousEntry or DoorPurpose.EscapeRoute or DoorPurpose.BranchOrLoop)
                .OrderBy(endpoint => endpoint.Id, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(available);
            DoorEndpoint firstEndpoint = available[(step * 7 + 3) % available.Length];
            DoorEndpoint secondEndpoint = secondWorld.Endpoints[firstEndpoint.Id];

            DoorLink firstLink = firstGenerator.ResolveDoor(firstWorld, firstEndpoint);
            DoorLink secondLink = secondGenerator.ResolveDoor(secondWorld, secondEndpoint);
            Assert.Equal(firstLink.Id, secondLink.Id);
        }

        Assert.Equal(
            firstWorld.Sections.Keys.OrderBy(id => id, StringComparer.Ordinal),
            secondWorld.Sections.Keys.OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(
            firstWorld.Links.Values.Select(SnapshotLink).OrderBy(link => link.Id, StringComparer.Ordinal),
            secondWorld.Links.Values.Select(SnapshotLink).OrderBy(link => link.Id, StringComparer.Ordinal));
        Assert.Equal(
            firstWorld.Endpoints.Values.Select(SnapshotEndpoint).OrderBy(endpoint => endpoint.Id, StringComparer.Ordinal),
            secondWorld.Endpoints.Values.Select(SnapshotEndpoint).OrderBy(endpoint => endpoint.Id, StringComparer.Ordinal));
    }

    [Fact]
    public void GenerationVersionIsPartOfStableIdentity()
    {
        var firstWorld = new WorldGraph(55UL, 4);
        var secondWorld = new WorldGraph(55UL, 4);
        var first = new WorldGenerator(new WorldGenerationConfig { GenerationVersion = 1 });
        var second = new WorldGenerator(new WorldGenerationConfig { GenerationVersion = 2 });

        CorridorNode firstCorridor = first.EnsureFloor(firstWorld, 4);
        CorridorNode secondCorridor = second.EnsureFloor(secondWorld, 4);
        DoorEndpoint firstDoor = firstCorridor.DoorEndpointIds.Select(id => firstWorld.Endpoints[id]).First(endpoint => endpoint.LinkId is null);
        DoorEndpoint secondDoor = secondWorld.Endpoints[firstDoor.Id];

        DoorLink firstLink = first.ResolveDoor(firstWorld, firstDoor);
        DoorLink secondLink = second.ResolveDoor(secondWorld, secondDoor);

        Assert.NotEqual(firstLink.Id, secondLink.Id);
    }

    private static (string Id, string A, string B, LinkKind Kind, int Revision) SnapshotLink(DoorLink link) =>
        (link.Id, link.EndpointAId, link.EndpointBId, link.Kind, link.Revision);

    private static (string Id, string? LinkId, DoorPurpose Purpose, DoorState State, int Revision, int ResolutionVersion)
        SnapshotEndpoint(DoorEndpoint endpoint) =>
        (endpoint.Id, endpoint.LinkId, endpoint.Purpose, endpoint.State, endpoint.Revision, endpoint.ResolutionVersion);
}
