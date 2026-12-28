using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Monsters;

/// <summary>The behavior states of an AI monster.</summary>
public enum MonsterState
{
    /// <summary>Not present in the world.</summary>
    Dormant,

    /// <summary>Walking around without a goal.</summary>
    Patrol,

    /// <summary>Checking a noise or entering through a door.</summary>
    Investigate,

    /// <summary>Following a human.</summary>
    Chase,

    /// <summary>Looking around where a human was lost.</summary>
    Search,

    /// <summary>Frozen by a flashlight: unable to move, see and catch.</summary>
    Blinded
}

/// <summary>One AI monster. <see cref="MonsterDirector"/> drives it.</summary>
public sealed class Monster
{
    internal Monster(string id, GameBalanceConfig config)
    {
        Id = id;
        Condition = new MonsterCondition(config, freezesInLight: true);
        Movement = new MovementState(Vector3.Zero, config.StaminaMax, false);
    }

    /// <summary>Gets the match-unique identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the current behavior.</summary>
    public MonsterState State { get; internal set; } = MonsterState.Dormant;

    /// <summary>Gets the current section; empty while dormant.</summary>
    public string SectionId { get; internal set; } = string.Empty;

    /// <summary>Gets the position and stamina.</summary>
    public MovementState Movement { get; internal set; }

    /// <summary>Gets the view yaw.</summary>
    public float Yaw { get; internal set; }

    /// <summary>Gets the revision which grows with every visible change.</summary>
    public long Revision { get; internal set; }

    /// <summary>Gets the blinding and catching state.</summary>
    public MonsterCondition Condition { get; }

    internal string? TargetId { get; set; }
    internal Vector3 Goal { get; set; }
    internal string? GoalDoorId { get; set; }
    internal bool IsFleeing { get; set; }
    internal float KnockRemaining { get; set; }
    internal float SinceSeen { get; set; }
    internal float StateTime { get; set; }
    internal float LonelyTime { get; set; }
    internal float ReturnDelay { get; set; }
}
