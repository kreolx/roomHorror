using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class WorldGeneratorTests
{
    [Fact]
    public void EnsureFloorCreatesTwentySlotsAndOneStableDistantLoop()
    {
        var world = new WorldGraph(100UL, 5);
        var generator = new WorldGenerator();

        CorridorNode corridor = generator.EnsureFloor(world, 5);

        Assert.Equal(20, corridor.DoorEndpointIds.Count);
        Assert.Equal(10, corridor.DoorEndpointIds.Take(10).Count());
        DoorEndpoint[] loopEndpoints = corridor.DoorEndpointIds.Select(id => world.Endpoints[id])
            .Where(endpoint => endpoint.Purpose == DoorPurpose.CorridorLoop).ToArray();
        Assert.Equal(2, loopEndpoints.Length);
        Assert.Equal(18, corridor.DoorEndpointIds.Select(id => world.Endpoints[id])
            .Count(endpoint => endpoint.Purpose == DoorPurpose.AnomalousEntry && endpoint.LinkId is null));
        Assert.Equal(loopEndpoints[0].LinkId, loopEndpoints[1].LinkId);
        Assert.Equal(LinkKind.CorridorLoop, world.Links[loopEndpoints[0].LinkId!].Kind);
        Assert.All(loopEndpoints, endpoint => Assert.Equal(corridor.Id, endpoint.SectionId));
        Assert.False(corridor.Elevator.CanGoUp);
        Assert.True(corridor.Elevator.CanGoDown);
        Assert.False(corridor.HasStreetExit);
        Assert.Same(corridor, generator.EnsureFloor(world, 5));
    }

    [Fact]
    public void EveryGeneratedApartmentHasFiniteStableEscapePathForFiveHundredSeeds()
    {
        var config = new WorldGenerationConfig { LoopChance = 0.5d };

        for (ulong seed = 0; seed < 500; seed++)
        {
            var world = new WorldGraph(seed, 12);
            var generator = new WorldGenerator(config);
            CorridorNode corridor = generator.EnsureFloor(world, 12);
            DoorEndpoint entrance = corridor.DoorEndpointIds.Select(id => world.Endpoints[id])
                .First(endpoint => endpoint.LinkId is null);
            DoorLink rootLink = generator.ResolveDoor(world, entrance);
            var root = (ApartmentNode)world.Sections[world.GetOtherEndpoint(rootLink, entrance.Id).SectionId];

            // Add an optional child as well, so the property covers more than a single linear chain per seed.
            DoorEndpoint rootBranch = world.Endpoints[root.DoorEndpointIds[root.BranchSlotIndex]];
            generator.ResolveDoor(world, rootBranch);

            var verified = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                ApartmentNode? apartment = world.Sections.Values.OfType<ApartmentNode>()
                    .FirstOrDefault(candidate => !verified.Contains(candidate.Id));
                if (apartment is null)
                {
                    break;
                }

                AssertStableEscapePath(world, generator, apartment);
                verified.Add(apartment.Id);
            }

            Assert.True(verified.Count >= 2, $"Seed {seed} did not generate the expected apartment branch.");
        }
    }

    [Fact]
    public void FullCorridorUsesShortestExistingProvenStablePath()
    {
        var config = new WorldGenerationConfig
        {
            CorridorDoorCount = 4,
            CorridorDoorsPerSide = 2,
            MinEscapeDepth = 0,
            MaxEscapeDepth = 0,
            LoopChance = 0d,
        };
        var world = new WorldGraph(88UL, 3);
        var generator = new WorldGenerator(config);
        CorridorNode corridor = generator.EnsureFloor(world, 3);
        DoorEndpoint rootEntrance = corridor.DoorEndpointIds.Select(id => world.Endpoints[id])
            .First(endpoint => endpoint.LinkId is null);
        DoorLink rootLink = generator.ResolveDoor(world, rootEntrance);
        var root = (ApartmentNode)world.Sections[world.GetOtherEndpoint(rootLink, rootEntrance.Id).SectionId];
        DoorEndpoint rootEscape = world.Endpoints[root.DoorEndpointIds[root.EscapeSlotIndex]];
        generator.ResolveDoor(world, rootEscape);
        AssertStableEscapePath(world, generator, root);

        ApartmentNode orphan = generator.CreateApartment(world, 3, "independent-depth-zero", 0);
        DoorEndpoint orphanEscape = world.Endpoints[orphan.DoorEndpointIds[orphan.EscapeSlotIndex]];
        DoorLink fallback = generator.ResolveDoor(world, orphanEscape);

        Assert.Equal(LinkKind.Fixed, fallback.Kind);
        Assert.Equal(root.Id, world.Sections[world.GetOtherEndpoint(fallback, orphanEscape.Id).SectionId].Id);
        AssertStableEscapePath(world, generator, orphan);
    }

    [Fact]
    public void FullCorridorWithoutProvenTargetThrowsInvariantViolation()
    {
        var config = new WorldGenerationConfig
        {
            CorridorDoorCount = 2,
            CorridorDoorsPerSide = 1,
            MinEscapeDepth = 0,
            MaxEscapeDepth = 0,
        };
        var world = new WorldGraph(89UL, 3);
        var generator = new WorldGenerator(config);
        ApartmentNode orphan = generator.CreateApartment(world, 3, "no-proven-target", 0);
        DoorEndpoint escape = world.Endpoints[orphan.DoorEndpointIds[orphan.EscapeSlotIndex]];

        Assert.Throws<GenerationInvariantViolation>(() => generator.ResolveDoor(world, escape));
        Assert.Null(escape.LinkId);
    }

    private static void AssertStableEscapePath(WorldGraph world, WorldGenerator generator, ApartmentNode start)
    {
        ApartmentNode current = start;
        var visited = new HashSet<string>(StringComparer.Ordinal);

        for (int step = 0; step < 128; step++)
        {
            Assert.True(visited.Add(current.Id), $"Stable escape route contains a cycle at '{current.Id}'.");
            DoorEndpoint escape = world.Endpoints[current.DoorEndpointIds[current.EscapeSlotIndex]];
            DoorLink link = generator.ResolveDoor(world, escape);
            Assert.Equal(LinkKind.Fixed, link.Kind);
            DoorEndpoint next = world.GetOtherEndpoint(link, escape.Id);
            SectionNode nextSection = world.Sections[next.SectionId];

            if (nextSection is CorridorNode)
            {
                return;
            }

            current = Assert.IsType<ApartmentNode>(nextSection);
        }

        Assert.Fail($"Apartment '{start.Id}' did not reach a corridor within 128 stable links.");
    }
}
