using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Items;

/// <summary>The life of a flashbang.</summary>
public enum GrenadeState
{
    /// <summary>Thrown; it explodes by itself in a moment.</summary>
    Thrown,

    /// <summary>Set as a trap, but not dangerous yet.</summary>
    Arming,

    /// <summary>A trap which explodes when anybody comes close.</summary>
    Armed,

    /// <summary>It has just exploded and no longer exists.</summary>
    Exploded
}

/// <summary>A flashbang in the world.</summary>
/// <param name="Id">The match-unique identifier.</param>
/// <param name="SectionId">The section where it lies.</param>
/// <param name="Origin">Where it left the hand.</param>
/// <param name="Position">Where it lies.</param>
public sealed record Grenade(string Id, string SectionId, Vector3 Origin, Vector3 Position)
{
    /// <summary>Gets the current state.</summary>
    public GrenadeState State { get; internal set; }

    internal float Remaining { get; set; }
}

/// <summary>Somebody who can step on a trap or be caught by an explosion.</summary>
/// <param name="Id">The player or monster.</param>
/// <param name="SectionId">The section.</param>
/// <param name="Position">The floor position.</param>
public readonly record struct GrenadeTarget(string Id, string SectionId, Vector3 Position);

/// <summary>
/// Throws flashbangs and sets them as traps. A trap does not know its owner: it explodes under anybody. An explosion
/// reaches everyone near it in the same section.
/// </summary>
public sealed class GrenadeService(WorldGraph world, GameBalanceConfig config)
{
    private const float PathStep = 0.1f;

    /// <summary>Farther than TrapTriggerDistance: a trap must not explode under an owner who just stands still.</summary>
    private const float PlacingDistance = 1.15f;
    private readonly List<Grenade> _grenades = [];
    private int _count;

    /// <summary>Gets the grenades lying in a section.</summary>
    /// <param name="sectionId">The section.</param>
    /// <returns>All grenades which have not exploded.</returns>
    public IEnumerable<Grenade> In(string sectionId) => _grenades.Where(grenade => grenade.SectionId == sectionId);

    /// <summary>Throws a grenade in the direction of the view.</summary>
    /// <param name="sectionId">The section of the player.</param>
    /// <param name="position">The floor position of the player.</param>
    /// <param name="yaw">The view yaw of the player.</param>
    /// <returns>The flying grenade; its position is where it lands.</returns>
    public Grenade Throw(string sectionId, Vector3 position, float yaw) =>
        Add(sectionId, position, yaw, config.GrenadeThrowDistance, GrenadeState.Thrown, config.GrenadeFuseSeconds);

    /// <summary>Sets a trap on the floor in front of the player.</summary>
    /// <param name="sectionId">The section of the player.</param>
    /// <param name="position">The floor position of the player.</param>
    /// <param name="yaw">The view yaw of the player.</param>
    /// <returns>The trap.</returns>
    public Grenade SetTrap(string sectionId, Vector3 position, float yaw) =>
        Add(sectionId, position, yaw, PlacingDistance, GrenadeState.Arming, config.TrapArmingSeconds);

    /// <summary>Advances the timers and looks for victims of traps.</summary>
    /// <param name="deltaSeconds">The step duration.</param>
    /// <param name="targets">Everyone who can set off a trap.</param>
    /// <returns>The grenades which have changed their state; exploded ones are already removed.</returns>
    public IReadOnlyList<Grenade> Update(float deltaSeconds, IReadOnlyList<GrenadeTarget> targets)
    {
        if (_grenades.Count == 0)
        {
            return [];
        }

        var changed = new List<Grenade>();
        foreach (Grenade grenade in _grenades)
        {
            grenade.Remaining -= deltaSeconds;
            GrenadeState next = grenade.State switch
            {
                GrenadeState.Thrown when grenade.Remaining <= 0f => GrenadeState.Exploded,
                GrenadeState.Arming when grenade.Remaining <= 0f => GrenadeState.Armed,
                GrenadeState.Armed when targets.Any(target => Reaches(grenade, target, config.TrapTriggerDistance)) =>
                    GrenadeState.Exploded,
                _ => grenade.State
            };
            if (next != grenade.State)
            {
                grenade.State = next;
                changed.Add(grenade);
            }
        }

        _grenades.RemoveAll(grenade => grenade.State == GrenadeState.Exploded);
        return changed;
    }

    /// <summary>Tests whether an explosion affects somebody.</summary>
    /// <param name="grenade">The grenade.</param>
    /// <param name="target">The possible victim.</param>
    /// <returns><see langword="true"/> for everyone within the radius, wherever they look.</returns>
    public bool IsHit(Grenade grenade, GrenadeTarget target) => Reaches(grenade, target, config.GrenadeRadius);

    private bool Reaches(Grenade grenade, GrenadeTarget target, float distance)
    {
        if (target.SectionId != grenade.SectionId || Vector3.Distance(target.Position, grenade.Position) > distance)
        {
            return false;
        }

        // Closed elevator doors stop everything.
        SectionNode section = world.Sections[grenade.SectionId];
        return section is not CorridorNode { Elevator.State: ElevatorState.Moving } ||
            SectionGeometry.IsInsideElevator(section.SectionType, target.Position) ==
            SectionGeometry.IsInsideElevator(section.SectionType, grenade.Position);
    }

    private Grenade Add(string sectionId, Vector3 origin, float yaw, float distance, GrenadeState state, float seconds)
    {
        SectionNode section = world.Sections[sectionId];
        DoorEndpoint[] doors = section.DoorEndpointIds.Select(id => world.Endpoints[id]).ToArray();
        bool isElevatorClosed = section is CorridorNode { Elevator.State: ElevatorState.Moving };
        Vector3 step = SectionGeometry.Forward(yaw) * PathStep;
        Vector3 landing = origin;
        for (float path = PathStep; path <= distance; path += PathStep)
        {
            // Walls, furniture and closed doors stop it, and so does the plane of an open door.
            if (!SectionGeometry.IsWalkable(section.SectionType, doors, landing + step, isElevatorClosed))
            {
                break;
            }

            landing += step;
        }

        var grenade = new Grenade($"grenade:{++_count}", sectionId, origin, landing) { State = state, Remaining = seconds };
        _grenades.Add(grenade);
        return grenade;
    }
}
