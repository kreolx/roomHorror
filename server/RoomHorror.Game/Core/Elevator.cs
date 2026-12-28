namespace RoomHorror.Game.Core;

/// <summary>Describes whether an elevator can accept a movement request.</summary>
public enum ElevatorState
{
    /// <summary>The elevator is stopped and can accept a request.</summary>
    Idle,

    /// <summary>The elevator is moving and rejects interaction.</summary>
    Moving
}

/// <summary>
/// Stores the authoritative state of the elevator stop in one corridor. A stop never leaves its floor.
/// </summary>
public sealed class Elevator
{
    /// <summary>
    /// Initializes a new elevator.
    /// </summary>
    /// <param name="id">The session-unique elevator identifier.</param>
    /// <param name="floor">The one-based floor of the stop.</param>
    /// <param name="canGoUp">Whether upward movement is available.</param>
    /// <param name="canGoDown">Whether downward movement is available.</param>
    public Elevator(string id, int floor, bool canGoUp, bool canGoDown)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (floor < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(floor));
        }

        Id = id;
        Floor = floor;
        CanGoUp = canGoUp;
        CanGoDown = canGoDown;
    }

    /// <summary>Gets the session-unique elevator identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the one-based floor of this stop.</summary>
    public int Floor { get; }

    /// <summary>Gets a value indicating whether a request to move up is available.</summary>
    public bool CanGoUp { get; }

    /// <summary>Gets a value indicating whether a request to move down is available.</summary>
    public bool CanGoDown { get; }

    /// <summary>Gets the current interaction state.</summary>
    public ElevatorState State { get; internal set; } = ElevatorState.Idle;

    /// <summary>Gets whether the current ride goes up, or <see langword="null"/> while the elevator stands.</summary>
    public bool? IsGoingUp { get; internal set; }

    /// <summary>Gets the monotonically increasing state revision.</summary>
    public long Revision { get; internal set; } = 1;
}
