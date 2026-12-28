using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RoomHorror.Api.Economy;
using RoomHorror.Api.Lobby;
using RoomHorror.Api.Match;
using RoomHorror.Api.Networking;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Config;
using Xunit;

namespace RoomHorror.Api.Tests;

public sealed class MatchOrchestratorTests : IDisposable
{
    /// <summary>Keeps AI monsters away from tests about other rules.</summary>
    private static readonly GameBalanceConfig QuietBalance = new() { FirstMonsterDelaySeconds = float.MaxValue, FuseBaseChance = 1f };

    private readonly LobbyManager _lobby = new();
    private readonly EnvelopeSerializer _serializer = new();
    private RoomJoinResponse _owner;
    private MatchOrchestrator _match;
    private readonly Dictionary<FakeConnection, long> _inputTicks = new();

    public MatchOrchestratorTests()
    {
        _owner = _lobby.CreateRoom(new CreateRoomRequest { StartFloor = 5 });
        _match = CreateMatch(QuietBalance);
    }

    public void Dispose() => _match.Dispose();

    [Fact]
    public void MatchWaitsUntilEveryJoinedPlayerIsConnectedAndReady()
    {
        FakeConnection owner = Connect(_owner);
        RoomJoinResponse guestJoin = _lobby.JoinRoom(_owner.RoomCode);
        Ready(owner);
        Assert.Equal(MatchState.Waiting, State);

        FakeConnection guest = Connect(guestJoin);
        Assert.Equal(MatchState.Waiting, State);
        Ready(guest);

        Assert.Equal(MatchState.Running, State);
    }

    [Fact]
    public void MatchWithoutHumansDoesNotStart()
    {
        RoomJoinResponse room = _lobby.CreateRoom(new CreateRoomRequest { Role = PlayerRole.Monster });
        using var match = new MatchOrchestrator(
            _lobby.GetRequiredRoom(room.RoomCode), _lobby, _serializer, NullLogger<MatchOrchestrator>.Instance, QuietBalance, runTickLoop: false);
        var monster = new FakeConnection(room.PlayerId);
        match.Attach(monster);

        match.ProcessCommand(monster, Command("player.ready", new { ready = true }));

        Assert.Equal("HUMAN_REQUIRED", monster.Last("error.commandRejected").GetProperty("code").GetString());
        Assert.Equal(MatchState.Waiting, _lobby.GetSummary(room.RoomCode).State);
    }

    [Fact]
    public void LeavingADoorReleasesItsHold()
    {
        FakeConnection player = StartSolo();
        string door = OpenNearestDoor(player);
        Send(player, "door.hold", new { endpointId = door, hold = true });
        Walk(player, 160); // through the held door into the apartment
        Assert.StartsWith("apartment:", SectionOf(player));

        for (int tick = 0; tick < 20 * 20; tick++)
        {
            _match.AdvanceTick();
        }

        // The door has closed although "hold: false" was never sent; a late release is still harmless.
        Send(player, "door.hold", new { endpointId = door, hold = false });
        Assert.Empty(player.All("error.commandRejected"));
        Assert.All(DoorStates(player), state => Assert.Equal("Closed", state));
    }

    [Fact]
    public void PlayerSeesOnlyReachableSectionsAndPlayers()
    {
        RoomJoinResponse guestJoin = _lobby.JoinRoom(_owner.RoomCode);
        FakeConnection owner = Connect(_owner);
        FakeConnection guest = Connect(guestJoin);
        Ready(owner);
        Ready(guest);
        Assert.Single(guest.Last("entity.snapshot").GetProperty("entities").EnumerateArray());

        OpenNearestDoor(owner);
        Walk(owner, 160);
        Assert.StartsWith("apartment:", SectionOf(owner));
        for (int tick = 0; tick < 20 * 20; tick++)
        {
            _match.AdvanceTick();
        }

        Assert.Empty(guest.Last("entity.snapshot").GetProperty("entities").EnumerateArray());
        Assert.All(guest.All("world.teleport"), payload =>
            Assert.Equal(guestJoin.PlayerId, payload.GetProperty("playerId").GetString()));
    }

    [Fact]
    public void FloodOfInputsDoesNotIncreaseSpeed()
    {
        FakeConnection player = StartSolo();
        double startZ = PositionOf(player).GetProperty("z").GetDouble();
        for (int tick = 0; tick < 20; tick++)
        {
            for (int copy = 0; copy < 10; copy++)
            {
                Move(player, forward: 1);
            }

            _match.AdvanceTick();
        }

        double distance = startZ - PositionOf(player).GetProperty("z").GetDouble();
        Assert.InRange(distance, 2.5, 3.8); // one second of walking at 3 m/s plus the allowed burst
    }

    [Fact]
    public void PlayerStateAcknowledgesInputsAndKeepsFullPitchRange()
    {
        FakeConnection player = StartSolo();
        Move(player, forward: 0, lookY: -600);
        _match.AdvanceTick();
        _match.AdvanceTick();

        JsonElement state = player.Last("player.state");
        Assert.Equal(1, state.GetProperty("lastInputTick").GetInt64());
        double pitch = 2 * Math.Asin(state.GetProperty("position").GetProperty("localRotation").GetProperty("x").GetDouble());
        Assert.Equal(600 * 0.0022, pitch, 3);
    }

    [Fact]
    public void ReconnectReplacesTheOldConnectionAndRestoresTheSection()
    {
        FakeConnection first = StartSolo();
        var second = new FakeConnection(first.PlayerId);
        _match.Attach(second);
        _match.Detach(first);

        Assert.Equal(RealtimeCloseStatus.Replaced, first.CloseStatus);
        Assert.Equal("corridor:5", SectionOf(second));
        Assert.Equal("Running", second.Last("session.state").GetProperty("state").GetString());
        Send(second, "ping", new { });
        Assert.NotEmpty(second.All("pong"));
    }

    [Theory]
    [InlineData("BecomeMonster", 1)]
    [InlineData("ReturnToLobby", 0)]
    public void PlayerMonsterCatchesAndTheChoiceIsMadeOnce(string choice, int expectedMonsterRoles)
    {
        (FakeConnection human, FakeConnection monster) = StartHumanAndMonster();
        CatchHuman(human, monster);
        Assert.Equal("Caught", human.Last("player.state").GetProperty("status").GetString());
        Assert.Equal(monster.PlayerId, human.Last("player.caught").GetProperty("caughtById").GetString());
        Assert.Empty(monster.All("match.finished"));

        Send(human, "catch.choice", new { choice });
        Send(human, "catch.choice", new { choice });

        Assert.Equal(expectedMonsterRoles, monster.All("player.roleChanged").Count(role =>
            role.GetProperty("playerId").GetString() == human.PlayerId &&
            role.GetProperty("role").GetString() == "Monster"));
        Assert.Single(human.All("error.commandRejected"));
        Assert.Empty(monster.Last("match.finished").GetProperty("escapedPlayerIds").EnumerateArray());
        Assert.Equal(MatchState.Finished, _lobby.GetSummary(_owner.RoomCode).State);
    }

    [Fact]
    public void HumanEscapesThroughTheStreetExitOfTheGroundFloor()
    {
        RoomJoinResponse join = _lobby.CreateRoom(new CreateRoomRequest { StartFloor = 1 });
        using var match = new MatchOrchestrator(
            _lobby.GetRequiredRoom(join.RoomCode), _lobby, _serializer, NullLogger<MatchOrchestrator>.Instance,
            QuietBalance, runTickLoop: false);
        var human = new FakeConnection(join.PlayerId);
        match.Attach(human);
        match.ProcessCommand(human, Command("player.ready", new { ready = true }));
        match.ProcessCommand(human, Command("exit.use", new { }));
        Assert.Equal("EXIT_OUT_OF_RANGE", human.Last("error.commandRejected").GetProperty("code").GetString());

        for (int tick = 1; tick <= 120; tick++)
        {
            match.ProcessCommand(human, Command(
                "input.move", new { forward = -1f, strafe = 0f, look = new { x = 0f, y = 0f }, sprint = false, tick }));
            match.AdvanceTick();
        }

        match.ProcessCommand(human, Command("exit.use", new { }));

        Assert.Equal("Escaped", human.Last("player.state").GetProperty("status").GetString());
        Assert.Equal(join.PlayerId, Assert.Single(
            human.Last("match.finished").GetProperty("escapedPlayerIds").EnumerateArray()).GetString());
    }

    [Fact]
    public void LostHumanDoesNotKeepTheMatchForever()
    {
        (FakeConnection human, FakeConnection monster) = StartHumanAndMonster();
        _match.Detach(human);
        for (int tick = 0; tick < (QuietBalance.ReconnectSeconds * 20) - 5; tick++)
        {
            _match.AdvanceTick();
        }

        Assert.Empty(monster.All("match.finished"));
        for (int tick = 0; tick < 10; tick++)
        {
            _match.AdvanceTick();
        }

        Assert.Single(monster.All("match.finished"));
    }

    [Fact]
    public void MonstersHaveNoFlashlightAndCannotEscape()
    {
        (_, FakeConnection monster) = StartHumanAndMonster();
        Send(monster, "flashlight.setEnabled", new { enabled = true });
        Send(monster, "exit.use", new { });

        Assert.All(monster.All("error.commandRejected"), item =>
            Assert.Equal("ROLE_NOT_ALLOWED", item.GetProperty("code").GetString()));
        Assert.Equal(2, monster.All("error.commandRejected").Count());
    }

    [Fact]
    public void OneFuseCarriesTheElevatorOneFloorAndBurns()
    {
        FakeConnection player = StartSolo();
        WalkToZ(player, -18f);
        Send(player, "elevator.request", new { direction = "down" });
        Assert.Equal("FUSE_REQUIRED", player.Last("error.commandRejected").GetProperty("code").GetString());

        WalkToZ(player, 0f);
        string door = FindFuse(player);
        Assert.Single(player.Last("inventory.changed").GetProperty("items").EnumerateArray());
        LeaveApartment(player, door);
        WalkToZ(player, -18f);
        Send(player, "elevator.request", new { direction = "down" });
        Assert.Equal("Moving", player.Last("elevator.state").GetProperty("state").GetString());
        Assert.Equal("down", player.Last("elevator.state").GetProperty("direction").GetString());
        Assert.Empty(player.Last("inventory.changed").GetProperty("items").EnumerateArray());
        Send(player, "elevator.request", new { direction = "down" });
        Assert.Equal("ELEVATOR_BUSY", LastRejection(player));

        // The doors are closed: nobody can walk out before the arrival.
        FaceYaw(player, Math.PI);
        Walk(player, 20);
        Assert.Equal("corridor:5", SectionOf(player));
        Assert.True(PositionOf(player).GetProperty("z").GetDouble() < -17.3);

        AwaitArrival();
        Assert.Equal("corridor:4", SectionOf(player));
        Assert.Equal("Idle", player.Last("elevator.state").GetProperty("state").GetString());
        Assert.Equal("FuseBurned", player.Last("world.sound").GetProperty("sound").GetString());

        Send(player, "elevator.request", new { direction = "up" });
        Assert.Equal("FUSE_REQUIRED", player.Last("error.commandRejected").GetProperty("code").GetString());
        Assert.Equal("corridor:4", SectionOf(player));
    }

    [Fact]
    public void FuseIsPickedUpOnceAndOnlyOneCanBeCarried()
    {
        FakeConnection player = StartSolo();
        FindFuse(player);
        JsonElement item = player.All("item.state").First();
        Assert.False(player.Last("item.state").GetProperty("available").GetBoolean());

        Send(player, "item.pickup", new { itemId = item.GetProperty("itemId").GetString() });
        Assert.Equal("INVENTORY_FULL", player.Last("error.commandRejected").GetProperty("code").GetString());
    }

    [Fact]
    public void BoxIsEmptiedOnceAndItsBatteryChargesTheFlashlight()
    {
        FakeConnection player = StartSoloWith(CrateBalance with { CrateBatteryChance = 1f, FlashlightDrainPerSecond = 40f });
        string[] crates = CratesNear(player);
        WalkTo(player, -0.6, 0);
        Send(player, "crate.open", new { crateId = crates[0] });
        Assert.Equal("Battery", player.Last("crate.result").GetProperty("itemType").GetString());
        Assert.True(player.Last("crate.state").GetProperty("opened").GetBoolean());
        Assert.Equal(1, Quantity(player, "Battery"));

        Send(player, "crate.open", new { crateId = crates[0] });
        Assert.Equal("CRATE_NOT_AVAILABLE", LastRejection(player));
        Send(player, "item.use", new { itemId = "Battery" });
        Assert.Equal("ITEM_NOT_NEEDED", LastRejection(player));

        Send(player, "flashlight.setEnabled", new { enabled = true });
        for (int tick = 0; tick < 60; tick++)
        {
            _match.AdvanceTick();
        }

        Assert.Equal(0f, player.Last("player.state").GetProperty("flashlightCharge").GetSingle());
        Assert.False(player.Last("player.state").GetProperty("flashlightOn").GetBoolean());
        Send(player, "flashlight.setEnabled", new { enabled = true });
        Assert.Equal("FLASHLIGHT_EMPTY", LastRejection(player));

        Send(player, "item.use", new { itemId = "Battery" });
        Assert.Equal(50f, player.Last("player.state").GetProperty("flashlightCharge").GetSingle());
        Assert.Equal(0, Quantity(player, "Battery"));
        Send(player, "item.use", new { itemId = "Battery" });
        Assert.Equal("ITEM_NOT_OWNED", LastRejection(player));
    }

    [Fact]
    public void WaterRestoresStaminaAndAFullBagLeavesTheBoxClosed()
    {
        FakeConnection player = StartSoloWith(CrateBalance with { CrateBatteryChance = 0f, CrateWaterChance = 1f, MaxSupplies = 1 });
        string[] crates = CratesNear(player);
        WalkTo(player, -0.6, 0);
        Send(player, "crate.open", new { crateId = crates[0] });
        WalkTo(player, 0.6, 0);
        Send(player, "crate.open", new { crateId = crates[1] });
        Assert.Equal("INVENTORY_FULL", LastRejection(player));
        Send(player, "item.use", new { itemId = "Water" });
        Assert.Equal("ITEM_NOT_NEEDED", LastRejection(player));

        FaceYaw(player, 0);
        for (int step = 0; step < 20; step++)
        {
            Move(player, forward: 0, strafe: step % 2 == 0 ? 1 : -1, sprint: true);
            _match.AdvanceTick();
        }

        Assert.True(player.Last("player.state").GetProperty("stamina").GetSingle() < 90f);
        Send(player, "item.use", new { itemId = "Water" });
        Assert.Equal(100f, player.Last("player.state").GetProperty("stamina").GetSingle());
        Send(player, "crate.open", new { crateId = crates[1] });
        Assert.Equal(1, Quantity(player, "Water"));
    }

    [Fact]
    public void EscapePaysForFloorsAndBringsEverythingHome()
    {
        var profiles = new ProfileStore(null, new EconomyConfig { EscapeRewardPerFloor = 15 });
        string profileId = profiles.Create().Profile.Id;
        profiles.Buy(profileId, "one", "Battery");
        RoomJoinResponse join = _lobby.CreateRoom(new CreateRoomRequest { StartFloor = 2 }, new PlayerIdentity(profileId, "Anna"));
        _match.Dispose();
        _match = new MatchOrchestrator(
            _lobby.GetRequiredRoom(join.RoomCode), _lobby, _serializer, NullLogger<MatchOrchestrator>.Instance,
            CrateBalance with { CrateBatteryChance = 1f }, runTickLoop: false, profiles);
        FakeConnection player = Connect(join);
        Ready(player);
        Assert.Equal(1, Quantity(player, "Battery"));
        Assert.Equal(0, profiles.Find(profileId)!.Stash.Batteries);

        WalkTo(player, -0.6, 0);
        Send(player, "crate.open", new { crateId = CratesNear(player)[0] });
        WalkTo(player, 0, 0);
        FaceYaw(player, 0);
        LeaveApartment(player, FindFuse(player, join.RoomCode));
        WalkToZ(player, -18f);
        Send(player, "elevator.request", new { direction = "down" });
        AwaitArrival();
        Assert.Equal("corridor:1", SectionOf(player));
        WalkToZ(player, 15f);
        Send(player, "exit.use", new { });

        PlayerProfile profile = profiles.Find(profileId)!;
        Assert.Equal((85, 2, 1), (profile.Coins, profile.Stash.Batteries, profile.Escapes));
        Assert.Equal(15, player.Last("reward.granted").GetProperty("coins").GetInt32());
    }

    [Theory]
    [InlineData(PlayerRole.Human)]
    [InlineData(PlayerRole.Monster)]
    public void LatePlayerJoinsTheRunningMatchOnTheStartFloor(PlayerRole role)
    {
        FakeConnection host = StartSolo();
        Assert.Equal(MatchState.Running, State);
        RoomJoinResponse join = _lobby.JoinRoom(_owner.RoomCode, new JoinRoomRequest { Role = role });
        FakeConnection late = Connect(join);

        Assert.Equal("Running", late.Last("session.state").GetProperty("state").GetString());
        Assert.Equal("corridor:5", SectionOf(late));
        Assert.Equal(role == PlayerRole.Human ? 2 : 1, late.Last("player.state").GetProperty("humansRemaining").GetInt32());
        Assert.Contains(host.All("player.roleChanged"), change => change.GetProperty("playerId").GetString() == join.PlayerId);

        double start = PositionOf(late).GetProperty("z").GetDouble();
        Assert.True(Math.Abs(start - PositionOf(host).GetProperty("z").GetDouble()) >= 1);
        for (int tick = 0; tick < 20; tick++)
        {
            Move(late, forward: 1f);
            _match.AdvanceTick();
        }

        Assert.True(PositionOf(late).GetProperty("z").GetDouble() < start - 1);
        Assert.Contains(host.Last("entity.snapshot").GetProperty("entities").EnumerateArray(),
            entity => entity.GetProperty("entityId").GetString() == join.PlayerId);
    }

    [Fact]
    public void FinishedMatchAcceptsNobody()
    {
        _lobby.SetMatchState(_owner.RoomCode, MatchState.Finished);
        Assert.Throws<InvalidOperationException>(() => _lobby.JoinRoom(_owner.RoomCode));
    }

    [Fact]
    public void SecondTabOfTheSameProfileEarnsNothing()
    {
        var identity = new PlayerIdentity("profile", "Anna");
        RoomJoinResponse join = _lobby.CreateRoom(null, identity);
        _lobby.JoinRoom(join.RoomCode, null, identity);

        Assert.Single(_lobby.GetRequiredRoom(join.RoomCode).GetPlayers(), player => player.Name == "Anna");
    }

    [Fact]
    public void ViewContinuesThroughADoor()
    {
        FakeConnection player = StartSolo();
        OpenNearestDoor(player);
        WalkTo(player, -1.3, PositionOf(player).GetProperty("z").GetDouble());
        FaceYaw(player, (Math.PI / 2) + 0.2);
        Walk(player, 160);
        Assert.StartsWith("apartment:", SectionOf(player));

        JsonElement prepared = player.All("world.sectionPrepare")
            .Last(section => section.GetProperty("sectionId").GetString() == SectionOf(player));
        JsonElement door = prepared.GetProperty("doorEndpoints").EnumerateArray()
            .Single(candidate => LinkOf(player, candidate.GetProperty("endpointId").GetString()!) is not null);
        JsonElement rotation = door.GetProperty("localRotation");
        double doorYaw = 2 * Math.Atan2(rotation.GetProperty("y").GetDouble(), rotation.GetProperty("w").GetDouble());
        JsonElement view = player.Last("player.state").GetProperty("position").GetProperty("localRotation");
        double yaw = 2 * Math.Atan2(view.GetProperty("y").GetDouble(), view.GetProperty("w").GetDouble());

        // A yaw of zero looks along -Z, and the inward normal of an unrotated door is +X.
        Assert.Equal(0.2, Math.IEEERemainder(yaw - (doorYaw - (Math.PI / 2)), Math.Tau), 0.01);
    }

    [Fact]
    public void MonsterRidesWithoutAFuseOnlyWithoutHumans()
    {
        (FakeConnection human, FakeConnection monster) = StartHumanAndMonster();
        WalkToZ(human, -18.8f);
        WalkToZ(monster, -17.6f);
        Send(monster, "elevator.request", new { direction = "down" });
        Assert.Equal("FUSE_REQUIRED", monster.Last("error.commandRejected").GetProperty("code").GetString());

        _match.Detach(human);
        Send(monster, "elevator.request", new { direction = "down" });
        AwaitArrival();
        Assert.Equal("corridor:4", SectionOf(monster));
    }

    [Fact]
    public void LightHoldsAPlayerMonsterForAMomentAndTheBatonLonger()
    {
        (FakeConnection human, FakeConnection monster) = StartHumanAndMonster();
        WalkToZ(human, (float)ZOf(monster) - 4f);
        FaceYaw(human, Math.PI);
        Send(human, "flashlight.setEnabled", new { enabled = true });
        Wait(12);

        double frozenAt = ZOf(monster);
        Walk(monster, 20);
        Assert.Equal(frozenAt, ZOf(monster));
        Send(monster, "elevator.request", new { direction = "down" });
        Assert.Equal("FROZEN", LastRejection(monster));

        // Its eyes get used to the light, so it comes closer; now only the baton helps.
        Send(human, "stun.strike", new { });
        Assert.Equal("StunMiss", human.Last("world.sound").GetProperty("sound").GetString());
        Assert.Equal(2, Charges(human));
        for (int step = 0; step < 100 && ZOf(monster) - ZOf(human) > 1.6; step++)
        {
            Walk(monster, 1);
        }

        Send(human, "stun.strike", new { });
        Assert.Equal("StunHit", monster.Last("world.sound").GetProperty("sound").GetString());
        Assert.Equal(1, Charges(human));
        frozenAt = ZOf(monster);
        Walk(monster, 60);
        Assert.Equal(frozenAt, ZOf(monster), 0.16);
        Assert.Empty(human.All("player.caught"));

        Send(human, "stun.strike", new { });
        Wait(30);
        Assert.Equal(0, Charges(human));
        Send(human, "stun.strike", new { });
        Assert.Equal("BATON_EMPTY", LastRejection(human));
        Send(monster, "stun.strike", new { });
        Assert.Equal("ROLE_NOT_ALLOWED", LastRejection(monster));
    }

    [Fact]
    public void FlashbangBlindsEverybodyAndScaresTheMonster()
    {
        (string profileId, ProfileStore profiles) = UseProfile(new EconomyConfig { StartingCoins = 1000 }, startFloor: 5);
        profiles.Buy(profileId, "one", "Grenade");
        profiles.Buy(profileId, "two", "Grenade");
        FakeConnection human = Connect(_owner);
        FakeConnection monster = Connect(_lobby.JoinRoom(_owner.RoomCode, new JoinRoomRequest { Role = PlayerRole.Monster }));
        Ready(human);
        Ready(monster);
        Assert.Equal(2, Quantity(human, "Grenade"));

        WalkToZ(human, (float)ZOf(monster) - 7f);
        FaceYaw(human, Math.PI);
        Send(human, "grenade.use", new { mode = "throw" });
        Assert.Equal("Thrown", monster.Last("grenade.state").GetProperty("state").GetString());
        Wait(30);
        Assert.Equal("Exploded", monster.Last("grenade.state").GetProperty("state").GetString());
        Assert.True(Seconds(monster, "flashedSeconds") > 4f);
        Assert.True(Seconds(monster, "frightenedSeconds") > 8f);
        Assert.Equal(0f, Seconds(human, "flashedSeconds"));

        // A trap does not spare its owner.
        FaceYaw(human, 0);
        Send(human, "grenade.use", new { mode = "trap" });
        Walk(human, 50);
        Wait(20);
        Assert.Equal("Armed", human.Last("grenade.state").GetProperty("state").GetString());
        WalkToZ(human, (float)human.Last("grenade.state").GetProperty("localPosition").GetProperty("z").GetDouble());
        Wait(2);
        Assert.Equal("Exploded", human.Last("grenade.state").GetProperty("state").GetString());
        Assert.True(Seconds(human, "flashedSeconds") > 4f);
        Send(human, "grenade.use", new { mode = "trap" });
        Assert.Equal("ITEM_NOT_OWNED", LastRejection(human));
    }

    [Fact]
    public void TraderSellsForCoinsWithinReach()
    {
        (string profileId, ProfileStore profiles) = UseProfile(new EconomyConfig { StartingCoins = 70 }, startFloor: 5);
        FakeConnection player = Connect(_owner);
        Ready(player);
        Assert.Equal(70, player.Last("trader.state").GetProperty("coins").GetInt32());
        Send(player, "trader.buy", new { itemType = "Battery" });
        Assert.Equal("TRADER_OUT_OF_RANGE", LastRejection(player));

        WalkToZ(player, -15.5f);
        var purchase = Command("trader.buy", new { itemType = "Battery" });
        _match.ProcessCommand(player, purchase);
        _match.ProcessCommand(player, purchase);
        Assert.Equal((1, 40), (Quantity(player, "Battery"), profiles.Find(profileId)!.Coins));
        Assert.Equal(40, player.Last("trader.state").GetProperty("coins").GetInt32());

        Send(player, "item.use", new { itemId = "Baton" });
        Assert.Equal((0, 3), (Quantity(player, "Battery"), Charges(player)));
        Send(player, "trader.buy", new { itemType = "Grenade" });
        Assert.Equal("PURCHASE_REFUSED", LastRejection(player));
        Send(player, "trader.buy", new { itemType = "Fuse" });
        Assert.Equal("PURCHASE_REFUSED", LastRejection(player));
        Assert.Equal(40, profiles.Find(profileId)!.Coins);
    }

    [Fact]
    public void AbandonedPlaceIsFreedAndRemainingPlayersStart()
    {
        RoomJoinResponse guest = _lobby.JoinRoom(_owner.RoomCode);
        FakeConnection owner = Connect(_owner);
        Ready(owner);
        Assert.Equal(MatchState.Waiting, State);

        Room room = _lobby.GetRequiredRoom(_owner.RoomCode);
        string[] expired = room.RemoveExpiredWaitingPlayers(DateTimeOffset.UtcNow.AddSeconds(1));
        _match.RemoveWaitingPlayers(expired);

        Assert.Equal([guest.PlayerId], expired);
        Assert.Equal(MatchState.Running, State);
    }

    [Fact]
    public void AbandonedRoomsAreRemoved()
    {
        using var connections = new ConnectionManager(_lobby, _serializer, NullLoggerFactory.Instance, new GameBalanceConfig());

        connections.RemoveAbandoned(DateTimeOffset.UtcNow);
        Assert.NotNull(_lobby.GetRoom(_owner.RoomCode));

        connections.RemoveAbandoned(DateTimeOffset.UtcNow + ConnectionManager.LobbyDisconnectGrace + TimeSpan.FromSeconds(1));
        Assert.Null(_lobby.GetRoom(_owner.RoomCode));
    }

    private static readonly GameBalanceConfig CrateBalance = QuietBalance with { CorridorCratesMin = 6, CorridorCratesMax = 6 };

    private MatchOrchestrator CreateMatch(GameBalanceConfig balance) => new(
        _lobby.GetRequiredRoom(_owner.RoomCode), _lobby, _serializer, NullLogger<MatchOrchestrator>.Instance, balance, runTickLoop: false);

    private FakeConnection StartSoloWith(GameBalanceConfig balance)
    {
        _match.Dispose();
        _match = CreateMatch(balance);
        return StartSolo();
    }

    /// <summary>The two boxes in the middle of the corridor, the one at the left wall first.</summary>
    private static string[] CratesNear(FakeConnection player) => player.All("crate.state")
        .Where(crate => crate.GetProperty("localPosition").GetProperty("z").GetDouble() == 0)
        .OrderBy(crate => crate.GetProperty("localPosition").GetProperty("x").GetDouble())
        .Select(crate => crate.GetProperty("crateId").GetString()!)
        .Distinct()
        .ToArray();

    private static int Quantity(FakeConnection player, string itemType) => player.Last("inventory.changed")
        .GetProperty("items").EnumerateArray()
        .Where(item => item.GetProperty("itemType").GetString() == itemType)
        .Sum(item => item.GetProperty("quantity").GetInt32());

    private static string? LastRejection(FakeConnection player) =>
        player.Last("error.commandRejected").GetProperty("code").GetString();

    private MatchState State => _lobby.GetSummary(_owner.RoomCode).State;

    private FakeConnection Connect(RoomJoinResponse join)
    {
        var connection = new FakeConnection(join.PlayerId);
        _match.Attach(connection);
        return connection;
    }

    private FakeConnection StartSolo()
    {
        FakeConnection connection = Connect(_owner);
        Ready(connection);
        return connection;
    }

    private (FakeConnection Human, FakeConnection Monster) StartHumanAndMonster()
    {
        FakeConnection human = Connect(_owner);
        FakeConnection monster = Connect(_lobby.JoinRoom(_owner.RoomCode, new JoinRoomRequest { Role = PlayerRole.Monster }));
        Ready(human);
        Ready(monster);
        return (human, monster);
    }

    private void CatchHuman(FakeConnection human, FakeConnection monster)
    {
        bool isAhead = PositionOf(human).GetProperty("z").GetDouble() < PositionOf(monster).GetProperty("z").GetDouble();
        Move(monster, forward: 0, lookX: isAhead ? 0f : (float)(Math.PI / 0.0022));
        for (int tick = 0; tick < 300 && !human.All("player.caught").Any(); tick++)
        {
            double distance = Math.Abs(
                PositionOf(human).GetProperty("z").GetDouble() - PositionOf(monster).GetProperty("z").GetDouble());
            Move(monster, forward: distance > 0.8 ? 1f : 0f);
            _match.AdvanceTick();
        }
    }

    private void Ready(FakeConnection connection) => Send(connection, "player.ready", new { ready = true });

    /// <summary>Turns left, walks up to the anomalous door next to the spawn point and opens it.</summary>
    private string OpenNearestDoor(FakeConnection player)
    {
        double z = PositionOf(player).GetProperty("z").GetDouble();
        JsonElement door = player.Last("world.sectionPrepare").GetProperty("doorEndpoints").EnumerateArray()
            .Where(candidate => candidate.GetProperty("localPosition").GetProperty("x").GetDouble() < 0 &&
                LinkOf(player, candidate.GetProperty("endpointId").GetString()!) is null)
            .MinBy(candidate => Math.Abs(candidate.GetProperty("localPosition").GetProperty("z").GetDouble() - z));
        double doorZ = door.GetProperty("localPosition").GetProperty("z").GetDouble();
        for (int step = 0; Math.Abs(PositionOf(player).GetProperty("z").GetDouble() - doorZ) > 0.1 && step < 200; step++)
        {
            Move(player, forward: doorZ < PositionOf(player).GetProperty("z").GetDouble() ? 0.5f : -0.5f);
            _match.AdvanceTick();
            _match.AdvanceTick();
        }

        Move(player, forward: 0, lookX: (float)(-Math.PI / 2 / 0.0022));
        string id = door.GetProperty("endpointId").GetString()!;
        Send(player, "door.interact", new { endpointId = id, action = "open" });
        return id;
    }

    /// <summary>Walks along the corridor without turning, so the player has to look along it.</summary>
    private void WalkToZ(FakeConnection player, float z)
    {
        FaceYaw(player, 0f);
        for (int step = 0; step < 400; step++)
        {
            double distance = PositionOf(player).GetProperty("z").GetDouble() - z;
            if (Math.Abs(distance) < 0.05)
            {
                return;
            }

            Move(player, forward: (float)Math.Clamp(distance / 0.3, -1, 1));
            _match.AdvanceTick();
            _match.AdvanceTick();
        }

        Assert.Fail($"The player is stuck at {PositionOf(player)}.");
    }

    private void FaceYaw(FakeConnection player, double yaw)
    {
        JsonElement rotation = player.Last("player.state").GetProperty("position").GetProperty("localRotation");
        double current = 2 * Math.Atan2(rotation.GetProperty("y").GetDouble(), rotation.GetProperty("w").GetDouble());
        Move(player, forward: 0, lookX: (float)((current - yaw) / 0.0022));
        _match.AdvanceTick();
        _match.AdvanceTick();
    }

    private void WalkTo(FakeConnection player, double x, double z)
    {
        for (int step = 0; step < 200; step++)
        {
            double dx = x - PositionOf(player).GetProperty("x").GetDouble();
            double dz = z - PositionOf(player).GetProperty("z").GetDouble();
            double distance = Math.Sqrt((dx * dx) + (dz * dz));
            if (distance < 0.08)
            {
                return;
            }

            FaceYaw(player, Math.Atan2(-dx, -dz));

            // Doors close by themselves after 15 seconds, so a long way is walked without stopping to look around.
            for (int stride = 0; stride < (int)((distance - 0.4) / 0.2); stride++)
            {
                Move(player, forward: 1);
                _match.AdvanceTick();
            }

            if (distance < 0.8)
            {
                Move(player, forward: (float)Math.Min(1, distance / 0.3));
            }

            _match.AdvanceTick();
            _match.AdvanceTick();
        }

        Assert.Fail($"The player is stuck at {PositionOf(player)}.");
    }

    /// <summary>Replaces the match with one where the owner has a wallet.</summary>
    private (string ProfileId, ProfileStore Profiles) UseProfile(EconomyConfig economy, int startFloor)
    {
        var profiles = new ProfileStore(null, economy);
        string profileId = profiles.Create().Profile.Id;
        _owner = _lobby.CreateRoom(new CreateRoomRequest { StartFloor = startFloor }, new PlayerIdentity(profileId, "Anna"));
        _match.Dispose();
        _match = new MatchOrchestrator(
            _lobby.GetRequiredRoom(_owner.RoomCode), _lobby, _serializer, NullLogger<MatchOrchestrator>.Instance,
            CrateBalance, runTickLoop: false, profiles);
        return (profileId, profiles);
    }

    private void Wait(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            _match.AdvanceTick();
        }
    }

    private static double ZOf(FakeConnection player) => PositionOf(player).GetProperty("z").GetDouble();

    private static int Charges(FakeConnection player) => player.Last("player.state").GetProperty("stunCharges").GetInt32();

    private static float Seconds(FakeConnection player, string timer) =>
        player.Last("player.state").GetProperty(timer).GetSingle();

    private void AwaitArrival()
    {
        for (int tick = 0; tick < 100; tick++)
        {
            _match.AdvanceTick();
        }
    }

    /// <summary>
    /// Takes a fuse from the room behind the first one and comes back to the first one. All doors close at that moment,
    /// so a friend joins and holds the door to the corridor.
    /// </summary>
    private string FindFuse(FakeConnection player, string? roomCode = null)
    {
        string door = OpenNearestDoor(player);
        FakeConnection friend = Connect(_lobby.JoinRoom(roomCode ?? _owner.RoomCode));
        WalkToZ(friend, (float)PositionOf(player).GetProperty("z").GetDouble());
        Send(friend, "door.hold", new { endpointId = door, hold = true });
        Assert.Empty(friend.All("error.commandRejected"));
        Walk(player, 160);
        string firstRoom = SectionOf(player);
        Assert.DoesNotContain(player.All("item.state"), item => item.GetProperty("sectionId").GetString() == firstRoom);
        WalkTo(player, 0, 0);
        WalkTo(player, 0, 1.4);
        FaceYaw(player, Math.PI);
        Send(player, "door.interact", new { endpointId = $"{firstRoom}:door:1", action = "open" });
        Walk(player, 160);
        TakeFuseHere(player);
        Assert.All(new[] { player, friend }, someone =>
            Assert.Equal("DoorsSlam", someone.Last("world.sound").GetProperty("sound").GetString()));
        WalkTo(player, 0, 0);
        WalkTo(player, -1.3, 0);
        FaceYaw(player, Math.PI / 2);
        string back = $"{SectionOf(player)}:door:0";
        Assert.Equal("Closed", player.All("door.state").Last(state =>
            state.GetProperty("endpointId").GetString() == back).GetProperty("state").GetString());
        Send(player, "door.interact", new { endpointId = back, action = "open" });
        Walk(player, 40);
        Assert.Equal(firstRoom, SectionOf(player));
        return door;
    }

    private void TakeFuseHere(FakeConnection player)
    {
        JsonElement fuse = player.Last("item.state");
        Assert.Equal(SectionOf(player), fuse.GetProperty("sectionId").GetString());
        JsonElement position = fuse.GetProperty("localPosition");
        WalkTo(player, 0, 0);
        WalkTo(player, position.GetProperty("x").GetDouble() * 0.5, position.GetProperty("z").GetDouble() * 0.5);
        Send(player, "item.pickup", new { itemId = fuse.GetProperty("itemId").GetString() });
    }

    private void LeaveApartment(FakeConnection player, string corridorDoor)
    {
        WalkTo(player, 0, 0);
        WalkTo(player, -1.3, 0);
        FaceYaw(player, Math.PI / 2);
        Assert.NotEqual("Closed", player.All("door.state").Last(state =>
            state.GetProperty("endpointId").GetString() == corridorDoor).GetProperty("state").GetString());
        Walk(player, 40);
        Assert.StartsWith("corridor:", SectionOf(player));
        WalkTo(player, 0, PositionOf(player).GetProperty("z").GetDouble());
    }

    private static string? LinkOf(FakeConnection player, string endpointId) => player.All("door.state")
        .Last(state => state.GetProperty("endpointId").GetString() == endpointId).GetProperty("linkId").GetString();

    private void Walk(FakeConnection player, int maximumSteps)
    {
        string start = SectionOf(player);
        for (int step = 0; step < maximumSteps && SectionOf(player) == start; step++)
        {
            Move(player, forward: 1);
            _match.AdvanceTick();
        }
    }

    private static IEnumerable<string> DoorStates(FakeConnection player)
    {
        string section = SectionOf(player);
        return player.All("door.state")
            .Where(state => state.GetProperty("endpointId").GetString()!.StartsWith(section, StringComparison.Ordinal))
            .GroupBy(state => state.GetProperty("endpointId").GetString())
            .Select(group => group.Last().GetProperty("state").GetString()!);
    }

    private static string SectionOf(FakeConnection player) =>
        player.Last("player.state").GetProperty("position").GetProperty("sectionId").GetString()!;

    private static JsonElement PositionOf(FakeConnection player) =>
        player.Last("player.state").GetProperty("position").GetProperty("localPosition");

    private void Move(FakeConnection player, float forward, float lookX = 0, float lookY = 0, float strafe = 0, bool sprint = false)
    {
        long tick = _inputTicks[player] = _inputTicks.GetValueOrDefault(player) + 1;
        Send(player, "input.move", new { forward, strafe, look = new { x = lookX, y = lookY }, sprint, tick });
    }

    private void Send(FakeConnection connection, string type, object payload) =>
        _match.ProcessCommand(connection, Command(type, payload));

    private static MessageEnvelope Command(string type, object payload) => new()
    {
        ProtocolVersion = 1,
        Type = type,
        CommandId = Guid.NewGuid().ToString(),
        Payload = JsonSerializer.SerializeToElement(payload)
    };

    private sealed class FakeConnection(string playerId) : IPlayerConnection
    {
        private readonly List<(string Type, JsonElement Payload)> _events = [];

        public string PlayerId { get; } = playerId;
        public WebSocketCloseStatus? CloseStatus { get; private set; }

        public void Send(string json)
        {
            JsonElement root = JsonDocument.Parse(json).RootElement;
            _events.Add((root.GetProperty("type").GetString()!, root.GetProperty("payload")));
        }

        public void RequestClose(WebSocketCloseStatus status, string reason) => CloseStatus ??= status;

        public IEnumerable<JsonElement> All(string type) =>
            _events.Where(item => item.Type == type).Select(item => item.Payload);

        public JsonElement Last(string type) => _events.FindLast(item => item.Type == type).Payload;
    }
}
