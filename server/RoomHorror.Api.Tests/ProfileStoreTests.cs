using RoomHorror.Api.Economy;
using Xunit;

namespace RoomHorror.Api.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"room-horror-{Guid.NewGuid():N}", "profiles.json");
    private readonly EconomyConfig _config = new() { StartingCoins = 100, BatteryPrice = 30, WaterPrice = 20 };

    public void Dispose()
    {
        if (Directory.Exists(Path.GetDirectoryName(_path)))
        {
            Directory.Delete(Path.GetDirectoryName(_path)!, recursive: true);
        }
    }

    [Fact]
    public void RepeatedPurchaseIsPaidOnceAndDebtIsImpossible()
    {
        var store = new ProfileStore(null, _config);
        string id = store.Create().Profile.Id;
        store.Buy(id, "one", "Battery");
        store.Buy(id, "one", "Battery");
        Assert.Equal((70, new Supplies(1, 0)), (store.Find(id)!.Coins, store.Find(id)!.Stash));

        store.Buy(id, "two", "Battery");
        store.Buy(id, "three", "Battery");
        Assert.Throws<EconomyException>(() => store.Buy(id, "four", "Water"));
        Assert.Throws<EconomyException>(() => store.Buy(id, "five", "Flashlight"));
        Assert.Equal((10, new Supplies(3, 0)), (store.Find(id)!.Coins, store.Find(id)!.Stash));
    }

    [Fact]
    public void ParallelPurchasesCannotOverspend()
    {
        var store = new ProfileStore(null, _config);
        string id = store.Create().Profile.Id;
        Parallel.For(0, 50, index =>
        {
            try
            {
                store.Buy(id, $"{index}", "Water");
            }
            catch (EconomyException)
            {
                // Only five of them can be paid.
            }
        });

        Assert.Equal((0, new Supplies(0, 5)), (store.Find(id)!.Coins, store.Find(id)!.Stash));
    }

    [Fact]
    public void RestartKeepsProfilesAndReturnsItemsFromInterruptedMatches()
    {
        var store = new ProfileStore(_path, _config);
        (PlayerProfile profile, string token) = store.Create();
        store.Buy(profile.Id, "one", "Battery");
        store.Rename(profile.Id, "  Анна   К ");
        Assert.Equal(new Supplies(1, 0), store.TakeToMatch(profile.Id, "match", 3));
        Assert.Equal(new Supplies(1, 0), store.TakeToMatch(profile.Id, "match", 3));
        Assert.Equal(default, store.TakeToMatch(profile.Id, "another", 3));

        PlayerProfile restored = new ProfileStore(_path, _config).FindByToken(token)!;
        Assert.Equal(("Анна К", 70, new Supplies(1, 0)), (restored.Name, restored.Coins, restored.Stash));
        Assert.Empty(restored.TakenToMatches);
        Assert.DoesNotContain(token, File.ReadAllText(_path));
    }

    [Fact]
    public void RewardsCountOnceAndDecideTheRanking()
    {
        var store = new ProfileStore(null, _config);
        string first = store.Create().Profile.Id;
        string second = store.Create().Profile.Id;
        store.Create();
        store.Reward(first, "match:catch", "Catch", 40, catches: 1);
        store.Reward(first, "match:catch", "Catch", 40, catches: 1);
        store.Reward(second, "match:escape", "Escape", 60, escapes: 1);
        store.Buy(second, "one", "Battery");

        Assert.Equal([second, first], store.Ranking().Select(profile => profile.Id));
        Assert.Equal((40, 1), (store.Find(first)!.Score, store.Find(first)!.Catches));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" x ")]
    [InlineData("<b>name</b>")]
    [InlineData("a name which is too long")]
    public void BadNamesAreRejected(string name)
    {
        var store = new ProfileStore(null, _config);
        Assert.Throws<EconomyException>(() => store.Rename(store.Create().Profile.Id, name));
    }
}
