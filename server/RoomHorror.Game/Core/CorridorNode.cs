namespace RoomHorror.Game.Core;

/// <summary>
/// Represents a floor corridor with ordered side-door slots, an elevator, and an optional street exit.
/// </summary>
public sealed class CorridorNode : SectionNode
{
    internal CorridorNode(
        string id,
        int floorNumber,
        IEnumerable<string> doorEndpointIds,
        Elevator elevator,
        bool hasStreetExit)
        : base(id, floorNumber, SectionType.Corridor, doorEndpointIds)
    {
        ArgumentNullException.ThrowIfNull(elevator);

        if (DoorEndpointIds.Count == 0 || DoorEndpointIds.Count % 2 != 0)
        {
            throw new ArgumentException("A corridor requires a positive, even number of side-door slots.", nameof(doorEndpointIds));
        }

        if (hasStreetExit != (floorNumber == 1))
        {
            throw new ArgumentException("A street exit exists exactly on floor one.", nameof(hasStreetExit));
        }

        Elevator = elevator;
        HasStreetExit = hasStreetExit;
    }

    /// <summary>Gets the elevator serving this corridor.</summary>
    public Elevator Elevator { get; }

    /// <summary>Gets the identifier of the elevator serving this corridor.</summary>
    public string ElevatorId => Elevator.Id;

    /// <summary>Gets a value indicating whether this corridor has the floor-one street exit.</summary>
    public bool HasStreetExit { get; }
}
