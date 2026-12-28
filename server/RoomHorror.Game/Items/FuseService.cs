using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;

namespace RoomHorror.Game.Items;

/// <summary>An elevator fuse lying somewhere in the world.</summary>
/// <param name="Id">The match-unique identifier.</param>
/// <param name="SectionId">The section where the fuse lies.</param>
/// <param name="Position">The section-local position.</param>
public sealed record FuseItem(string Id, string SectionId, Vector3 Position);

/// <summary>
/// Places fuses in apartments when a human sees them for the first time. The rooms right behind the corridor never
/// have one: otherwise a player could leave the door open, grab the fuse and be in the elevator at once. Every empty
/// room behind them raises the chance of the next one on the same floor, so the search is bounded.
/// </summary>
public sealed class FuseService(WorldGraph world, GameBalanceConfig config)
{
    private static readonly Vector3[] HidingPlaces =
    [
        new(0.3f, 0.77f, -1.85f), // on the kitchen table
        new(1.7f, 0.92f, 2.1f), // on the sideboard
        new(1.95f, 0.5f, -1.5f), // on the sofa
        new(-0.8f, 0.48f, -1.95f), // on a chair
        new(2.2f, 0.04f, 1.3f), // on the floor in the corner
    ];

    private readonly Random _random = new(unchecked((int)(world.Seed ^ (world.Seed >> 32)) ^ 0x46555345));
    private readonly HashSet<string> _searchedApartmentIds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> _emptyInARowByFloor = [];
    private readonly Dictionary<string, FuseItem> _items = new(StringComparer.Ordinal);
    private int _lastId;

    /// <summary>Decides once whether an apartment contains a fuse.</summary>
    /// <param name="section">The section a human has just entered.</param>
    public void Reveal(SectionNode section)
    {
        if (section is not ApartmentNode apartment || IsNextToCorridor(apartment) || !_searchedApartmentIds.Add(section.Id))
        {
            return;
        }

        int emptyInARow = _emptyInARowByFloor.GetValueOrDefault(section.FloorNumber);
        if (_random.NextSingle() < config.FuseBaseChance + (config.FuseChanceStep * emptyInARow))
        {
            _emptyInARowByFloor[section.FloorNumber] = 0;
            Place(section.Id, HidingPlaces[_random.Next(HidingPlaces.Length)]);
        }
        else
        {
            _emptyInARowByFloor[section.FloorNumber] = emptyInARow + 1;
        }
    }

    private bool IsNextToCorridor(ApartmentNode apartment) =>
        apartment.ParentApartmentId is null || apartment.DoorEndpointIds
            .Select(id => world.Endpoints[id])
            .Any(door => door.LinkId is not null &&
                world.Sections[world.GetOtherEndpoint(world.Links[door.LinkId], door.Id).SectionId] is CorridorNode);

    /// <summary>Puts a fuse into the world, for example when its carrier is caught.</summary>
    /// <param name="sectionId">The section.</param>
    /// <param name="position">The section-local position.</param>
    /// <returns>The placed fuse.</returns>
    public FuseItem Place(string sectionId, Vector3 position)
    {
        var item = new FuseItem($"fuse:{++_lastId}", sectionId, position);
        _items.Add(item.Id, item);
        return item;
    }

    /// <summary>Gets the fuses lying in a section.</summary>
    /// <param name="sectionId">The section.</param>
    /// <returns>The fuses in the order they appeared.</returns>
    public IReadOnlyList<FuseItem> In(string sectionId) =>
        _items.Values.Where(item => item.SectionId == sectionId).ToArray();

    /// <summary>Takes a fuse if it is within reach.</summary>
    /// <param name="itemId">The fuse.</param>
    /// <param name="sectionId">The section of the player.</param>
    /// <param name="position">The floor position of the player.</param>
    /// <returns>The taken fuse, or <see langword="null"/> when it is gone or too far away.</returns>
    public FuseItem? Take(string itemId, string sectionId, Vector3 position)
    {
        if (!_items.TryGetValue(itemId, out FuseItem? item) || item.SectionId != sectionId ||
            Vector2.Distance(new(item.Position.X, item.Position.Z), new(position.X, position.Z)) > config.PickupDistance)
        {
            return null;
        }

        _items.Remove(itemId);
        return item;
    }
}
