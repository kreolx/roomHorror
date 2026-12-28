using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Items;
using RoomHorror.Game.Movement;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class CrateServiceTests
{
    private static readonly GameBalanceConfig Balance = new() { ApartmentCratesMin = 5, ApartmentCratesMax = 5, CorridorCratesMin = 6, CorridorCratesMax = 6 };

    [Fact]
    public void EveryPlaceCanBeReachedAndDoesNotBlockAnyone()
    {
        var world = new WorldGraph(7, 5);
        var generator = new WorldGenerator();
        SectionNode[] sections = [generator.EnsureFloor(world, 5), generator.CreateApartment(world, 5, "test", 2)];
        var crates = new CrateService(world, Balance);
        foreach (SectionNode section in sections)
        {
            Assert.Equal(section.SectionType == SectionType.Corridor ? 6 : 5, crates.In(section).Count);
            foreach (Crate crate in crates.In(section))
            {
                bool isReachable = false;
                for (float x = -2f; x <= 2f; x += 0.1f)
                {
                    for (float z = crate.Position.Z - 1.6f; z <= crate.Position.Z + 1.6f; z += 0.1f)
                    {
                        var standing = new Vector3(x, 0f, z);
                        isReachable |= SectionGeometry.IsWalkable(section.SectionType, [], standing) &&
                            Vector3.Distance(standing, crate.Position) < 1.3f &&
                            crates.FindWithinReach(crate.Id, section, standing) == crate;
                    }
                }

                Assert.True(isReachable, $"{section.SectionType} {crate.Position}");
                Assert.All(section.DoorEndpointIds, id =>
                    Assert.True(Vector3.Distance(world.Endpoints[id].LocalTransform.LocalPosition, crate.Position) > 1f));
            }
        }
    }

    [Fact]
    public void ContentsDependOnlyOnTheSeedAndFollowTheTable()
    {
        var counts = new Dictionary<CrateLoot, int>();
        for (ulong seed = 0; seed < 400; seed++)
        {
            Crate[] first = Scatter(seed);
            Assert.Equal(first, Scatter(seed));
            foreach (Crate crate in first)
            {
                counts[crate.Loot] = counts.GetValueOrDefault(crate.Loot) + 1;
            }
        }

        double total = counts.Values.Sum();
        Assert.InRange(counts[CrateLoot.Battery] / total, 0.5, 0.6);
        Assert.InRange(counts[CrateLoot.Water] / total, 0.29, 0.39);

        static Crate[] Scatter(ulong seed)
        {
            var world = new WorldGraph(seed, 5);
            return [.. new CrateService(world, Balance).In(new WorldGenerator().EnsureFloor(world, 5))];
        }
    }
}
