using System.Numerics;

namespace RoomHorror.Game.Core;

/// <summary>
/// Identifies a position and orientation in the local coordinate system of a world section.
/// </summary>
public sealed record WorldPosition
{
    /// <summary>
    /// Initializes a new local section position.
    /// </summary>
    /// <param name="sectionId">The identifier of the containing section.</param>
    /// <param name="localPosition">The position in section-local coordinates.</param>
    /// <param name="localRotation">The rotation in section-local coordinates.</param>
    public WorldPosition(string sectionId, Vector3 localPosition, Quaternion localRotation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);

        SectionId = sectionId;
        LocalPosition = localPosition;
        LocalRotation = localRotation;
    }

    /// <summary>
    /// Gets the identifier of the containing section.
    /// </summary>
    public string SectionId { get; }

    /// <summary>
    /// Gets the position in section-local coordinates.
    /// </summary>
    public Vector3 LocalPosition { get; }

    /// <summary>
    /// Gets the rotation in section-local coordinates.
    /// </summary>
    public Quaternion LocalRotation { get; }
}
