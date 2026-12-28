namespace RoomHorror.Game.Core;

/// <summary>
/// Describes how the procedural generator should resolve an unconnected door endpoint.
/// </summary>
public enum DoorPurpose
{
    /// <summary>A corridor endpoint linked to a distant endpoint of the same corridor.</summary>
    CorridorLoop,

    /// <summary>An anomalous entrance which creates a new apartment branch when unresolved.</summary>
    AnomalousEntry,

    /// <summary>The mandatory, finite route from an apartment towards a corridor.</summary>
    EscapeRoute,

    /// <summary>An optional apartment branch which can become either a child branch or a loop.</summary>
    BranchOrLoop,

    /// <summary>An endpoint reserved for a stable connection.</summary>
    Fixed
}

/// <summary>
/// Represents one physical side of a door connection.
/// </summary>
public sealed class DoorEndpoint
{
    /// <summary>
    /// Initializes a new door endpoint.
    /// </summary>
    /// <param name="id">The session-unique endpoint identifier.</param>
    /// <param name="sectionId">The containing section identifier.</param>
    /// <param name="localTransform">The doorway transform in section-local coordinates.</param>
    /// <param name="purpose">The generator resolution role of this endpoint.</param>
    public DoorEndpoint(
        string id,
        string sectionId,
        WorldPosition localTransform,
        DoorPurpose purpose = DoorPurpose.AnomalousEntry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        ArgumentNullException.ThrowIfNull(localTransform);

        if (!string.Equals(sectionId, localTransform.SectionId, StringComparison.Ordinal))
        {
            throw new ArgumentException("The local transform must belong to the endpoint section.", nameof(localTransform));
        }

        Id = id;
        SectionId = sectionId;
        LocalTransform = localTransform;
        Purpose = purpose;
    }

    /// <summary>Gets the session-unique endpoint identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the containing section identifier.</summary>
    public string SectionId { get; }

    /// <summary>Gets the doorway transform in section-local coordinates.</summary>
    public WorldPosition LocalTransform { get; }

    /// <summary>Gets the current authoritative door state.</summary>
    public DoorState State { get; internal set; } = DoorState.Closed;

    /// <summary>Gets the identifier of the connected link, or <see langword="null"/> when unresolved.</summary>
    public string? LinkId { get; internal set; }

    /// <summary>Gets the monotonically increasing state/link revision.</summary>
    public int Revision { get; internal set; }

    /// <summary>Gets a value indicating whether a player is holding this door.</summary>
    public bool IsHeld { get; internal set; }

    /// <summary>Gets the generator resolution role of this endpoint.</summary>
    public DoorPurpose Purpose { get; internal set; }

    /// <summary>
    /// Gets the number of anomalous resolutions performed for this endpoint. It changes when a link is detached.
    /// </summary>
    public int ResolutionVersion { get; internal set; }
}
