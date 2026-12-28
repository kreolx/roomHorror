using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Items;
using RoomHorror.Game.Movement;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class FuseServiceTests
{
    private static readonly GameBalanceConfig Balance = new();

    [Fact]
    public void SearchIsNeverLongerThanFourApartments()
    {
        for (ulong seed = 0; seed < 300; seed++)
        {
            var world = new WorldGraph(seed, 5);
            var generator = new WorldGenerator();
            var fuses = new FuseService(world, Balance);
            int empty = 0;
            for (int index = 0; index < 20; index++)
            {
                ApartmentNode first = generator.CreateApartment(world, 5, $"test:{index}", 2);
                fuses.Reveal(first);
                Assert.Empty(fuses.In(first.Id));
                ApartmentNode apartment = NextRoom(world, generator, first);
                fuses.Reveal(apartment);
                empty = fuses.In(apartment.Id).Count == 0 ? empty + 1 : 0;
                Assert.True(empty <= 3, $"Seed {seed}: {empty} empty apartments in a row.");
            }
        }
    }

    [Fact]
    public void RoomBehindACorridorDoorNeverHasAFuse()
    {
        for (ulong seed = 0; seed < 60; seed++)
        {
            var world = new WorldGraph(seed, 5);
            var generator = new WorldGenerator();
            var fuses = new FuseService(world, new GameBalanceConfig { FuseBaseChance = 1f });
            foreach (string id in generator.EnsureFloor(world, 5).DoorEndpointIds.ToArray())
            {
                DoorEndpoint door = world.Endpoints[id];
                DoorEndpoint other = world.GetOtherEndpoint(generator.ResolveDoor(world, door), door.Id);
                fuses.Reveal(world.Sections[other.SectionId]);
                Assert.Empty(fuses.In(other.SectionId));
            }
        }
    }

    private static ApartmentNode NextRoom(WorldGraph world, WorldGenerator generator, ApartmentNode room)
    {
        DoorEndpoint door = world.Endpoints[room.DoorEndpointIds[room.EscapeSlotIndex]];
        return (ApartmentNode)world.Sections[world.GetOtherEndpoint(generator.ResolveDoor(world, door), door.Id).SectionId];
    }

    [Fact]
    public void ApartmentIsFilledOnceAndEveryFuseIsReachable()
    {
        for (ulong seed = 0; seed < 60; seed++)
        {
            var world = new WorldGraph(seed, 5);
            var generator = new WorldGenerator();
            ApartmentNode apartment = NextRoom(world, generator, generator.CreateApartment(world, 5, "test", 2));
            var fuses = new FuseService(world, new GameBalanceConfig { FuseBaseChance = 1f });
            fuses.Reveal(apartment);
            FuseItem fuse = Assert.Single(fuses.In(apartment.Id));

            var standing = new Vector3(fuse.Position.X * 0.5f, 0f, fuse.Position.Z * 0.5f);
            Assert.True(SectionGeometry.IsWalkable(SectionType.Apartment, [], standing), $"{standing}");
            Assert.Null(fuses.Take(fuse.Id, "another-section", standing));
            Assert.NotNull(fuses.Take(fuse.Id, apartment.Id, standing));
            Assert.Null(fuses.Take(fuse.Id, apartment.Id, standing));

            fuses.Reveal(apartment);
            Assert.Empty(fuses.In(apartment.Id));
        }
    }
}
