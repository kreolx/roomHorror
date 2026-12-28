using System.Collections.Immutable;

namespace RoomHorror.Api.Economy;

/// <summary>Consumables of every kind.</summary>
public readonly record struct Supplies(int Batteries, int Water, int Grenades = 0)
{
    public static Supplies operator +(Supplies left, Supplies right) =>
        new(left.Batteries + right.Batteries, left.Water + right.Water, left.Grenades + right.Grenades);

    public static Supplies operator -(Supplies left, Supplies right) =>
        new(left.Batteries - right.Batteries, left.Water - right.Water, left.Grenades - right.Grenades);

    public static Supplies Min(Supplies left, Supplies right) =>
        new(
            Math.Min(left.Batteries, right.Batteries), Math.Min(left.Water, right.Water), Math.Min(left.Grenades, right.Grenades));
}

/// <summary>One change of a wallet. The ID is unique per profile, so a repeated operation is recognised.</summary>
public sealed record LedgerEntry(string Id, string Reason, int Coins, DateTimeOffset AtUtc);

/// <summary>Everything the server remembers about a player between matches.</summary>
public sealed record PlayerProfile
{
    public required string Id { get; init; }

    /// <summary>SHA-256 of the session token. The token itself is known only to the browser of the player.</summary>
    public required string TokenHash { get; init; }

    public required string Name { get; init; }
    public required int Coins { get; init; }
    public Supplies Stash { get; init; }

    /// <summary>Coins earned in matches. Purchases do not lower it, so it is what the leaderboard compares.</summary>
    public int Score { get; init; }
    public int Escapes { get; init; }
    public int Catches { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>Items taken into matches which are still running, by match.</summary>
    public ImmutableDictionary<string, Supplies> TakenToMatches { get; init; } = ImmutableDictionary<string, Supplies>.Empty;

    /// <summary>The latest operations, oldest first.</summary>
    public ImmutableList<LedgerEntry> Ledger { get; init; } = [];
}

/// <summary>A purchase or another request which breaks the rules; the message is meant for the player.</summary>
public sealed class EconomyException(string message) : Exception(message);
