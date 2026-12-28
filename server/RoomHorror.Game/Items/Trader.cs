using System.Numerics;
using RoomHorror.Game.Core;

namespace RoomHorror.Game.Items;

/// <summary>The trader who sits behind a hatch in the wall by the elevator on every fifth floor.</summary>
public static class Trader
{
    /// <summary>The distance between two floors with a trader.</summary>
    public const int FloorStep = 5;

    /// <summary>How close a customer has to come.</summary>
    public const float Reach = 2.2f;

    /// <summary>Gets the place of the hatch; the client builds it there (CorridorInterior.addTrader).</summary>
    public static Vector3 Position { get; } = new(1.9f, 0f, -15.5f);

    /// <summary>Tests whether a section has a trader.</summary>
    /// <param name="section">The section.</param>
    /// <returns><see langword="true"/> for the corridors of floors 5, 10, 15 and so on.</returns>
    public static bool IsIn(SectionNode section) => section is CorridorNode && section.FloorNumber % FloorStep == 0;

    /// <summary>Tests whether a player can trade from a position.</summary>
    /// <param name="section">The section of the player.</param>
    /// <param name="position">The floor position of the player.</param>
    /// <returns><see langword="true"/> when the hatch is within reach.</returns>
    public static bool IsWithinReach(SectionNode section, Vector3 position) =>
        IsIn(section) && Vector3.Distance(position, Position) <= Reach;
}
