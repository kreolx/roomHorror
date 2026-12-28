namespace RoomHorror.Api.Economy;

/// <summary>Prices, limits and rewards; the section "Economy" of the server settings overrides them.</summary>
public sealed record EconomyConfig
{
    public int StartingCoins { get; init; } = 100;
    public int BatteryPrice { get; init; } = 30;
    public int WaterPrice { get; init; } = 20;
    public int GrenadePrice { get; init; } = 45;

    /// <summary>How many items of one kind can be bought in advance. Items brought out of a match may exceed it.</summary>
    public int StashLimit { get; init; } = 20;

    /// <summary>The reward for every floor between the start and the street. Starting on floor one is not worth anything.</summary>
    public int EscapeRewardPerFloor { get; init; } = 15;

    /// <summary>Floors above this number do not raise the reward.</summary>
    public int EscapeRewardMaxFloors { get; init; } = 20;

    public int CatchReward { get; init; } = 40;
    public int MonsterVictoryReward { get; init; } = 60;
    public int LeaderboardSize { get; init; } = 10;
}
