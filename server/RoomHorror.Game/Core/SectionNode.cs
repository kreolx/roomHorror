namespace RoomHorror.Game.Core;

/// <summary>
/// Provides common identity and door-slot data for a world section.
/// </summary>
public abstract class SectionNode
{
    private readonly List<string> _doorEndpointIds;

    /// <summary>
    /// Initializes common section data.
    /// </summary>
    /// <param name="id">The session-unique section identifier.</param>
    /// <param name="floorNumber">The one-based floor number.</param>
    /// <param name="sectionType">The section template category.</param>
    /// <param name="doorEndpointIds">The ordered door-slot endpoint identifiers.</param>
    private protected SectionNode(
        string id,
        int floorNumber,
        SectionType sectionType,
        IEnumerable<string> doorEndpointIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(doorEndpointIds);

        if (floorNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(floorNumber), "Floor numbers start at one.");
        }

        Id = id;
        FloorNumber = floorNumber;
        SectionType = sectionType;
        _doorEndpointIds = new List<string>(doorEndpointIds);
    }

    /// <summary>Gets the session-unique section identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the one-based floor number.</summary>
    public int FloorNumber { get; }

    /// <summary>Gets the section template category.</summary>
    public SectionType SectionType { get; }

    /// <summary>Gets the ordered door-slot endpoint identifiers.</summary>
    public IReadOnlyList<string> DoorEndpointIds => _doorEndpointIds;
}
