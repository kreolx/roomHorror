using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Doors;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Monsters;

/// <summary>A human caught by an AI monster.</summary>
public readonly record struct MonsterCatch(string MonsterId, string HumanId);

/// <summary>
/// Brings AI monsters to the humans and runs their behavior. A monster always arrives through a door: it is placed
/// behind a closed one, knocks, and opens it. A monster that has lost everyone disappears and returns later.
/// It moves with the same simulator and balance as players and never uses the destinations of unopened doors.
/// </summary>
public sealed class MonsterDirector
{
    private const float StepSeconds = MovementSimulator.StepSeconds;
    private const float TurnSpeed = 7f;
    private const float KnockSeconds = 2f;
    private const float SearchSeconds = 7f;
    private const float LoseTargetSeconds = 4f;
    private const float LonelySeconds = 12f;
    private const float DoorApproach = 0.6f;

    private readonly WorldGraph _world;
    private readonly WorldGenerator _generator;
    private readonly DoorStateMachine _doors;
    private readonly GameBalanceConfig _config;
    private readonly Random _random;
    private readonly List<Monster> _monsters = [];
    private readonly List<DoorEndpoint> _knocks = [];

    /// <summary>Creates a director for one match.</summary>
    /// <param name="world">The world graph.</param>
    /// <param name="generator">The door resolver.</param>
    /// <param name="doors">The doors of the match.</param>
    /// <param name="config">The balance values.</param>
    /// <param name="humanCount">The number of humans at the start, which determines the number of monsters.</param>
    public MonsterDirector(
        WorldGraph world, WorldGenerator generator, DoorStateMachine doors, GameBalanceConfig config, int humanCount)
    {
        _world = world;
        _generator = generator;
        _doors = doors;
        _config = config;
        _random = new Random(unchecked((int)(world.Seed ^ (world.Seed >> 32))));
        int count = 1 + (Math.Max(0, humanCount - 1) / Math.Max(1, config.HumansPerExtraMonster));
        for (int index = 0; index < count; index++)
        {
            _monsters.Add(new Monster($"monster:{index + 1}", config)
            {
                ReturnDelay = config.FirstMonsterDelaySeconds + (index * config.MonsterReturnMinSeconds)
            });
        }
    }

    /// <summary>Gets all monsters, including dormant ones.</summary>
    public IReadOnlyList<Monster> Monsters => _monsters;

    /// <summary>Advances every monster by one movement step.</summary>
    /// <param name="humans">The active humans.</param>
    /// <returns>The humans caught during this step.</returns>
    public IReadOnlyList<MonsterCatch> Update(IReadOnlyList<HumanPresence> humans)
    {
        var catches = new List<MonsterCatch>();
        foreach (Monster monster in _monsters)
        {
            if (monster.State == MonsterState.Dormant)
            {
                monster.ReturnDelay -= StepSeconds;
                if (monster.ReturnDelay <= 0f && humans.Count > 0 && !TryAppear(monster, humans))
                {
                    monster.ReturnDelay = 2f;
                }

                continue;
            }

            string? caughtId = monster.Condition.Update(
                StepSeconds, monster.SectionId, monster.Movement.Position, monster.Yaw, humans);
            if (caughtId is not null && catches.All(existing => existing.HumanId != caughtId))
            {
                catches.Add(new MonsterCatch(monster.Id, caughtId));
                StartSearch(monster);
            }

            monster.StateTime += StepSeconds;
            monster.Revision++;
            Think(monster, humans.Where(human => catches.All(existing => existing.HumanId != human.Id)).ToArray());
            if (monster.State is not (MonsterState.Dormant or MonsterState.Blinded) && !monster.Condition.IsRecovering)
            {
                Act(monster);
            }
        }

        return catches;
    }

    /// <summary>Lets monsters hear a loud event, such as a door or an elevator.</summary>
    /// <param name="sectionId">The section of the noise.</param>
    /// <param name="position">The position of the noise.</param>
    public void Hear(string sectionId, Vector3 position)
    {
        foreach (Monster monster in _monsters.Where(monster =>
                     monster.State is MonsterState.Patrol or MonsterState.Search && monster.SectionId == sectionId &&
                     !monster.Condition.IsFrightened))
        {
            Investigate(monster, position);
        }
    }

    /// <summary>Takes monsters standing in an elevator cabin along with a ride.</summary>
    /// <param name="fromSectionId">The corridor of departure.</param>
    /// <param name="toSectionId">The corridor of arrival.</param>
    public void Ride(string fromSectionId, string toSectionId)
    {
        foreach (Monster monster in _monsters.Where(monster => monster.SectionId == fromSectionId &&
                     SectionGeometry.IsInsideElevator(SectionType.Corridor, monster.Movement.Position)))
        {
            monster.SectionId = toSectionId;
            monster.GoalDoorId = null;
        }
    }

    /// <summary>Moves monsters out of an elevator doorway before its doors close.</summary>
    /// <param name="corridorId">The corridor.</param>
    public void ClearElevatorDoorway(string corridorId)
    {
        foreach (Monster monster in _monsters.Where(monster => monster.SectionId == corridorId))
        {
            monster.Movement = monster.Movement with
            {
                Position = SectionGeometry.ClearElevatorDoorway(monster.Movement.Position)
            };
        }
    }

    /// <summary>Returns and clears the doors, seen from the humans' side, on which a monster has just knocked.</summary>
    public IReadOnlyList<DoorEndpoint> DrainKnocks()
    {
        DoorEndpoint[] knocks = _knocks.ToArray();
        _knocks.Clear();
        return knocks;
    }

    private bool TryAppear(Monster monster, IReadOnlyList<HumanPresence> humans)
    {
        HumanPresence prey = humans[_random.Next(humans.Count)];
        SectionNode section = _world.Sections[prey.SectionId];
        DoorEndpoint[] candidates = DoorsOf(section)
            .Where(door => door.State == DoorState.Closed && humans.All(human => human.SectionId != section.Id ||
                Vector3.Distance(human.Position, door.LocalTransform.LocalPosition) >= 2f))
            .OrderBy(door => Vector3.Distance(prey.Position, door.LocalTransform.LocalPosition))
            .Take(6)
            .ToArray();
        _random.Shuffle(candidates);
        foreach (DoorEndpoint door in candidates)
        {
            DoorLink link;
            try
            {
                link = _generator.ResolveDoor(_world, door);
            }
            catch (GenerationInvariantViolation)
            {
                continue;
            }

            DoorEndpoint hidden = _world.GetOtherEndpoint(link, door.Id);
            if (hidden.SectionId == section.Id || humans.Any(human => human.SectionId == hidden.SectionId))
            {
                continue;
            }

            monster.SectionId = hidden.SectionId;
            monster.Movement = new MovementState(SectionGeometry.ArrivalPoint(hidden), _config.StaminaMax, false);
            monster.Yaw = SectionGeometry.YawTowards(-SectionGeometry.InwardNormal(hidden));
            monster.LonelyTime = 0f;
            Enter(monster, MonsterState.Investigate);
            GoThrough(monster, hidden);
            return true;
        }

        return false;
    }

    private void Think(Monster monster, IReadOnlyList<HumanPresence> humans)
    {
        if (monster.Condition.IsBlinded)
        {
            if (monster.State != MonsterState.Blinded)
            {
                Enter(monster, MonsterState.Blinded);
                monster.IsFleeing = false; // A scared monster chooses its way out again afterwards.
            }

            return;
        }

        if (monster.State == MonsterState.Blinded)
        {
            StartSearch(monster);
        }

        if (monster.Condition.IsRecovering)
        {
            return;
        }

        monster.SinceSeen += StepSeconds;
        bool wasFleeing = monster.IsFleeing;
        monster.IsFleeing = monster.Condition.IsFrightened;
        if (monster.IsFleeing)
        {
            if (!wasFleeing)
            {
                Flee(monster, humans);
            }
        }
        else if (FindVisible(monster, humans) is { } seen)
        {
            if (monster.State != MonsterState.Chase)
            {
                Enter(monster, MonsterState.Chase);
            }

            monster.TargetId = seen.Id;
            monster.Goal = seen.Position;
            monster.GoalDoorId = null;
            monster.SinceSeen = 0f;
        }
        else if (monster.State == MonsterState.Chase)
        {
            FollowLostTarget(monster, humans);
        }
        else if (monster.State != MonsterState.Investigate &&
            humans.Where(human => human.IsRunning && human.SectionId == monster.SectionId &&
                    Vector3.Distance(human.Position, monster.Movement.Position) <= _config.RunningNoiseRange)
                .Select(human => (HumanPresence?)human).FirstOrDefault() is { } heard)
        {
            Investigate(monster, heard.Position);
        }

        if (monster.State == MonsterState.Search && monster.StateTime > SearchSeconds)
        {
            Enter(monster, MonsterState.Patrol);
            ChooseGoal(monster, mayLeave: true);
        }

        bool hasCompany = humans.Any(human => human.SectionId == monster.SectionId) ||
            DoorsOf(_world.Sections[monster.SectionId]).Any(door => door.State != DoorState.Closed &&
                humans.Any(human => human.SectionId == OtherSide(door)!.SectionId));
        monster.LonelyTime = hasCompany ? 0f : monster.LonelyTime + StepSeconds;
        if (monster.LonelyTime > LonelySeconds)
        {
            Enter(monster, MonsterState.Dormant);
            monster.SectionId = string.Empty;
            monster.TargetId = null;
            monster.GoalDoorId = null;
            monster.ReturnDelay = float.Lerp(
                _config.MonsterReturnMinSeconds, _config.MonsterReturnMaxSeconds, _random.NextSingle());
        }
    }

    /// <summary>Sends a frightened monster out through a door on the side away from the nearest human.</summary>
    private void Flee(Monster monster, IReadOnlyList<HumanPresence> humans)
    {
        Enter(monster, MonsterState.Patrol);
        monster.TargetId = null;
        Vector3 position = monster.Movement.Position;
        Vector3 threat = humans.Where(human => human.SectionId == monster.SectionId)
            .Select(human => human.Position)
            .OrderBy(human => Vector3.Distance(human, position))
            .FirstOrDefault(position);
        DoorEndpoint door = DoorsOf(_world.Sections[monster.SectionId])
            .OrderBy(door => Vector3.Dot(door.LocalTransform.LocalPosition - position, position - threat) <= 0f)
            .ThenBy(door => Vector3.Distance(door.LocalTransform.LocalPosition, position))
            .First();
        GoThrough(monster, door);
        monster.KnockRemaining = 0f; // No manners now.
    }

    private void FollowLostTarget(Monster monster, IReadOnlyList<HumanPresence> humans)
    {
        // The monster has just seen the human leave through this door, so following is fair.
        if (monster.GoalDoorId is null && monster.SinceSeen < 0.5f)
        {
            string? targetSectionId = humans.Where(human => human.Id == monster.TargetId)
                .Select(human => human.SectionId).FirstOrDefault();
            DoorEndpoint? exit = DoorsOf(_world.Sections[monster.SectionId]).FirstOrDefault(door =>
                door.State != DoorState.Closed && OtherSide(door)!.SectionId == targetSectionId);
            if (exit is not null && targetSectionId != monster.SectionId)
            {
                GoThrough(monster, exit);
            }
        }

        if (monster.SinceSeen > LoseTargetSeconds ||
            (monster.GoalDoorId is null && IsNear(monster, monster.Goal, 0.3f)))
        {
            StartSearch(monster);
        }
    }

    private HumanPresence? FindVisible(Monster monster, IReadOnlyList<HumanPresence> humans)
    {
        HumanPresence? nearest = null;
        float nearestDistance = float.MaxValue;
        float minimumFacing = MathF.Cos(_config.SightHalfAngleDegrees * MathF.PI / 180f);
        foreach (HumanPresence human in humans)
        {
            Vector3 offset = human.Position - monster.Movement.Position;
            float distance = offset.Length();
            bool isNoticed = distance < 1.5f || (
                distance <= (human.FlashlightOn ? _config.LitSightRange : _config.SightRange) &&
                Vector3.Dot(offset / distance, SectionGeometry.Forward(monster.Yaw)) >= minimumFacing);
            if (human.IsInSameSpace(monster.SectionId, monster.Movement.Position) && isNoticed && distance < nearestDistance)
            {
                nearest = human;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    private void Act(Monster monster)
    {
        if (monster.GoalDoorId is not null)
        {
            ApproachDoor(monster, _world.Endpoints[monster.GoalDoorId]);
            return;
        }

        if (monster.State != MonsterState.Chase && IsNear(monster, monster.Goal, 0.25f))
        {
            if (monster.State == MonsterState.Investigate)
            {
                StartSearch(monster);
            }
            else
            {
                ChooseGoal(monster, mayLeave: monster.State == MonsterState.Patrol);
            }

            return;
        }

        // Stop within reach instead of pushing into the target.
        if (monster.State != MonsterState.Chase || !IsNear(monster, monster.Goal, _config.CatchDistance * 0.6f))
        {
            WalkTo(monster, monster.Goal);
        }
        else
        {
            TurnTo(monster, monster.Goal);
        }
    }

    private void ApproachDoor(Monster monster, DoorEndpoint door)
    {
        Vector3 normal = SectionGeometry.InwardNormal(door);
        Vector3 plane = door.LocalTransform.LocalPosition;
        bool isAligned = MathF.Abs(Vector3.Dot(monster.Movement.Position - plane, SectionGeometry.LeafAxis(door))) < 0.2f;
        bool isAtDoor = isAligned && Vector3.Dot(monster.Movement.Position - plane, normal) < DoorApproach + 0.15f;
        if (!isAtDoor)
        {
            WalkTo(monster, plane + (normal * DoorApproach));
            return;
        }

        if (SectionGeometry.IsPassable(door.State))
        {
            Step(monster, plane - normal, direct: true);
            return;
        }

        TurnTo(monster, plane);
        if (door.State == DoorState.Opening)
        {
            return;
        }

        if (door.State == DoorState.Closed && monster.State != MonsterState.Chase)
        {
            if (monster.KnockRemaining == KnockSeconds && OtherSide(door) is { } audibleSide)
            {
                _knocks.Add(audibleSide);
            }

            monster.KnockRemaining -= StepSeconds;
            if (monster.KnockRemaining > 0f)
            {
                return;
            }
        }

        try
        {
            _doors.Interact(door.Id, DoorInteraction.Open);
        }
        catch (GenerationInvariantViolation)
        {
            monster.GoalDoorId = null;
        }
    }

    private void WalkTo(Monster monster, Vector3 target) => Step(monster, target, direct: false);

    private void Step(Monster monster, Vector3 target, bool direct)
    {
        SectionNode section = _world.Sections[monster.SectionId];
        Vector3 waypoint = direct
            ? target
            : SectionNavigator.NextWaypoint(section.SectionType, monster.Movement.Position, target);
        float misalignment = TurnTo(monster, waypoint);
        float distance = Vector3.Distance(monster.Movement.Position, waypoint);
        bool isChasing = monster.State == MonsterState.Chase;
        var intent = new MovementIntent(
            misalignment > 0.6f
                ? 0f
                : MathF.Min(isChasing ? _config.ChaseSpeedFactor : 1f, distance / (_config.WalkSpeed * StepSeconds)),
            0f,
            monster.IsFleeing || (isChasing && Vector3.Distance(monster.Movement.Position, target) > 0.5f));
        monster.Movement = MovementSimulator.Step(
            section.SectionType, DoorsOf(section), monster.Movement, monster.Yaw, intent, _config, out DoorEndpoint? crossed,
            isElevatorClosed: section is CorridorNode { Elevator.State: ElevatorState.Moving });
        if (crossed is not null)
        {
            DoorEndpoint arrival = OtherSide(crossed)!;
            monster.SectionId = arrival.SectionId;
            monster.Movement = monster.Movement with { Position = SectionGeometry.ArrivalPoint(arrival) };
            monster.Yaw = SectionGeometry.YawTowards(SectionGeometry.InwardNormal(arrival));
            StartSearch(monster);
        }
    }

    /// <summary>Turns towards a point and returns the remaining angle.</summary>
    private static float TurnTo(Monster monster, Vector3 point)
    {
        Vector3 offset = point - monster.Movement.Position;
        if (offset.LengthSquared() < 0.0001f)
        {
            return 0f;
        }

        float difference = MathF.IEEERemainder(SectionGeometry.YawTowards(offset) - monster.Yaw, MathF.Tau);
        float turn = Math.Clamp(difference, -TurnSpeed * StepSeconds, TurnSpeed * StepSeconds);
        monster.Yaw = MathF.IEEERemainder(monster.Yaw + turn, MathF.Tau);
        return MathF.Abs(difference - turn);
    }

    private void Investigate(Monster monster, Vector3 position)
    {
        Enter(monster, MonsterState.Investigate);
        monster.GoalDoorId = null;
        monster.Goal = ToFreePoint(monster, position);
    }

    private void StartSearch(Monster monster)
    {
        Enter(monster, MonsterState.Search);
        ChooseGoal(monster, mayLeave: false);
    }

    private void ChooseGoal(Monster monster, bool mayLeave)
    {
        SectionNode section = _world.Sections[monster.SectionId];
        monster.GoalDoorId = null;
        if (mayLeave && _random.NextSingle() < 0.4f)
        {
            DoorEndpoint[] doors = DoorsOf(section);
            GoThrough(monster, doors[_random.Next(doors.Length)]);
            return;
        }

        Vector3 position = monster.Movement.Position;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            var candidate = new Vector3(
                (_random.NextSingle() * 3.2f) - 1.6f,
                0f,
                Math.Clamp(position.Z + (_random.NextSingle() * 16f) - 8f, -16f, 16f));
            if (section.SectionType == SectionType.Apartment)
            {
                candidate = new Vector3((_random.NextSingle() * 4.2f) - 2.1f, 0f, (_random.NextSingle() * 4.2f) - 2.1f);
            }

            if (SectionNavigator.IsFree(section.SectionType, candidate))
            {
                monster.Goal = candidate;
                return;
            }
        }

        monster.Goal = position;
    }

    private Vector3 ToFreePoint(Monster monster, Vector3 position)
    {
        SectionType type = _world.Sections[monster.SectionId].SectionType;
        return SectionNavigator.IsFree(type, position) ? position : SectionNavigator.NextWaypoint(type, position, Vector3.Zero);
    }

    private static void GoThrough(Monster monster, DoorEndpoint door)
    {
        monster.GoalDoorId = door.Id;
        monster.KnockRemaining = KnockSeconds;
    }

    private static void Enter(Monster monster, MonsterState state)
    {
        monster.State = state;
        monster.StateTime = 0f;
    }

    private static bool IsNear(Monster monster, Vector3 point, float distance) =>
        Vector3.Distance(monster.Movement.Position, point) <= distance;

    private DoorEndpoint? OtherSide(DoorEndpoint door) =>
        door.LinkId is null ? null : _world.GetOtherEndpoint(_world.Links[door.LinkId], door.Id);

    private DoorEndpoint[] DoorsOf(SectionNode section) =>
        section.DoorEndpointIds.Select(id => _world.Endpoints[id]).ToArray();
}
