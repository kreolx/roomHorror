namespace RoomHorror.Game.Core;

/// <summary>
/// Describes the authoritative lifecycle state of a door endpoint.
/// </summary>
public enum DoorState
{
    /// <summary>The door is fully closed.</summary>
    Closed,

    /// <summary>The door is playing its server-timed opening animation.</summary>
    Opening,

    /// <summary>The door is fully open and its auto-close timer is running.</summary>
    Open,

    /// <summary>The door is playing its server-timed closing animation.</summary>
    Closing,

    /// <summary>Closing is suspended by a held door or a body in the doorway.</summary>
    Blocked
}
