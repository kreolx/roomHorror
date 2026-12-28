using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RoomHorror.Api.Economy;

/// <summary>
/// Profiles, wallets and purchases. Every change is written to disk before anyone can see it, and either happens
/// completely or not at all. One file is enough for one server; a database can replace it behind the same methods.
/// </summary>
public sealed class ProfileStore
{
    public const string BatteryItemType = "Battery";
    public const string WaterItemType = "Water";
    public const string GrenadeItemType = "Grenade";
    public const int MaxNameLength = 16;
    private const int MinNameLength = 2;
    private const int MaxLedgerEntries = 200;
    private static readonly JsonSerializerOptions FileFormat = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string? _path;
    private readonly EconomyConfig _config;
    private ImmutableDictionary<string, PlayerProfile> _profiles = ImmutableDictionary<string, PlayerProfile>.Empty;

    /// <summary>Loads the profiles.</summary>
    /// <param name="path">The file, or <see langword="null"/> to keep everything in memory.</param>
    /// <param name="config">Prices and rewards.</param>
    public ProfileStore(string? path, EconomyConfig config)
    {
        _path = path;
        _config = config;
        if (path is null || !File.Exists(path))
        {
            return;
        }

        PlayerProfile[] saved = JsonSerializer.Deserialize<PlayerProfile[]>(File.ReadAllText(path)) ?? [];

        // Matches do not survive a restart, so whatever was taken into them comes back.
        _profiles = saved.Select(profile => profile with
        {
            Stash = profile.TakenToMatches.Values.Aggregate(profile.Stash, (total, taken) => total + taken),
            TakenToMatches = ImmutableDictionary<string, Supplies>.Empty
        }).ToImmutableDictionary(profile => profile.Id);
    }

    public EconomyConfig Config => _config;

    public PlayerProfile? Find(string profileId) => _profiles.GetValueOrDefault(profileId);

    public PlayerProfile? FindByToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        string hash = Hash(token);
        return _profiles.Values.FirstOrDefault(profile => profile.TokenHash == hash);
    }

    /// <summary>Creates a profile for a new browser.</summary>
    /// <returns>The profile and the secret token which proves its ownership.</returns>
    public (PlayerProfile Profile, string Token) Create()
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var profile = new PlayerProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            TokenHash = Hash(token),
            Name = $"Tenant {RandomNumberGenerator.GetInt32(1000, 10000)}",
            Coins = _config.StartingCoins,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        lock (_gate)
        {
            Commit(_profiles.Add(profile.Id, profile));
        }

        return (profile, token);
    }

    public PlayerProfile Rename(string profileId, string? name)
    {
        string trimmed = string.Join(' ', (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (trimmed.Length is < MinNameLength or > MaxNameLength ||
            !trimmed.All(symbol => char.IsLetterOrDigit(symbol) || symbol is ' ' or '-' or '_'))
        {
            throw new EconomyException($"A name has {MinNameLength} to {MaxNameLength} letters, digits, spaces, '-' or '_'.");
        }

        return Update(profileId, profile => profile with { Name = trimmed });
    }

    /// <summary>Everything that is sold, with its price; the same in the lobby and at a trader.</summary>
    public static IReadOnlyList<(string ItemType, int Price)> PriceList(EconomyConfig config) =>
    [
        (BatteryItemType, config.BatteryPrice), (WaterItemType, config.WaterPrice), (GrenadeItemType, config.GrenadePrice)
    ];

    /// <summary>One item of a kind.</summary>
    public static Supplies OneOf(string itemType) => itemType switch
    {
        BatteryItemType => new Supplies(1, 0),
        WaterItemType => new Supplies(0, 1),
        GrenadeItemType => new Supplies(0, 0, 1),
        _ => throw new EconomyException("This is not for sale.")
    };

    /// <summary>Pays for an item which the player gets at once, in a match. A repeated operation ID costs nothing.</summary>
    public PlayerProfile PayTrader(string profileId, string operationId, string itemType)
    {
        _ = OneOf(itemType);
        return Update(profileId, profile => Pay(profile, $"trader:{operationId}", itemType));
    }

    /// <summary>Buys one item. A repeated operation ID returns the current profile and costs nothing.</summary>
    public PlayerProfile Buy(string profileId, string operationId, string itemType)
    {
        Supplies item = OneOf(itemType);
        string entryId = $"purchase:{operationId}";
        return Update(profileId, profile =>
        {
            PlayerProfile paid = Pay(profile, entryId, itemType);
            if (ReferenceEquals(paid, profile))
            {
                return profile;
            }

            // Only the bought kind can exceed the limit: the others may be above it after an escape.
            Supplies stash = profile.Stash + item;
            if ((item.Batteries * stash.Batteries) + (item.Water * stash.Water) + (item.Grenades * stash.Grenades) > _config.StashLimit)
            {
                throw new EconomyException($"You cannot store more than {_config.StashLimit} of these.");
            }

            return paid with { Stash = stash };
        });
    }

    /// <summary>Moves items from the stash into a match. Repeating it for the same match changes nothing.</summary>
    /// <returns>What the player carries into the match.</returns>
    public Supplies TakeToMatch(string profileId, string matchId, int maxOfEachKind)
    {
        PlayerProfile updated = Update(profileId, profile =>
        {
            if (profile.TakenToMatches.ContainsKey(matchId))
            {
                return profile;
            }

            Supplies taken = Supplies.Min(profile.Stash, new Supplies(maxOfEachKind, maxOfEachKind, maxOfEachKind));
            return profile with { Stash = profile.Stash - taken, TakenToMatches = profile.TakenToMatches.Add(matchId, taken) };
        });
        return updated.TakenToMatches[matchId];
    }

    /// <summary>Ends the participation in a match and puts what is left into the stash; only the first call counts.</summary>
    public void ReturnFromMatch(string profileId, string matchId, Supplies left) =>
        Update(profileId, profile => !profile.TakenToMatches.ContainsKey(matchId) ? profile : profile with
        {
            Stash = profile.Stash + left,
            TakenToMatches = profile.TakenToMatches.Remove(matchId)
        });

    /// <summary>Pays for an achievement once.</summary>
    /// <param name="profileId">The profile.</param>
    /// <param name="entryId">Identifies the achievement; a second payment with the same ID is ignored.</param>
    /// <param name="reason">The text for the ledger.</param>
    /// <param name="coins">The amount.</param>
    /// <param name="escapes">How many escapes to add to the statistics.</param>
    /// <param name="catches">How many catches to add to the statistics.</param>
    public void Reward(string profileId, string entryId, string reason, int coins, int escapes = 0, int catches = 0) =>
        Update(profileId, profile => HasEntry(profile, entryId) ? profile : AddEntry(profile, entryId, reason, coins) with
        {
            Score = profile.Score + coins,
            Escapes = profile.Escapes + escapes,
            Catches = profile.Catches + catches
        });

    /// <summary>Gets everyone who has earned something, the best first.</summary>
    public IReadOnlyList<PlayerProfile> Ranking() => _profiles.Values
        .Where(profile => profile.Score > 0)
        .OrderByDescending(profile => profile.Score)
        .ThenByDescending(profile => profile.Escapes)
        .ThenBy(profile => profile.CreatedAtUtc)
        .ToArray();

    /// <summary>Takes the price from the wallet; returns the same profile when it has already been paid.</summary>
    private PlayerProfile Pay(PlayerProfile profile, string entryId, string itemType)
    {
        if (HasEntry(profile, entryId))
        {
            return profile;
        }

        int price = PriceList(_config).Single(offer => offer.ItemType == itemType).Price;
        return profile.Coins < price
            ? throw new EconomyException("Not enough coins. Escape or catch somebody to earn more.")
            : AddEntry(profile, entryId, $"Bought {itemType}", -price);
    }

    private static bool HasEntry(PlayerProfile profile, string entryId) => profile.Ledger.Any(entry => entry.Id == entryId);

    private static PlayerProfile AddEntry(PlayerProfile profile, string entryId, string reason, int coins)
    {
        ImmutableList<LedgerEntry> ledger = profile.Ledger.Add(new LedgerEntry(entryId, reason, coins, DateTimeOffset.UtcNow));
        return profile with
        {
            Coins = profile.Coins + coins,
            Ledger = ledger.Count > MaxLedgerEntries ? ledger.RemoveAt(0) : ledger
        };
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private PlayerProfile Update(string profileId, Func<PlayerProfile, PlayerProfile> change)
    {
        lock (_gate)
        {
            PlayerProfile current = Find(profileId) ?? throw new EconomyException("The profile does not exist.");
            PlayerProfile updated = change(current);
            if (!ReferenceEquals(updated, current))
            {
                Commit(_profiles.SetItem(profileId, updated));
            }

            return updated;
        }
    }

    /// <summary>Replaces the file in one step, so a crash leaves either the old or the new state.</summary>
    private void Commit(ImmutableDictionary<string, PlayerProfile> profiles)
    {
        if (_path is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            string temporary = _path + ".tmp";
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, profiles.Values, FileFormat);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
        }

        _profiles = profiles;
    }
}
