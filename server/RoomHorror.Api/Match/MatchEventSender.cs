using System.Numerics;
using RoomHorror.Api.CommandIdempotency;
using RoomHorror.Api.Economy;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Core;
using RoomHorror.Game.Items;
using RoomHorror.Game.Monsters;
using ElevatorModel = RoomHorror.Game.Core.Elevator;

namespace RoomHorror.Api.Match;

/// <summary>Builds protocol events and queues them for individual players. It makes no gameplay decisions.</summary>
internal sealed class MatchEventSender(string matchId, EnvelopeSerializer serializer)
{
    public const string BatteryItemType = ProfileStore.BatteryItemType;
    public const string WaterItemType = ProfileStore.WaterItemType;
    public const string GrenadeItemType = ProfileStore.GrenadeItemType;
    private const string FuseItemType = "Fuse";
    private long _sequence;

    public long ServerTick { get; set; }

    public void SessionState(PlayerSession recipient, MatchState state) =>
        Send(recipient, "session.state", new SessionStatePayload { PlayerId = recipient.PlayerId, State = state });

    public void RoleChanged(PlayerSession recipient, PlayerSession player) =>
        Send(recipient, "player.roleChanged", new PlayerRoleChangedPayload { PlayerId = player.PlayerId, Role = player.Role });

    public void CommandRejected(PlayerSession recipient, string commandId, CommandOutcome outcome) =>
        Send(recipient, "error.commandRejected", new ErrorCommandRejectedPayload
        {
            CommandId = commandId,
            Code = outcome.ErrorCode ?? "COMMAND_REJECTED",
            Message = outcome.ErrorMessage ?? "The command was rejected."
        });

    public void Pong(PlayerSession recipient) => Send(recipient, "pong", new EmptyPayload());

    /// <summary>Sends everything a client needs to show a section: template, doors, items, boxes and the elevator.</summary>
    public void Section(
        PlayerSession recipient, WorldGraph world, SectionNode section, IEnumerable<FuseItem> items, IEnumerable<Crate> crates,
        IEnumerable<Grenade> grenades)
    {
        DoorEndpoint[] doors = section.DoorEndpointIds.Select(id => world.Endpoints[id]).ToArray();
        Send(recipient, "world.sectionPrepare", new WorldSectionPreparePayload
        {
            SectionId = section.Id,
            SectionType = section.SectionType,
            TemplateId = section switch
            {
                CorridorNode { HasStreetExit: true } => "corridor-exit-graybox",
                _ when Trader.IsIn(section) => "corridor-trader-graybox",
                CorridorNode => "corridor-graybox",
                _ => "apartment-graybox"
            },
            DoorEndpoints = doors.Select(door => new DoorEndpointInfoDto
            {
                EndpointId = door.Id,
                LocalPosition = ToDto(door.LocalTransform.LocalPosition),
                LocalRotation = ToDto(door.LocalTransform.LocalRotation)
            }).ToArray()
        });
        foreach (DoorEndpoint door in doors)
        {
            Door(recipient, door);
        }

        foreach (FuseItem item in items)
        {
            Item(recipient, item, isAvailable: true);
        }

        foreach (Crate crate in crates)
        {
            Crate(recipient, crate);
        }

        foreach (Grenade grenade in grenades)
        {
            Grenade(recipient, grenade);
        }

        if (section is CorridorNode corridor)
        {
            Elevator(recipient, corridor.Elevator);
        }
    }

    public void Door(PlayerSession recipient, DoorEndpoint door) =>
        Send(recipient, "door.state", new DoorStatePayload
        {
            EndpointId = door.Id,
            State = door.State,
            Revision = door.Revision,
            LinkId = door.LinkId
        }, door.Revision);

    public void Elevator(PlayerSession recipient, ElevatorModel elevator) =>
        Send(recipient, "elevator.state", new ElevatorStatePayload
        {
            ElevatorId = elevator.Id,
            Floor = elevator.Floor,
            State = elevator.State,
            Direction = elevator.IsGoingUp switch { true => "up", false => "down", null => null }
        }, elevator.Revision);

    public void Teleport(PlayerSession player) =>
        Send(player, "world.teleport", new WorldTeleportPayload
        {
            PlayerId = player.PlayerId,
            Position = PositionOf(player),
            TeleportRevision = player.TeleportRevision
        });

    /// <summary>Acknowledges the player's inputs together with the state those inputs produced.</summary>
    public void PlayerState(PlayerSession player, int humansRemaining) =>
        Send(player, "player.state", new PlayerStatePayload
        {
            PlayerId = player.PlayerId,
            LastInputTick = player.LastProcessedInputTick,
            Position = PositionOf(player),
            TeleportRevision = player.TeleportRevision,
            Stamina = player.Movement.Stamina,
            SprintExhausted = player.Movement.SprintExhausted,
            Status = player.Status,
            FlashlightOn = player.FlashlightOn,
            FlashlightCharge = player.FlashlightCharge,
            BlindedSeconds = player.MonsterCondition.BlindRemaining,
            FrightenedSeconds = player.MonsterCondition.FrightRemaining,
            FlashedSeconds = player.FlashedSeconds,
            StunCharges = player.StunCharges,
            HumansRemaining = humansRemaining
        });

    public void PlayerCaught(PlayerSession recipient, string playerId, string caughtById) =>
        Send(recipient, "player.caught", new PlayerCaughtPayload { PlayerId = playerId, CaughtById = caughtById });

    public void PlayerEscaped(PlayerSession recipient, string playerId) =>
        Send(recipient, "player.escaped", new PlayerEscapedPayload { PlayerId = playerId });

    public void RewardGranted(PlayerSession recipient, string reason, int coins) =>
        Send(recipient, "reward.granted", new RewardGrantedPayload { Reason = reason, Coins = coins });

    public void MatchFinished(PlayerSession recipient, string[] escapedPlayerIds) =>
        Send(recipient, "match.finished", new MatchFinishedPayload { EscapedPlayerIds = escapedPlayerIds });

    public void Sound(PlayerSession recipient, SoundKind sound, string sectionId, Vector3 position) =>
        Send(recipient, "world.sound", new WorldSoundPayload
        {
            Sound = sound,
            SectionId = sectionId,
            LocalPosition = ToDto(position)
        });

    public void Item(PlayerSession recipient, FuseItem item, bool isAvailable) =>
        Send(recipient, "item.state", new ItemStatePayload
        {
            ItemId = item.Id,
            ItemType = FuseItemType,
            SectionId = item.SectionId,
            LocalPosition = ToDto(item.Position),
            Available = isAvailable
        });

    public void Inventory(PlayerSession player) =>
        Send(player, "inventory.changed", new InventoryChangedPayload
        {
            PlayerId = player.PlayerId,
            Revision = player.InventoryRevision,
            Items = new[]
            {
                new InventoryItemDto { ItemId = player.CarriedFuseId ?? "", ItemType = FuseItemType, Quantity = player.CarriedFuseId is null ? 0 : 1 },
                new InventoryItemDto { ItemId = BatteryItemType, ItemType = BatteryItemType, Quantity = player.Bag.Batteries },
                new InventoryItemDto { ItemId = WaterItemType, ItemType = WaterItemType, Quantity = player.Bag.Water },
                new InventoryItemDto { ItemId = GrenadeItemType, ItemType = GrenadeItemType, Quantity = player.Bag.Grenades }
            }.Where(item => item.Quantity > 0).ToArray()
        });

    public void Crate(PlayerSession recipient, Crate crate) =>
        Send(recipient, "crate.state", new CrateStatePayload
        {
            CrateId = crate.Id,
            SectionId = crate.SectionId,
            LocalPosition = ToDto(crate.Position),
            Opened = crate.IsOpened
        });

    public void Grenade(PlayerSession recipient, Grenade grenade) =>
        Send(recipient, "grenade.state", new GrenadeStatePayload
        {
            GrenadeId = grenade.Id,
            SectionId = grenade.SectionId,
            Origin = ToDto(grenade.Origin),
            LocalPosition = ToDto(grenade.Position),
            State = grenade.State
        });

    public void TraderOffers(PlayerSession recipient, string sectionId, EconomyConfig prices, int? coins) =>
        Send(recipient, "trader.state", new TraderStatePayload
        {
            SectionId = sectionId,
            LocalPosition = ToDto(Trader.Position),
            Offers = ProfileStore.PriceList(prices)
                .Select(offer => new TraderOfferDto { ItemType = offer.ItemType, Price = offer.Price }).ToArray(),
            Coins = coins
        });

    public void CrateResult(PlayerSession recipient, Crate crate) =>
        Send(recipient, "crate.result", new CrateResultPayload
        {
            CrateId = crate.Id,
            ItemType = crate.Loot switch
            {
                CrateLoot.Battery => BatteryItemType,
                CrateLoot.Water => WaterItemType,
                CrateLoot.Grenade => GrenadeItemType,
                _ => null
            }
        });

    public void Snapshot(PlayerSession recipient, IEnumerable<PlayerSession> visiblePlayers, IEnumerable<Monster> visibleMonsters) =>
        Send(recipient, "entity.snapshot", new EntitySnapshotPayload
        {
            Entities = visiblePlayers.Select(player => new EntitySnapshotDto
            {
                EntityId = player.PlayerId,
                Role = player.Role,
                State = player.MonsterCondition.IsBlinded ? EntityState.Blinded : EntityState.Normal,
                FlashlightOn = player.FlashlightOn,
                Position = PositionOf(player),
                Revision = player.EntityRevision
            }).Concat(visibleMonsters.Select(monster => new EntitySnapshotDto
            {
                EntityId = monster.Id,
                Role = PlayerRole.Monster,
                State = monster.State switch
                {
                    MonsterState.Blinded => EntityState.Blinded,
                    MonsterState.Chase => EntityState.Chasing,
                    _ => EntityState.Normal
                },
                FlashlightOn = false,
                Position = new WorldPositionDto
                {
                    SectionId = monster.SectionId,
                    LocalPosition = ToDto(monster.Movement.Position),
                    LocalRotation = ToDto(Quaternion.CreateFromYawPitchRoll(monster.Yaw, 0f, 0f))
                },
                Revision = monster.Revision
            })).ToArray()
        });

    private void Send<TPayload>(PlayerSession recipient, string type, TPayload payload, long? revision = null)
    {
        recipient.Connection?.Send(serializer.Serialize(new ServerEventEnvelope<TPayload>
        {
            ProtocolVersion = ProtocolConstants.Version,
            Type = type,
            MatchId = matchId,
            ServerTick = ServerTick,
            Sequence = ++_sequence,
            Revision = revision,
            Payload = payload
        }));
    }

    private static WorldPositionDto PositionOf(PlayerSession player) => new()
    {
        SectionId = player.CurrentSectionId,
        LocalPosition = ToDto(player.LocalPosition),
        LocalRotation = ToDto(player.LocalRotation)
    };

    private static Vector3Dto ToDto(Vector3 value) => new() { X = value.X, Y = value.Y, Z = value.Z };

    private static QuaternionDto ToDto(Quaternion value) => new() { X = value.X, Y = value.Y, Z = value.Z, W = value.W };
}
