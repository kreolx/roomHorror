using System.Numerics;
using RoomHorror.Game.Core;

namespace RoomHorror.Game.Movement;

/// <summary>An axis-aligned area on the floor plane of a section.</summary>
public readonly record struct FloorRect(float MinX, float MaxX, float MinZ, float MaxZ)
{
    /// <summary>Tests whether a floor position lies inside the area, edges included.</summary>
    public bool Contains(Vector3 position) =>
        position.X >= MinX && position.X <= MaxX && position.Z >= MinZ && position.Z <= MaxZ;
}

/// <summary>
/// Simplified collision geometry of the section templates. All areas constrain the capsule <em>center</em>, so they
/// are already shrunk (or, for obstacles, grown) by <see cref="CapsuleRadius"/>.
/// The client mirrors these values in src/gameplay/movement.ts; change both together.
/// </summary>
public static class SectionGeometry
{
    /// <summary>The character capsule radius.</summary>
    public const float CapsuleRadius = 0.3f;

    /// <summary>The character capsule height.</summary>
    public const float CapsuleHeight = 1.8f;

    /// <summary>How far from the doorway axis a capsule center can be while passing through a 1.35-wide opening.</summary>
    public const float DoorwayHalfWidth = 0.375f;

    /// <summary>Depth of the doorway strip, measured inwards from the door plane.</summary>
    public const float DoorwayDepth = 0.5f;

    private static readonly FloorRect Corridor = new(-1.61f, 1.61f, -16.61f, 16.61f);
    private static readonly FloorRect ElevatorOpening = new(-0.58f, 0.58f, -17.45f, -16.55f);
    private static readonly FloorRect ElevatorCabin = new(-1.13f, 1.13f, -19.13f, -17.39f);

    private static readonly FloorRect[] ApartmentAreas = [new(-2.11f, 2.11f, -2.11f, 2.11f)];

    private static readonly FloorRect[] ApartmentObstacles =
    [
        new(-1.32f, 1.32f, -2.6f, -1.35f), // kitchen table with two chairs under the window
        new(1.38f, 2.7f, -2.6f, -0.55f), // sofa
        new(-2.7f, -1.56f, -2.6f, -0.8f), // wardrobe at the west wall
        new(-2.65f, -0.85f, 1.56f, 2.7f), // wardrobe at the south wall
        new(0.85f, 2.55f, 1.66f, 2.7f), // sideboard
    ];

    /// <summary>Tests whether a position is inside the elevator cabin of a corridor.</summary>
    public static bool IsInsideElevator(SectionType sectionType, Vector3 position) =>
        sectionType == SectionType.Corridor && position.Z <= -17.2f;

    /// <summary>Moves someone out of the elevator doorway, to the nearer side, before its doors close.</summary>
    public static Vector3 ClearElevatorDoorway(Vector3 position)
    {
        if (position.Z >= Corridor.MinZ || position.Z <= ElevatorCabin.MaxZ)
        {
            return position;
        }

        bool isInside = position.Z < (Corridor.MinZ + ElevatorCabin.MaxZ) / 2f;
        return position with { Z = isInside ? ElevatorCabin.MaxZ - 0.05f : Corridor.MinZ + 0.05f };
    }

    /// <summary>Tests whether a position is close enough to use the street exit at the +Z end of the ground floor.</summary>
    public static bool IsAtStreetExit(SectionNode section, Vector3 position) =>
        section is CorridorNode { HasStreetExit: true } && position.Z >= 14.6f;

    /// <summary>Gets the place where a character appears after coming through a door.</summary>
    public static Vector3 ArrivalPoint(DoorEndpoint door) =>
        door.LocalTransform.LocalPosition + (InwardNormal(door) * 0.7f);

    /// <summary>Gets the yaw which looks along a floor direction.</summary>
    public static float YawTowards(Vector3 direction) => MathF.Atan2(-direction.X, -direction.Z);

    /// <summary>Gets the floor direction of a yaw.</summary>
    public static Vector3 Forward(float yaw) => new(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));

    /// <summary>Gets the inward normal of a door.</summary>
    public static Vector3 InwardNormal(DoorEndpoint door) =>
        Vector3.Normalize(Vector3.Transform(Vector3.UnitX, door.LocalTransform.LocalRotation));

    /// <summary>Gets the horizontal axis along the door leaf.</summary>
    public static Vector3 LeafAxis(DoorEndpoint door) =>
        Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, door.LocalTransform.LocalRotation));

    /// <summary>Tests whether characters may cross a door in its current state.</summary>
    public static bool IsPassable(DoorState state) => state is DoorState.Open or DoorState.Blocked;

    /// <summary>Tests whether a capsule center can stand at a position.</summary>
    public static bool IsWalkable(
        SectionType sectionType, IReadOnlyList<DoorEndpoint> doors, Vector3 position, bool isElevatorClosed = false)
    {
        foreach (DoorEndpoint door in doors)
        {
            if (door.State == DoorState.Closed)
            {
                continue;
            }

            Vector3 delta = position - door.LocalTransform.LocalPosition;
            float depth = Vector3.Dot(delta, InwardNormal(door));
            if (depth is >= 0f and <= DoorwayDepth &&
                MathF.Abs(Vector3.Dot(delta, LeafAxis(door))) <= DoorwayHalfWidth)
            {
                return true;
            }
        }

        if (sectionType == SectionType.Corridor)
        {
            return Corridor.Contains(position) || ElevatorCabin.Contains(position) ||
                (!isElevatorClosed && ElevatorOpening.Contains(position));
        }

        return ApartmentAreas.Any(area => area.Contains(position)) &&
            !ApartmentObstacles.Any(obstacle => obstacle.Contains(position));
    }

    /// <summary>Finds the passable door whose plane is crossed by a small move, if any.</summary>
    public static DoorEndpoint? FindCrossedDoor(IReadOnlyList<DoorEndpoint> doors, Vector3 from, Vector3 to)
    {
        foreach (DoorEndpoint door in doors)
        {
            if (!IsPassable(door.State))
            {
                continue;
            }

            Vector3 normal = InwardNormal(door);
            Vector3 delta = to - door.LocalTransform.LocalPosition;
            if (Vector3.Dot(from - door.LocalTransform.LocalPosition, normal) >= 0f &&
                Vector3.Dot(delta, normal) < 0f &&
                MathF.Abs(Vector3.Dot(delta, LeafAxis(door))) <= DoorwayHalfWidth)
            {
                return door;
            }
        }

        return null;
    }
}
