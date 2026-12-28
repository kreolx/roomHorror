namespace RoomHorror.Game.Core;

/// <summary>
/// Contains the complete compact, authoritative section/door graph for one game session.
/// </summary>
public sealed class WorldGraph
{
    /// <summary>
    /// Initializes an empty world graph.
    /// </summary>
    /// <param name="seed">The session seed used by all deterministic generation.</param>
    /// <param name="startFloor">The highest initially accessible floor, where upward elevator travel stops.</param>
    public WorldGraph(ulong seed, int startFloor)
    {
        if (startFloor < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(startFloor), "The start floor must be at least one.");
        }

        Seed = seed;
        StartFloor = startFloor;
    }

    /// <summary>Gets the session generation seed.</summary>
    public ulong Seed { get; }

    /// <summary>Gets the one-based starting/top floor.</summary>
    public int StartFloor { get; }

    /// <summary>Gets the lazily created corridors by floor number.</summary>
    public Dictionary<int, CorridorNode> Floors { get; } = new();

    /// <summary>Gets all generated sections by section identifier.</summary>
    public Dictionary<string, SectionNode> Sections { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets all physical door endpoints by endpoint identifier.</summary>
    public Dictionary<string, DoorEndpoint> Endpoints { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets all currently connected bidirectional door links by link identifier.</summary>
    public Dictionary<string, DoorLink> Links { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the endpoint on the opposite side of a link.
    /// </summary>
    /// <param name="link">The link to traverse.</param>
    /// <param name="endpointId">The endpoint from which traversal starts.</param>
    /// <returns>The opposite door endpoint.</returns>
    /// <exception cref="ArgumentException">The endpoint does not belong to the link.</exception>
    public DoorEndpoint GetOtherEndpoint(DoorLink link, string endpointId)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);

        string otherId;
        if (string.Equals(link.EndpointAId, endpointId, StringComparison.Ordinal))
        {
            otherId = link.EndpointBId;
        }
        else if (string.Equals(link.EndpointBId, endpointId, StringComparison.Ordinal))
        {
            otherId = link.EndpointAId;
        }
        else
        {
            throw new ArgumentException("The endpoint does not belong to the supplied link.", nameof(endpointId));
        }

        return Endpoints[otherId];
    }
}
