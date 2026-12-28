using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Doors;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Monsters;
using RoomHorror.Game.Movement;
using Xunit;

namespace RoomHorror.Game.Tests;

public sealed class MonsterTests
{
    private static readonly GameBalanceConfig Balance = new() { FirstMonsterDelaySeconds = 1f };

    [Fact]
    public void MonsterKnocksEntersThroughADoorAndCatchesAStandingHuman()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var match = new MatchFixture(seed);
            HumanPresence human = match.CorridorHuman(new Vector3(0f, 0f, 1f));
            bool knocked = false;
            bool caught = false;
            for (int step = 0; step < 20 * 60 && !caught; step++)
            {
                caught = match.Advance(human).Any(item => item.HumanId == human.Id);
                knocked |= match.Director.DrainKnocks().Count > 0;
                match.AssertMonsterIsInsideTheRoom();
            }

            Assert.True(knocked, $"Seed {seed}: no knock.");
            Assert.True(caught, $"Seed {seed}: the human was not caught in a minute.");
        }
    }

    [Fact]
    public void MonsterFollowsAHumanThroughAnOpenDoor()
    {
        var match = new MatchFixture(7);
        HumanPresence human = match.CorridorHuman(new Vector3(0f, 0f, 1f));
        Monster monster = match.Director.Monsters[0];
        for (int step = 0; step < 20 * 60 && monster.State != MonsterState.Chase; step++)
        {
            match.Advance(human);
        }

        Assert.Equal(MonsterState.Chase, monster.State);
        DoorEndpoint door = match.Corridor.DoorEndpointIds.Select(id => match.World.Endpoints[id])
            .Where(candidate => candidate.State == DoorState.Closed && candidate.Purpose == DoorPurpose.AnomalousEntry)
            .MinBy(candidate => Vector3.Distance(candidate.LocalTransform.LocalPosition, human.Position))!;
        match.Doors.Interact(door.Id, DoorInteraction.Open);
        match.Doors.OnAnimationCompleted(door.Id);
        DoorEndpoint arrival = match.World.GetOtherEndpoint(match.World.Links[door.LinkId!], door.Id);
        human = human with { SectionId = arrival.SectionId, Position = SectionGeometry.ArrivalPoint(arrival) };

        bool followed = false;
        for (int step = 0; step < 20 * 8 && !followed; step++)
        {
            match.Advance(human);
            followed = monster.SectionId == arrival.SectionId;
        }

        Assert.True(followed);
    }

    [Fact]
    public void MonsterThatLostEveryoneDisappearsAndComesBack()
    {
        var match = new MatchFixture(3);
        HumanPresence human = match.CorridorHuman(new Vector3(0f, 0f, 1f));
        Monster monster = match.Director.Monsters[0];
        match.AdvanceUntil(human, () => monster.State != MonsterState.Dormant, 5);

        CorridorNode other = match.Generator.EnsureFloor(match.World, 2);
        human = human with { SectionId = other.Id };
        match.AdvanceUntil(human, () => monster.State == MonsterState.Dormant, 40);
        match.AdvanceUntil(human, () => monster.SectionId == other.Id, 60);
    }

    [Fact]
    public void LightHoldsAMonsterOnlyForAMoment()
    {
        var condition = new MonsterCondition(Balance);
        var human = new HumanPresence("h", "s", Vector3.Zero, 0f, 0f, FlashlightOn: true, IsRunning: false);

        Advance(1f, human with { Yaw = 0.4f });
        Assert.False(condition.IsBlinded);
        Advance(1f, human with { FlashlightOn = false });
        Assert.False(condition.IsBlinded);

        Advance(0.5f, human); // Its back is turned to the light; that does not matter.
        Assert.True(condition.IsBlinded);
        Advance(Balance.FreezeLingerSeconds + 0.1f, human with { FlashlightOn = false });
        Assert.False(condition.IsBlinded);

        Advance(1f, human);
        Assert.True(condition.IsBlinded);
        Advance(Balance.FreezeLimitSeconds, human);
        Assert.False(condition.IsBlinded);
        Advance(Balance.LightImmunitySeconds - 1f, human); // Its eyes have got used to the light.
        Assert.False(condition.IsBlinded);
        Assert.False(condition.IsFrightened);
        Advance(2f, human);
        Assert.True(condition.IsBlinded);

        void Advance(float seconds, HumanPresence presence) => MonsterTests.Advance(condition, seconds, presence);
    }

    [Fact]
    public void BatonParalysesAndFlashbangScares()
    {
        var condition = new MonsterCondition(Balance);
        var human = new HumanPresence("h", "s", new Vector3(0f, 0f, -5.8f), 0f, 0f, false, false);

        condition.Stun();
        Assert.Null(Advance(condition, Balance.StunSeconds - 0.2f, human));
        Assert.True(condition.IsBlinded);
        Assert.Equal("h", Advance(condition, 1f, human));

        condition = new MonsterCondition(Balance);
        condition.Stun();
        condition.Scare();
        Assert.False(condition.IsBlinded);
        Assert.Null(Advance(condition, Balance.FrightSeconds - 0.2f, human));
        Assert.True(condition.IsFrightened);
        Assert.Equal("h", Advance(condition, 1f, human));
    }

    [Fact]
    public void ScaredMonsterLeavesTheSection()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var match = new MatchFixture(seed);
            Monster monster = match.Director.Monsters[0];
            HumanPresence human = match.CorridorHuman(new Vector3(0f, 0f, 1f));
            match.AdvanceUntil(human, () => monster.SectionId == human.SectionId, 60);
            monster.Condition.Scare();
            match.AdvanceUntil(human, () => monster.SectionId != human.SectionId, (int)Balance.FrightSeconds);
        }
    }

    [Fact]
    public void ShortFlashGivesTimeToRunAway()
    {
        var match = new MatchFixture(5);
        Monster monster = match.Director.Monsters[0];
        HumanPresence human = match.CorridorHuman(new Vector3(0f, 0f, 1f));
        match.AdvanceUntil(human, () => monster.State == MonsterState.Chase &&
            Vector3.Distance(monster.Movement.Position, human.Position) < 3f, 60);

        Vector3 toMonster = monster.Movement.Position - human.Position;
        for (int step = 0; step < 10; step++)
        {
            Assert.Empty(match.Advance(human with { FlashlightOn = true, Yaw = SectionGeometry.YawTowards(toMonster) }));
        }

        // Runs to the end of the corridor on the other side of the monster's position, with the light away from it.
        float direction = toMonster.Z > 0f ? -1f : 1f;
        for (int step = 0; step < 20 * 3; step++)
        {
            float z = Math.Clamp(human.Position.Z + (direction * Balance.RunSpeed * MovementSimulator.StepSeconds), -16f, 16f);
            human = human with { Position = new Vector3(0f, 0f, z), IsRunning = true };
            Assert.Empty(match.Advance(human));
        }

        Assert.InRange(Vector3.Distance(monster.Movement.Position, human.Position), 5f, 40f);
    }

    [Theory]
    [InlineData("s", 0f, true)]
    [InlineData("other", 0f, false)] // same local coordinates in another section
    [InlineData("s", MathF.PI, false)] // behind the back
    public void CatchNeedsReachAndFacing(string humanSection, float monsterYaw, bool expected)
    {
        var condition = new MonsterCondition(Balance);
        var human = new HumanPresence("h", humanSection, new Vector3(0f, 0f, -0.9f), 0f, 0f, false, false);
        bool caught = Enumerable.Range(0, 20)
            .Any(_ => condition.Update(MovementSimulator.StepSeconds, "s", Vector3.Zero, monsterYaw, [human]) == "h");

        Assert.Equal(expected, caught);
    }

    /// <summary>Runs a condition of a monster five metres in front of the origin which looks away from it.</summary>
    private static string? Advance(MonsterCondition condition, float seconds, HumanPresence presence)
    {
        string? caught = null;
        for (float time = 0f; time < seconds; time += MovementSimulator.StepSeconds)
        {
            caught ??= condition.Update(MovementSimulator.StepSeconds, "s", new Vector3(0f, 0f, -5f), 0f, [presence]);
        }

        return caught;
    }

    private sealed class MatchFixture
    {
        public MatchFixture(ulong seed)
        {
            World = new WorldGraph(seed, 3);
            Corridor = Generator.EnsureFloor(World, 3);
            Doors = new DoorStateMachine(World, Generator);
            Director = new MonsterDirector(World, Generator, Doors, Balance, humanCount: 1);
        }

        public WorldGraph World { get; }
        public WorldGenerator Generator { get; } = new();
        public CorridorNode Corridor { get; }
        public DoorStateMachine Doors { get; }
        public MonsterDirector Director { get; }

        public HumanPresence CorridorHuman(Vector3 position) => new("human", Corridor.Id, position, 0f, 0f, false, false);

        public IReadOnlyList<MonsterCatch> Advance(HumanPresence human)
        {
            IReadOnlyList<MonsterCatch> catches = Director.Update([human]);
            Doors.Update(MovementSimulator.StepSeconds);
            return catches;
        }

        public void AdvanceUntil(HumanPresence human, Func<bool> condition, int seconds)
        {
            for (int step = 0; step < seconds * 20 && !condition(); step++)
            {
                Advance(human);
            }

            Assert.True(condition());
        }

        public void AssertMonsterIsInsideTheRoom()
        {
            foreach (Monster monster in Director.Monsters.Where(monster => monster.State != MonsterState.Dormant))
            {
                SectionNode section = World.Sections[monster.SectionId];
                DoorEndpoint[] doors = section.DoorEndpointIds.Select(id => World.Endpoints[id]).ToArray();
                Assert.True(
                    SectionGeometry.IsWalkable(section.SectionType, doors, monster.Movement.Position),
                    $"{monster.State} at {monster.Movement.Position} in {monster.SectionId}");
            }
        }
    }
}
