using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;

namespace RoomHorror.Game.Items;

/// <summary>What a player can find in a box.</summary>
public enum CrateLoot
{
    /// <summary>The box is empty.</summary>
    Nothing,

    /// <summary>A battery for the flashlight.</summary>
    Battery,

    /// <summary>A bottle of water, which restores stamina.</summary>
    Water,

    /// <summary>A flashbang.</summary>
    Grenade
}

/// <summary>A cardboard box which can be searched once.</summary>
/// <param name="Id">The match-unique identifier.</param>
/// <param name="SectionId">The section where the box stands.</param>
/// <param name="Position">The section-local position.</param>
/// <param name="Loot">The content; clients learn it only by searching.</param>
public sealed record Crate(string Id, string SectionId, Vector3 Position, CrateLoot Loot)
{
    /// <summary>Gets a value indicating whether somebody has already emptied the box.</summary>
    public bool IsOpened { get; internal set; }
}

/// <summary>Scatters boxes over sections. Places and contents depend only on the match seed and the section.</summary>
public sealed class CrateService(WorldGraph world, GameBalanceConfig config)
{
    // Boxes do not collide with anyone, so they stand where nobody walks: at walls and between furniture.
    // The client keeps bulky decoration away from the corridor places (CorridorInterior.addClutter).
    private static readonly Vector3[] CorridorPlaces =
    [
        new(-1.66f, 0f, -9f), new(1.66f, 0f, -9f),
        new(-1.66f, 0f, 0f), new(1.66f, 0f, 0f),
        new(-1.66f, 0f, 9f), new(1.66f, 0f, 9f),
    ];

    private static readonly Vector3[] ApartmentPlaces =
    [
        new(0f, 0f, -1.93f), // under the kitchen table
        new(1.33f, 0f, -2.15f), // between a chair and the sofa
        new(-1.42f, 0f, -2.15f), // between a chair and the wardrobe
        new(-2.15f, 0f, 1.2f), // in the corner by the door
        new(-1.3f, 0f, 1.62f), // in front of the wardrobe
    ];

    private readonly Dictionary<string, Crate[]> _cratesBySection = new(StringComparer.Ordinal);

    /// <summary>Gets the boxes of a section.</summary>
    /// <param name="section">The section.</param>
    /// <returns>All boxes, including the searched ones.</returns>
    public IReadOnlyList<Crate> In(SectionNode section)
    {
        if (!_cratesBySection.TryGetValue(section.Id, out Crate[]? crates))
        {
            crates = Scatter(section);
            _cratesBySection.Add(section.Id, crates);
        }

        return crates;
    }

    /// <summary>Finds a box within reach.</summary>
    /// <param name="crateId">The box.</param>
    /// <param name="section">The section of the player.</param>
    /// <param name="position">The floor position of the player.</param>
    /// <returns>The box, or <see langword="null"/> when there is none within reach.</returns>
    public Crate? FindWithinReach(string crateId, SectionNode section, Vector3 position) =>
        In(section).FirstOrDefault(crate => crate.Id == crateId &&
            Vector3.Distance(crate.Position, position) <= config.PickupDistance);

    /// <summary>Marks a box as searched.</summary>
    /// <param name="crate">The box.</param>
    public void Open(Crate crate) => crate.IsOpened = true;

    private Crate[] Scatter(SectionNode section)
    {
        var random = new Random(StableSeed(section.Id));
        bool isCorridor = section.SectionType == SectionType.Corridor;
        Vector3[] places = [.. isCorridor ? CorridorPlaces : ApartmentPlaces];
        int count = isCorridor
            ? random.Next(config.CorridorCratesMin, config.CorridorCratesMax + 1)
            : random.Next(config.ApartmentCratesMin, config.ApartmentCratesMax + 1);
        random.Shuffle(places);
        return places.Take(count)
            .Select((place, index) => new Crate($"{section.Id}:crate:{index}", section.Id, place, Roll(random)))
            .ToArray();
    }

    private CrateLoot Roll(Random random)
    {
        float roll = random.NextSingle();
        return roll < config.CrateBatteryChance ? CrateLoot.Battery
            : roll < config.CrateBatteryChance + config.CrateWaterChance ? CrateLoot.Water
            : roll < config.CrateBatteryChance + config.CrateWaterChance + config.CrateGrenadeChance ? CrateLoot.Grenade
            : CrateLoot.Nothing;
    }

    /// <summary>string.GetHashCode differs between processes, so the seed uses FNV-1a.</summary>
    private int StableSeed(string text)
    {
        uint hash = 2166136261u ^ (uint)world.Seed ^ (uint)(world.Seed >> 32);
        foreach (char symbol in text)
        {
            hash = unchecked((hash ^ symbol) * 16777619u);
        }

        return unchecked((int)hash);
    }
}
