using System.Numerics;
using RoomHorror.Game.Core;
using RoomHorror.Game.Generation;

namespace RoomHorror.Game.Elevator;

/// <summary>Identifies a one-floor elevator travel direction.</summary>
public enum ElevatorDirection
{
    /// <summary>Move towards the session start/top floor.</summary>
    Up,

    /// <summary>Move towards floor one.</summary>
    Down
}

/// <summary>Stores the minimal authoritative player location needed for elevator group movement.</summary>
public sealed class PlayerRef
{
    /// <summary>Initializes a new player location reference.</summary>
    /// <param name="id">The session-unique player identifier.</param>
    /// <param name="currentSectionId">The player's current section identifier.</param>
    /// <param name="currentFloor">The player's current one-based floor.</param>
    /// <param name="localPosition">The player's section-local position.</param>
    public PlayerRef(string id, string currentSectionId, int currentFloor, Vector3 localPosition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentSectionId);
        if (currentFloor < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(currentFloor));
        }

        Id = id;
        CurrentSectionId = currentSectionId;
        CurrentFloor = currentFloor;
        LocalPosition = localPosition;
    }

    /// <summary>Gets the session-unique player identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the player's current section identifier.</summary>
    public string CurrentSectionId { get; internal set; }

    /// <summary>Gets the player's current one-based floor.</summary>
    public int CurrentFloor { get; internal set; }

    /// <summary>Gets the player's section-local position.</summary>
    public Vector3 LocalPosition { get; }
}

/// <summary>Performs atomic one-floor elevator group moves against the authoritative world graph.</summary>
public sealed class ElevatorService
{
    private readonly WorldGraph _world;
    private readonly WorldGenerator _generator;
    private readonly Dictionary<Core.Elevator, TimeSpan> _rideRemaining = new();

    /// <summary>Initializes a new elevator service.</summary>
    /// <param name="world">The authoritative session graph.</param>
    /// <param name="generator">The generator used to lazily ensure the destination floor.</param>
    public ElevatorService(WorldGraph world, WorldGenerator generator)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(generator);
        _world = world;
        _generator = generator;
    }

    /// <summary>Gets how long both stops reject new requests after a move.</summary>
    public static TimeSpan RideDuration { get; } = TimeSpan.FromSeconds(1.5d);

    /// <summary>Moves all occupants up exactly one floor.</summary>
    /// <param name="elevatorId">The source elevator identifier.</param>
    /// <param name="playersInside">The authoritative set of players inside the cabin.</param>
    /// <returns>The destination floor.</returns>
    public int MoveUp(string elevatorId, IReadOnlyCollection<PlayerRef> playersInside) =>
        Move(elevatorId, ElevatorDirection.Up, playersInside);

    /// <summary>Moves all occupants down exactly one floor.</summary>
    /// <param name="elevatorId">The source elevator identifier.</param>
    /// <param name="playersInside">The authoritative set of players inside the cabin.</param>
    /// <returns>The destination floor.</returns>
    public int MoveDown(string elevatorId, IReadOnlyCollection<PlayerRef> playersInside) =>
        Move(elevatorId, ElevatorDirection.Down, playersInside);

    /// <summary>Moves all occupants exactly one floor as a group.</summary>
    /// <param name="elevatorId">The source elevator identifier.</param>
    /// <param name="direction">The requested direction.</param>
    /// <param name="playersInside">The authoritative set of players inside the cabin.</param>
    /// <returns>The server-selected destination floor.</returns>
    /// <exception cref="InvalidOperationException">The elevator is busy, disabled in that direction, or an occupant is outside it.</exception>
    public int Move(string elevatorId, ElevatorDirection direction, IReadOnlyCollection<PlayerRef> playersInside)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(elevatorId);
        ArgumentNullException.ThrowIfNull(playersInside);
        if (playersInside.Count == 0)
        {
            throw new ArgumentException("An elevator move requires at least one occupant.", nameof(playersInside));
        }

        CorridorNode corridor = _world.Floors.Values.FirstOrDefault(candidate => candidate.ElevatorId == elevatorId)
            ?? throw new KeyNotFoundException($"Elevator '{elevatorId}' does not exist.");
        Core.Elevator elevator = corridor.Elevator;
        if (elevator.State != ElevatorState.Idle)
        {
            throw new InvalidOperationException("The elevator is already moving.");
        }

        bool allowed = direction switch
        {
            ElevatorDirection.Up => elevator.CanGoUp,
            ElevatorDirection.Down => elevator.CanGoDown,
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };
        if (!allowed)
        {
            throw new InvalidOperationException($"Elevator '{elevatorId}' cannot move {direction} from floor {corridor.FloorNumber}.");
        }

        if (playersInside.Any(player => player.CurrentSectionId != corridor.Id || player.CurrentFloor != corridor.FloorNumber))
        {
            throw new InvalidOperationException("Every supplied occupant must be inside the source elevator corridor.");
        }

        int targetFloor = corridor.FloorNumber + (direction == ElevatorDirection.Up ? 1 : -1);
        CorridorNode target = _generator.EnsureFloor(_world, targetFloor);
        foreach (PlayerRef player in playersInside)
        {
            // Cabins are identical, so everyone keeps their place inside.
            player.CurrentSectionId = target.Id;
            player.CurrentFloor = targetFloor;
        }

        // Both stops stay busy for the ride, so simultaneous requests cannot skip a floor.
        SetState(elevator, ElevatorState.Moving);
        SetState(target.Elevator, ElevatorState.Moving);
        _rideRemaining[elevator] = RideDuration;
        _rideRemaining[target.Elevator] = RideDuration;
        return targetFloor;
    }

    /// <summary>Advances ride timers.</summary>
    /// <param name="deltaTime">The server tick duration.</param>
    /// <returns>The elevators which became idle during this update.</returns>
    public IReadOnlyList<Core.Elevator> Update(TimeSpan deltaTime)
    {
        if (_rideRemaining.Count == 0)
        {
            return Array.Empty<Core.Elevator>();
        }

        var arrived = new List<Core.Elevator>();
        foreach (Core.Elevator elevator in _rideRemaining.Keys.ToArray())
        {
            TimeSpan remaining = _rideRemaining[elevator] - deltaTime;
            if (remaining > TimeSpan.Zero)
            {
                _rideRemaining[elevator] = remaining;
                continue;
            }

            _rideRemaining.Remove(elevator);
            SetState(elevator, ElevatorState.Idle);
            arrived.Add(elevator);
        }

        return arrived;
    }

    private static void SetState(Core.Elevator elevator, ElevatorState state)
    {
        elevator.State = state;
        elevator.Revision++;
    }
}
