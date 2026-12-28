using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Items;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class GrenadeServiceTests
{
    private const float Step = 0.05f;
    private static readonly GameBalanceConfig Balance = new();
    private readonly CorridorNode _corridor;
    private readonly GrenadeService _grenades;

    public GrenadeServiceTests()
    {
        var world = new WorldGraph(7UL, 10);
        _corridor = new WorldGenerator().EnsureFloor(world, 10);
        _grenades = new GrenadeService(world, Balance);
    }

    [Fact]
    public void ThrownGrenadeStopsAtAWallAndExplodesByItself()
    {
        Grenade along = _grenades.Throw(_corridor.Id, Vector3.Zero, 0f);
        Assert.Equal(-Balance.GrenadeThrowDistance, along.Position.Z, 0.15f);
        Grenade across = _grenades.Throw(_corridor.Id, Vector3.Zero, MathF.PI / 2f);
        Assert.InRange(across.Position.X, -1.61f, -1.4f);

        Assert.Empty(Advance(Balance.GrenadeFuseSeconds - 0.1f));
        Assert.Equal(2, Advance(0.2f).Count(grenade => grenade.State == GrenadeState.Exploded));
        Assert.Empty(_grenades.In(_corridor.Id));
    }

    [Fact]
    public void TrapWaitsForAnybodyAfterArming()
    {
        Grenade trap = _grenades.SetTrap(_corridor.Id, Vector3.Zero, 0f);
        var owner = new GrenadeTarget("owner", _corridor.Id, trap.Position);
        Assert.True(trap.Position.Length() > Balance.TrapTriggerDistance);
        Assert.Equal(GrenadeState.Armed, Assert.Single(Advance(Balance.TrapArmingSeconds + 0.1f)).State);

        var elsewhere = new GrenadeTarget("other", "apartment", trap.Position);
        var passing = new GrenadeTarget("near", _corridor.Id, trap.Position + new Vector3(0f, 0f, 1f));
        Assert.Empty(Advance(5f, elsewhere, passing));
        Assert.Equal(GrenadeState.Exploded, Assert.Single(Advance(Step, owner)).State);
        Assert.True(_grenades.IsHit(trap, passing));
        Assert.False(_grenades.IsHit(trap, elsewhere));
        Assert.False(_grenades.IsHit(trap, passing with { Position = trap.Position + new Vector3(0f, 0f, 5.5f) }));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(5, true)]
    [InlineData(9, false)]
    [InlineData(1, false)]
    public void TraderSitsOnEveryFifthFloor(int floor, bool expected)
    {
        var world = new WorldGraph(7UL, 10);
        CorridorNode corridor = new WorldGenerator().EnsureFloor(world, floor);
        Assert.Equal(expected, Trader.IsWithinReach(corridor, new Vector3(0.5f, 0f, -15f)));
        Assert.False(Trader.IsWithinReach(corridor, Vector3.Zero));
    }

    private List<Grenade> Advance(float seconds, params GrenadeTarget[] targets)
    {
        var changed = new List<Grenade>();
        for (float time = Step / 2f; time < seconds; time += Step)
        {
            changed.AddRange(_grenades.Update(Step, targets));
        }

        return changed;
    }
}
