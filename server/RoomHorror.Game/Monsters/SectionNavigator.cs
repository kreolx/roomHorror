using System.Numerics;
using RoomHorror.Game.Core;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Monsters;

/// <summary>Finds a way around the walls and furniture of one section on a precomputed grid.</summary>
internal static class SectionNavigator
{
    private const float CellSize = 0.2f;
    private const float MinX = -2.2f;
    private const float MinZ = -19.2f;
    private const int Columns = 23;
    private const int Rows = 180;
    private static readonly DoorEndpoint[] NoDoors = [];
    private static readonly bool[] CorridorGrid = BuildGrid(SectionType.Corridor);
    private static readonly bool[] ApartmentGrid = BuildGrid(SectionType.Apartment);

    /// <summary>Tests whether a point is walkable with every door closed.</summary>
    public static bool IsFree(SectionType type, Vector3 point) => SectionGeometry.IsWalkable(type, NoDoors, point);

    /// <summary>Gets the next point to walk straight to on the way to the target.</summary>
    public static Vector3 NextWaypoint(SectionType type, Vector3 from, Vector3 to)
    {
        if (IsStraightPathFree(type, from, to))
        {
            return to;
        }

        bool[] grid = type == SectionType.Corridor ? CorridorGrid : ApartmentGrid;
        int start = FindNearestCell(grid, from);
        int goal = FindNearestCell(grid, to);

        // Search from the goal, so that following "next" from the start leads there.
        var next = new Dictionary<int, int> { [goal] = goal };
        var queue = new Queue<int>([goal]);
        while (queue.TryDequeue(out int cell) && !next.ContainsKey(start))
        {
            foreach (int neighbor in GetNeighbors(cell))
            {
                if (grid[neighbor] && next.TryAdd(neighbor, cell))
                {
                    queue.Enqueue(neighbor);
                }
            }
        }

        Vector3 waypoint = GetCenter(start);
        for (int cell = start; cell != goal && next.TryGetValue(cell, out int following); cell = following)
        {
            Vector3 center = GetCenter(following);
            if (!IsStraightPathFree(type, from, center))
            {
                break;
            }

            waypoint = center;
        }

        return waypoint;
    }

    private static bool IsStraightPathFree(SectionType type, Vector3 from, Vector3 to)
    {
        int samples = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(from, to) / 0.1f));
        for (int index = 1; index <= samples; index++)
        {
            if (!IsFree(type, Vector3.Lerp(from, to, index / (float)samples)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool[] BuildGrid(SectionType type) =>
        Enumerable.Range(0, Columns * Rows).Select(cell => IsFree(type, GetCenter(cell))).ToArray();

    private static Vector3 GetCenter(int cell) =>
        new(MinX + (cell % Columns * CellSize), 0f, MinZ + (cell / Columns * CellSize));

    private static int FindNearestCell(bool[] grid, Vector3 point) => Enumerable.Range(0, grid.Length)
        .Where(cell => grid[cell])
        .MinBy(cell => Vector3.DistanceSquared(GetCenter(cell), point));

    private static IEnumerable<int> GetNeighbors(int cell)
    {
        int column = cell % Columns;
        int row = cell / Columns;
        if (column > 0) yield return cell - 1;
        if (column < Columns - 1) yield return cell + 1;
        if (row > 0) yield return cell - Columns;
        if (row < Rows - 1) yield return cell + Columns;
    }
}
