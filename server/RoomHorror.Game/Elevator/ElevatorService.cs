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

/// <summary>The moments of a ride at which something happens to the occupants.</summary>
public enum ElevatorRideEvent
{
    /// <summary>The cabin is between the floors behind closed doors; occupants belong to the target floor from now on.</summary>
    FloorChanged,

    /// <summary>The cabin has stopped and its doors open.</summary>
    Arrived
}

/// <summary>One ride between two neighbouring floors.</summary>
public sealed class ElevatorRide
{
    internal ElevatorRide(CorridorNode source, CorridorNode target, bool usesFuse)
    {
        Source = source;
        Target = target;
        UsesFuse = usesFuse;
    }

    /// <summary>Gets the corridor of departure.</summary>
    public CorridorNode Source { get; }

    /// <summary>Gets the corridor of arrival.</summary>
    public CorridorNode Target { get; }

    /// <summary>Gets a value indicating whether a fuse powers the ride.</summary>
    public bool UsesFuse { get; }

    internal TimeSpan Elapsed { get; set; }

    internal bool HasChangedFloor { get; set; }
}

/// <summary>
/// Runs one-floor rides. Both stops are busy and their doors are closed for the whole ride, so nobody can get in or
/// out and simultaneous requests cannot skip a floor. Cabins of all floors are identical, therefore the change of the
/// floor behind the closed doors cannot be noticed.
/// </summary>
public sealed class ElevatorService
{
    private readonly WorldGraph _world;
    private readonly WorldGenerator _generator;
    private readonly List<ElevatorRide> _rides = [];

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

    /// <summary>Gets when the occupants change the floor; the doors have been closed for a while by then.</summary>
    public static TimeSpan FloorChangeTime { get; } = TimeSpan.FromSeconds(2.6d);

    /// <summary>Gets the time from the request to the opening of the doors.</summary>
    public static TimeSpan RideDuration { get; } = TimeSpan.FromSeconds(4.4d);

    /// <summary>Closes the doors and starts a ride.</summary>
    /// <param name="elevatorId">The source elevator identifier.</param>
    /// <param name="direction">The requested direction.</param>
    /// <param name="usesFuse">Whether a fuse powers the ride.</param>
    /// <returns>The started ride.</returns>
    /// <exception cref="InvalidOperationException">The elevator is busy or cannot go in that direction.</exception>
    public ElevatorRide Start(string elevatorId, ElevatorDirection direction, bool usesFuse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(elevatorId);
        CorridorNode corridor = _world.Floors.Values.FirstOrDefault(candidate => candidate.ElevatorId == elevatorId)
            ?? throw new KeyNotFoundException($"Elevator '{elevatorId}' does not exist.");
        if (corridor.Elevator.State != ElevatorState.Idle)
        {
            throw new InvalidOperationException("The elevator is already moving.");
        }

        bool allowed = direction switch
        {
            ElevatorDirection.Up => corridor.Elevator.CanGoUp,
            ElevatorDirection.Down => corridor.Elevator.CanGoDown,
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };
        if (!allowed)
        {
            throw new InvalidOperationException($"The elevator cannot go {(direction == ElevatorDirection.Up ? "up" : "down")} from here.");
        }

        CorridorNode target = _generator.EnsureFloor(_world, corridor.FloorNumber + (direction == ElevatorDirection.Up ? 1 : -1));
        if (target.Elevator.State != ElevatorState.Idle)
        {
            throw new InvalidOperationException("The elevator is busy on the next floor.");
        }

        var ride = new ElevatorRide(corridor, target, usesFuse);
        _rides.Add(ride);
        SetState(corridor.Elevator, ElevatorState.Moving, direction == ElevatorDirection.Up);
        SetState(target.Elevator, ElevatorState.Moving, direction == ElevatorDirection.Up);
        return ride;
    }

    /// <summary>Advances all rides.</summary>
    /// <param name="deltaTime">The server tick duration.</param>
    /// <returns>What has happened during this update.</returns>
    public IReadOnlyList<(ElevatorRide Ride, ElevatorRideEvent Event)> Update(TimeSpan deltaTime)
    {
        if (_rides.Count == 0)
        {
            return [];
        }

        var events = new List<(ElevatorRide, ElevatorRideEvent)>();
        foreach (ElevatorRide ride in _rides.ToArray())
        {
            ride.Elapsed += deltaTime;
            if (!ride.HasChangedFloor && ride.Elapsed >= FloorChangeTime)
            {
                ride.HasChangedFloor = true;
                events.Add((ride, ElevatorRideEvent.FloorChanged));
            }

            if (ride.Elapsed >= RideDuration)
            {
                _rides.Remove(ride);
                SetState(ride.Source.Elevator, ElevatorState.Idle, null);
                SetState(ride.Target.Elevator, ElevatorState.Idle, null);
                events.Add((ride, ElevatorRideEvent.Arrived));
            }
        }

        return events;
    }

    private static void SetState(Core.Elevator elevator, ElevatorState state, bool? isGoingUp)
    {
        elevator.State = state;
        elevator.IsGoingUp = isGoingUp;
        elevator.Revision++;
    }
}
