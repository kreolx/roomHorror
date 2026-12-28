namespace RoomHorror.Game.Core;

/// <summary>
/// Represents a bidirectional connection between two physical door endpoints.
/// </summary>
public sealed class DoorLink
{
    /// <summary>
    /// Initializes a new door link.
    /// </summary>
    /// <param name="id">The session-unique link identifier.</param>
    /// <param name="endpointAId">The first endpoint identifier.</param>
    /// <param name="endpointBId">The second endpoint identifier.</param>
    /// <param name="kind">The connection classification.</param>
    public DoorLink(string id, string endpointAId, string endpointBId, LinkKind kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointAId);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointBId);

        if (string.Equals(endpointAId, endpointBId, StringComparison.Ordinal))
        {
            throw new ArgumentException("A door link requires two distinct endpoints.", nameof(endpointBId));
        }

        Id = id;
        EndpointAId = endpointAId;
        EndpointBId = endpointBId;
        Kind = kind;
    }

    /// <summary>Gets the session-unique link identifier.</summary>
    public string Id { get; }

    /// <summary>Gets the first endpoint identifier.</summary>
    public string EndpointAId { get; }

    /// <summary>Gets the second endpoint identifier.</summary>
    public string EndpointBId { get; }

    /// <summary>Gets the connection classification.</summary>
    public LinkKind Kind { get; internal set; }

    /// <summary>Gets the monotonically increasing link revision.</summary>
    public int Revision { get; internal set; }
}
