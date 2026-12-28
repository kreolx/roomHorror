using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net.WebSockets;
using System.Numerics;
using System.Text.Json;
using RoomHorror.Api.CommandIdempotency;
using RoomHorror.Api.Economy;
using RoomHorror.Api.Lobby;
using RoomHorror.Api.Networking;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Doors;
using RoomHorror.Game.Elevator;
using RoomHorror.Game.Generation;
using RoomHorror.Game.Items;
using RoomHorror.Game.Monsters;
using RoomHorror.Game.Movement;

namespace RoomHorror.Api.Match;

/// <summary>
/// Runs one match: validates commands, advances the simulation, and tells each player only about the sections
/// they can currently reach. All state is guarded by a single lock.
/// </summary>
public sealed class MatchOrchestrator : IDisposable
{
    private const float LookSensitivity = 0.0022f;
    private const float MaxPitch = MathF.PI * 89f / 180f;
    private const int MaxPendingInputs = 20;
    private const int MaxStepBudget = 5;
    private const int MaxCatchUpTicks = 5;
    private const float MonsterStartZ = 16f;

    /// <summary>The item ID which loads a battery into the stun baton instead of the flashlight.</summary>
    private const string BatonItemType = "Baton";
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(MovementSimulator.StepSeconds);

    private readonly Room _room;
    private readonly LobbyManager _lobby;
    private readonly EnvelopeSerializer _serializer;
    private readonly ILogger<MatchOrchestrator> _logger;
    private readonly bool _runTickLoop;
    private readonly GameBalanceConfig _balance;
    private readonly MatchEventSender _events;
    private readonly ProfileStore? _profiles;
    private readonly object _gate = new();
    private readonly Dictionary<string, PlayerSession> _players = new(StringComparer.Ordinal);
    private readonly CommandDeduplicator _deduplicator = new();
    private readonly CancellationTokenSource _lifetime = new();

    private Simulation? _simulation;
    private bool _isFinished;
    private Task _tickTask = Task.CompletedTask;
    private bool _disposed;

    /// <summary>Creates the match of a room. Tests disable the tick loop and call <see cref="AdvanceTick"/>.</summary>
    public MatchOrchestrator(
        Room room,
        LobbyManager lobby,
        EnvelopeSerializer serializer,
        ILogger<MatchOrchestrator> logger,
        GameBalanceConfig? balance = null,
        bool runTickLoop = true,
        ProfileStore? profiles = null)
    {
        _profiles = profiles;
        _balance = balance ?? new GameBalanceConfig();
        _room = room;
        _lobby = lobby;
        _serializer = serializer;
        _logger = logger;
        _runTickLoop = runTickLoop;
        _events = new MatchEventSender(room.MatchId, serializer);
    }

    public string MatchId => _room.MatchId;

    /// <summary>The simulation while the match is being played; null before the start and after the end.</summary>
    private Simulation? Running => _isFinished ? null : _simulation;

    public void Attach(IPlayerConnection connection)
    {
        lock (_gate)
        {
            if (_disposed || _room.GetPlayer(connection.PlayerId) is not { } roomPlayer)
            {
                connection.RequestClose(WebSocketCloseStatus.PolicyViolation, "The player is not in this room.");
                return;
            }

            bool isNew = !_players.TryGetValue(connection.PlayerId, out PlayerSession? player);
            if (isNew && _isFinished)
            {
                connection.RequestClose(WebSocketCloseStatus.PolicyViolation, "The match is over.");
                return;
            }

            if (player is null)
            {
                player = new PlayerSession(
                    roomPlayer.PlayerId, roomPlayer.Role, _balance, _profiles is null ? null : roomPlayer.Identity?.ProfileId);
                _players.Add(player.PlayerId, player);
            }

            IPlayerConnection? previous = player.Connection;
            if (previous is not null)
            {
                Disconnect(player);
                previous.RequestClose(RealtimeCloseStatus.Replaced, "Reconnected from another socket.");
            }

            player.Connection = connection;
            player.DisconnectedSeconds = 0f;
            _room.SetConnected(player.PlayerId, true);
            _events.SessionState(player, _room.State);
            if (_simulation is not null)
            {
                foreach (PlayerSession other in _players.Values)
                {
                    _events.RoleChanged(player, other);
                }

                if (isNew)
                {
                    PlaceLatePlayer(player);
                }

                Teleport(player, player.CurrentSectionId, player.CurrentFloor, player.LocalPosition);
                SendSnapshot(player);
                _events.Inventory(player);
                if (_isFinished)
                {
                    _events.MatchFinished(player, GetEscapedPlayerIds());
                }
            }
            else
            {
                TryStartMatch();
            }
        }
    }

    public void Detach(IPlayerConnection connection)
    {
        lock (_gate)
        {
            if (TryGetPlayer(connection, out PlayerSession? player))
            {
                Disconnect(player);
                player.Connection = null;
                _room.SetConnected(player.PlayerId, false);
                PublishDoorChanges();
            }
        }
    }

    /// <summary>Forgets players whose place in the waiting room has expired.</summary>
    internal void RemoveWaitingPlayers(IEnumerable<string> playerIds)
    {
        lock (_gate)
        {
            foreach (string playerId in playerIds)
            {
                _players.Remove(playerId);
            }

            TryStartMatch();
        }
    }

    public void RejectUnparsedCommand(IPlayerConnection connection, string commandId, string code, string message)
    {
        lock (_gate)
        {
            if (TryGetPlayer(connection, out PlayerSession? player))
            {
                Complete(player, commandId, CommandOutcome.Rejected(code, message), retainForMatch: false);
            }
        }
    }

    public void ProcessCommand(IPlayerConnection connection, MessageEnvelope envelope)
    {
        lock (_gate)
        {
            if (!TryGetPlayer(connection, out PlayerSession? player))
            {
                return;
            }

            string commandId = envelope.CommandId ?? string.Empty;
            if (!Guid.TryParse(commandId, out _))
            {
                connection.RequestClose(WebSocketCloseStatus.PolicyViolation, "Every command requires a UUID commandId.");
                return;
            }

            if (ValidateEnvelope(envelope) is { } invalid)
            {
                Complete(player, commandId, invalid, retainForMatch: false);
                return;
            }

            // Movement is ordered and deduplicated by its input tick, so its IDs are not worth remembering.
            bool isMovement = envelope.Type == "input.move";
            if (!isMovement && _deduplicator.TryGetOutcome(player.PlayerId, commandId, out CommandOutcome duplicate))
            {
                ReplayDuplicate(player, envelope, duplicate);
                return;
            }

            CommandOutcome outcome = Execute(player, envelope);
            if (isMovement && outcome.Kind != CommandOutcomeKind.Rejected)
            {
                return;
            }

            Complete(player, commandId, outcome, retainForMatch: envelope.Type is 
                "door.interact" or "elevator.request" or "item.pickup" or "item.use" or "crate.open" or
                "grenade.use" or "trader.buy");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (PlayerSession player in _players.Values)
            {
                ReturnSupplies(player, keepFindings: false);
                player.Connection?.RequestClose(WebSocketCloseStatus.EndpointUnavailable, "The match was closed.");
            }
        }

        _lifetime.Cancel();
        _tickTask.Wait(TimeSpan.FromSeconds(2));
        _lifetime.Dispose();
    }

    /// <summary>Advances the simulation by one fixed step.</summary>
    internal void AdvanceTick()
    {
        lock (_gate)
        {
            if (_disposed || Running is null)
            {
                return;
            }

            _events.ServerTick++;
            foreach (PlayerSession player in _players.Values)
            {
                player.StunCooldown = Math.Max(0f, player.StunCooldown - MovementSimulator.StepSeconds);
                player.FlashedSeconds = Math.Max(0f, player.FlashedSeconds - MovementSimulator.StepSeconds);
                if (player.IsPresent)
                {
                    ProcessInputs(player);
                    DrainFlashlight(player);
                    ReleaseUnreachableHold(player);
                }
            }

            UpdateMonsters(_simulation!);
            UpdateGrenades(_simulation!);
            _simulation!.Doors.Update(TickInterval);
            PublishDoorChanges();
            foreach ((ElevatorRide ride, ElevatorRideEvent rideEvent) in _simulation.Elevators.Update(TickInterval))
            {
                AdvanceRide(ride, rideEvent);
            }

            if (_events.ServerTick % 2 == 0)
            {
                foreach (PlayerSession player in _players.Values)
                {
                    if (player.Connection is not null)
                    {
                        SendPlayerState(player);
                        SendSnapshot(player);
                    }
                }
            }

            ExpireDisconnectedHumans();
            FinishIfDecided();
        }
    }

    private static CommandOutcome? ValidateEnvelope(MessageEnvelope envelope)
    {
        if (envelope.ProtocolVersion != ProtocolConstants.Version)
        {
            return CommandOutcome.Rejected(
                "PROTOCOL_VERSION_MISMATCH",
                $"Protocol version {envelope.ProtocolVersion} is not supported; version {ProtocolConstants.Version} is required.");
        }

        if (envelope.MatchId is not null || envelope.ServerTick is not null ||
            envelope.Sequence is not null || envelope.Revision is not null)
        {
            return CommandOutcome.Rejected("INVALID_ENVELOPE", "Client commands cannot contain server-only envelope fields.");
        }

        return string.IsNullOrWhiteSpace(envelope.Type) || envelope.Payload.ValueKind != JsonValueKind.Object
            ? CommandOutcome.Rejected("INVALID_ENVELOPE", "A command type and object payload are required.")
            : null;
    }

    private CommandOutcome Execute(PlayerSession player, MessageEnvelope envelope)
    {
        try
        {
            return envelope.Type switch
            {
                "input.move" => HandleInputMove(player, envelope),
                "door.interact" => HandleDoorInteract(player, envelope),
                "door.hold" => HandleDoorHold(player, envelope),
                "elevator.request" => HandleElevatorRequest(player, envelope),
                "player.ready" => HandlePlayerReady(player, envelope),
                "section.ready" => HandleSectionReady(envelope),
                "ping" => HandlePing(player, envelope),
                "flashlight.setEnabled" => HandleFlashlight(player, envelope),
                "catch.choice" => HandleCatchChoice(player, envelope),
                "exit.use" => HandleExitUse(player, envelope),
                "item.pickup" => HandleItemPickup(player, envelope),
                "crate.open" => HandleCrateOpen(player, envelope),
                "item.use" => HandleItemUse(player, envelope),
                "stun.strike" => HandleStunStrike(player, envelope),
                "grenade.use" => HandleGrenadeUse(player, envelope),
                "trader.buy" => HandleTraderBuy(player, envelope),
                _ => CommandOutcome.Rejected("UNKNOWN_COMMAND", $"Unknown command type '{envelope.Type}'.")
            };
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return CommandOutcome.Rejected("INVALID_PAYLOAD", exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogWarning(exception, "Command {CommandType} failed for player {PlayerId}.", envelope.Type, player.PlayerId);
            return CommandOutcome.Rejected("COMMAND_REJECTED", exception.Message);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unexpected failure of {CommandType} from player {PlayerId}.", envelope.Type, player.PlayerId);
            return CommandOutcome.Rejected("INTERNAL_ERROR", "The server could not process the command.");
        }
    }

    private CommandOutcome HandleInputMove(PlayerSession player, MessageEnvelope envelope)
    {
        if (Running is null)
        {
            return MatchNotRunning();
        }

        InputMovePayload payload = _serializer.DeserializePayload<InputMovePayload>(envelope);
        if (!float.IsFinite(payload.Forward) || !float.IsFinite(payload.Strafe) ||
            payload.Look is null || !float.IsFinite(payload.Look.X) || !float.IsFinite(payload.Look.Y))
        {
            return CommandOutcome.Rejected("INVALID_PAYLOAD", "Movement values must be finite numbers.");
        }

        if (payload.Tick <= player.LastReceivedInputTick || player.Status != PlayerStatus.Active)
        {
            return CommandOutcome.Ignored();
        }

        player.LastReceivedInputTick = payload.Tick;
        player.PendingInputs.Enqueue(new PlayerInput(
            payload.Tick,
            new MovementIntent(Math.Clamp(payload.Forward, -1f, 1f), Math.Clamp(payload.Strafe, -1f, 1f), payload.Sprint),
            Math.Clamp(payload.Look.X, -10000f, 10000f),
            Math.Clamp(payload.Look.Y, -10000f, 10000f)));
        if (player.PendingInputs.Count > MaxPendingInputs)
        {
            // Skip the movement of the oldest input but keep its look, so the view direction stays in sync.
            ApplyLook(player, player.PendingInputs.Dequeue());
        }

        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleDoorInteract(PlayerSession player, MessageEnvelope envelope)
    {
        if (GetImmobileRejection(player) is { } inactive)
        {
            return inactive;
        }

        DoorInteractPayload payload = _serializer.DeserializePayload<DoorInteractPayload>(envelope);
        if (payload.Action is not ("open" or "close"))
        {
            return CommandOutcome.Rejected("INVALID_ACTION", "Door action must be 'open' or 'close'.");
        }

        if (!TryGetInteractableDoor(player, payload.EndpointId, out DoorEndpoint? door, out CommandOutcome? rejection))
        {
            return rejection;
        }

        DoorInteraction interaction = payload.Action == "open" ? DoorInteraction.Open : DoorInteraction.Close;
        if (_simulation!.Doors.Interact(door.Id, interaction))
        {
            _simulation.Monsters.Hear(door.SectionId, door.LocalTransform.LocalPosition);
            if (player.Role == PlayerRole.Human && GetOtherSide(door) is { } otherSide)
            {
                // The room is visible through the open door, so its fuse has to be there already.
                _simulation.Fuses.Reveal(_simulation.World.Sections[otherSide.SectionId]);
            }

            PublishDoorChanges();
        }
        else
        {
            _events.Door(player, door);
        }

        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleDoorHold(PlayerSession player, MessageEnvelope envelope)
    {
        if (GetInactiveRejection(player) is { } inactive)
        {
            return inactive;
        }

        DoorHoldPayload payload = _serializer.DeserializePayload<DoorHoldPayload>(envelope);
        if (!payload.Hold)
        {
            // Releasing must work from anywhere: the player may already have left the door.
            if (player.HeldEndpointId == payload.EndpointId)
            {
                ReleaseHold(player);
                PublishDoorChanges();
            }

            return CommandOutcome.Applied();
        }

        if (GetImmobileRejection(player) is { } frozen)
        {
            return frozen;
        }

        if (!TryGetInteractableDoor(player, payload.EndpointId, out DoorEndpoint? door, out CommandOutcome? rejection))
        {
            return rejection;
        }

        if (player.HeldEndpointId != door.Id)
        {
            ReleaseHold(player);
            player.HeldEndpointId = door.Id;
            _simulation!.Doors.SetHold(door.Id, true);
            PublishDoorChanges();
        }

        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleElevatorRequest(PlayerSession player, MessageEnvelope envelope)
    {
        if (GetImmobileRejection(player) is { } inactive)
        {
            return inactive;
        }

        ElevatorRequestPayload payload = _serializer.DeserializePayload<ElevatorRequestPayload>(envelope);
        if (payload.Direction is not ("up" or "down"))
        {
            return CommandOutcome.Rejected("INVALID_DIRECTION", "Elevator direction must be 'up' or 'down'.");
        }

        if (_simulation!.World.Sections[player.CurrentSectionId] is not CorridorNode corridor || !IsInsideElevator(player))
        {
            return CommandOutcome.Rejected("NOT_IN_ELEVATOR", "The player must stand inside the elevator cabin.");
        }

        if (corridor.Elevator.State == ElevatorState.Moving)
        {
            return CommandOutcome.Rejected("ELEVATOR_BUSY", "The elevator is already moving.");
        }

        PlayerSession[] occupants = _players.Values
            .Where(candidate => candidate.IsPresent &&
                candidate.CurrentSectionId == corridor.Id && IsInsideElevator(candidate))
            .ToArray();
        // Monsters move the elevator by themselves, but nobody can use one to travel without a fuse.
        bool needsFuse = occupants.Any(occupant => occupant.Role == PlayerRole.Human);
        if (needsFuse && occupants.All(occupant => occupant.CarriedFuseId is null))
        {
            return CommandOutcome.Rejected("FUSE_REQUIRED", "The elevator is dead. Find a fuse in the far rooms.");
        }

        ElevatorRide ride;
        try
        {
            ride = _simulation.Elevators.Start(
                corridor.ElevatorId,
                payload.Direction == "up" ? ElevatorDirection.Up : ElevatorDirection.Down,
                usesFuse: occupants.Any(occupant => occupant.CarriedFuseId is not null));
        }
        catch (InvalidOperationException exception)
        {
            return CommandOutcome.Rejected("ELEVATOR_REQUEST_REJECTED", exception.Message);
        }

        // One ride burns every fuse in the cabin, so a group cannot save them up for the next floors.
        foreach (PlayerSession occupant in occupants.Where(occupant => occupant.CarriedFuseId is not null))
        {
            SetCarriedFuse(occupant, null);
        }

        foreach (CorridorNode stop in new[] { ride.Source, ride.Target })
        {
            foreach (PlayerSession bystander in _players.Values.Where(other => other.CurrentSectionId == stop.Id))
            {
                bystander.Movement = bystander.Movement with
                {
                    Position = SectionGeometry.ClearElevatorDoorway(bystander.LocalPosition)
                };
            }

            _simulation.Monsters.ClearElevatorDoorway(stop.Id);
            PublishElevator(stop.Elevator);
        }

        return CommandOutcome.Applied();
    }

    private void AdvanceRide(ElevatorRide ride, ElevatorRideEvent rideEvent)
    {
        if (rideEvent == ElevatorRideEvent.FloorChanged)
        {
            // Cabins are identical, so everyone keeps their place inside.
            foreach (PlayerSession occupant in _players.Values.Where(candidate =>
                         candidate.Status is PlayerStatus.Active or PlayerStatus.Caught &&
                         candidate.CurrentSectionId == ride.Source.Id && IsInsideElevator(candidate)).ToArray())
            {
                Teleport(occupant, ride.Target.Id, ride.Target.FloorNumber, occupant.LocalPosition);
            }

            _simulation!.Monsters.Ride(ride.Source.Id, ride.Target.Id);
            return;
        }

        PublishElevator(ride.Source.Elevator);
        PublishElevator(ride.Target.Elevator);
        var cabin = new Vector3(0f, 0f, -18f);
        _simulation!.Monsters.Hear(ride.Target.Id, cabin);
        if (ride.UsesFuse)
        {
            foreach (PlayerSession occupant in _players.Values.Where(candidate =>
                         candidate.CurrentSectionId == ride.Target.Id && IsInsideElevator(candidate)))
            {
                _events.Sound(occupant, SoundKind.FuseBurned, ride.Target.Id, cabin);
            }
        }
    }

    private CommandOutcome HandleItemPickup(PlayerSession player, MessageEnvelope envelope)
    {
        ItemPickupPayload payload = _serializer.DeserializePayload<ItemPickupPayload>(envelope);
        if (GetInactiveRejection(player) is { } inactive)
        {
            return inactive;
        }

        if (player.Role != PlayerRole.Human)
        {
            return CommandOutcome.Rejected("ROLE_NOT_ALLOWED", "Monsters cannot carry items.");
        }

        if (player.CarriedFuseId is not null)
        {
            return CommandOutcome.Rejected("INVENTORY_FULL", "You can carry only one fuse.");
        }

        if (_simulation!.Fuses.Take(payload.ItemId, player.CurrentSectionId, player.LocalPosition) is not { } fuse)
        {
            return CommandOutcome.Rejected("ITEM_NOT_AVAILABLE", "The item is gone or too far away.");
        }

        SetCarriedFuse(player, fuse.Id);
        PublishItem(fuse, isAvailable: false);
        SlamDoors(player.CurrentFloor);
        return CommandOutcome.Applied();
    }

    /// <summary>The house does not give a fuse away: all doors of the floor close, except the ones somebody holds.</summary>
    private void SlamDoors(int floor)
    {
        if (_simulation!.Doors.CloseFloor(floor) == 0)
        {
            return;
        }

        PublishDoorChanges();
        foreach (PlayerSession player in _players.Values.Where(player => player.IsPresent && player.CurrentFloor == floor))
        {
            _events.Sound(player, SoundKind.DoorsSlam, player.CurrentSectionId, player.LocalPosition);
        }
    }

    private CommandOutcome HandleCrateOpen(PlayerSession player, MessageEnvelope envelope)
    {
        CrateOpenPayload payload = _serializer.DeserializePayload<CrateOpenPayload>(envelope);
        if (GetInactiveRejection(player) is { } inactive)
        {
            return inactive;
        }

        if (player.Role != PlayerRole.Human)
        {
            return CommandOutcome.Rejected("ROLE_NOT_ALLOWED", "Monsters do not search boxes.");
        }

        SectionNode section = _simulation!.World.Sections[player.CurrentSectionId];
        if (_simulation.Crates.FindWithinReach(payload.CrateId, section, player.LocalPosition) is not { IsOpened: false } crate)
        {
            return CommandOutcome.Rejected("CRATE_NOT_AVAILABLE", "The box is already empty or too far away.");
        }

        Supplies found = crate.Loot switch
        {
            CrateLoot.Battery => new Supplies(1, 0),
            CrateLoot.Water => new Supplies(0, 1),
            CrateLoot.Grenade => new Supplies(0, 0, 1),
            _ => default
        };
        if (!HasRoomFor(player, found))
        {
            string name = crate.Loot switch { CrateLoot.Battery => "a battery", CrateLoot.Water => "water", _ => "a flashbang" };
            return CommandOutcome.Rejected("INVENTORY_FULL", $"There is {name} inside, but you cannot carry more of them.");
        }

        _simulation.Crates.Open(crate);
        _simulation.Monsters.Hear(section.Id, crate.Position);
        foreach (PlayerSession recipient in _players.Values.Where(other => other.CurrentSectionId == section.Id))
        {
            _events.Crate(recipient, crate);
        }

        _events.CrateResult(player, crate);
        if (crate.Loot != CrateLoot.Nothing)
        {
            ChangeSupplies(player, player.Bag + found);
        }

        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleItemUse(PlayerSession player, MessageEnvelope envelope)
    {
        ItemUsePayload payload = _serializer.DeserializePayload<ItemUsePayload>(envelope);
        if (GetInactiveRejection(player) is { } inactive)
        {
            return inactive;
        }

        switch (payload.ItemId)
        {
            case MatchEventSender.BatteryItemType when player.Bag.Batteries > 0:
                if (player.FlashlightCharge >= _balance.FlashlightChargeMax)
                {
                    return CommandOutcome.Rejected("ITEM_NOT_NEEDED", "The flashlight is fully charged.");
                }

                player.FlashlightCharge = Math.Min(_balance.FlashlightChargeMax, player.FlashlightCharge + _balance.BatteryCharge);
                ChangeSupplies(player, player.Bag - new Supplies(1, 0));
                break;
            case BatonItemType when player.Bag.Batteries > 0:
                if (player.StunCharges >= _balance.StunChargesMax)
                {
                    return CommandOutcome.Rejected("ITEM_NOT_NEEDED", "The stun baton is fully charged.");
                }

                player.StunCharges = Math.Min(_balance.StunChargesMax, player.StunCharges + _balance.StunChargesPerBattery);
                ChangeSupplies(player, player.Bag - new Supplies(1, 0));
                break;
            case MatchEventSender.WaterItemType when player.Bag.Water > 0:
                if (player.Movement.Stamina >= _balance.StaminaMax)
                {
                    return CommandOutcome.Rejected("ITEM_NOT_NEEDED", "You are not out of breath.");
                }

                player.Movement = player.Movement with { Stamina = _balance.StaminaMax, SprintExhausted = false };
                ChangeSupplies(player, player.Bag - new Supplies(0, 1));
                break;
            default:
                return CommandOutcome.Rejected("ITEM_NOT_OWNED", "You do not have this item.");
        }

        SendPlayerState(player);
        return CommandOutcome.Applied();
    }

    private bool HasRoomFor(PlayerSession player, Supplies item)
    {
        // Only the kind which is added has to fit.
        Supplies bag = player.Bag + item;
        return (item.Batteries * bag.Batteries) + (item.Water * bag.Water) + (item.Grenades * bag.Grenades) <= _balance.MaxSupplies;
    }

    private void ChangeSupplies(PlayerSession player, Supplies bag)
    {
        player.Bag = bag;
        player.InventoryRevision++;
        _events.Inventory(player);
    }

    /// <summary>Hits the nearest monster in front of the player.</summary>
    private CommandOutcome HandleStunStrike(PlayerSession player, MessageEnvelope envelope)
    {
        _ = _serializer.DeserializePayload<EmptyPayload>(envelope);
        if (GetHumanRejection(player) is { } rejection)
        {
            return rejection;
        }

        if (player.StunCharges == 0)
        {
            return CommandOutcome.Rejected("BATON_EMPTY", "The stun baton is dead. Load a battery into it.");
        }

        if (player.StunCooldown > 0f)
        {
            return CommandOutcome.Ignored();
        }

        player.StunCooldown = _balance.StunCooldownSeconds;
        var strike = new HumanPresence(
            player.PlayerId, player.CurrentSectionId, player.LocalPosition, player.Yaw, 0f, false, false,
            IsCabinClosed: IsElevatorClosed(player.CurrentSectionId));
        float minimumFacing = MathF.Cos(_balance.StunHalfAngleDegrees * MathF.PI / 180f);
        MonsterCondition? target = _players.Values
            .Where(other => other.IsPresent && other.Role == PlayerRole.Monster)
            .Select(other => (other.CurrentSectionId, other.LocalPosition, Condition: other.MonsterCondition))
            .Concat(_simulation!.Monsters.Monsters
                .Where(monster => monster.State != MonsterState.Dormant)
                .Select(monster => (monster.SectionId, monster.Movement.Position, monster.Condition)))
            .Where(monster => strike.IsInSameSpace(monster.Item1, monster.Item2) && IsWithinStrike(monster.Item2))
            .OrderBy(monster => Vector3.Distance(monster.Item2, player.LocalPosition))
            .Select(monster => monster.Condition)
            .FirstOrDefault();
        if (target is not null)
        {
            target.Stun();
            player.StunCharges--;
        }

        SoundToSection(target is null ? SoundKind.StunMiss : SoundKind.StunHit, player.CurrentSectionId, player.LocalPosition);
        SendPlayerState(player);
        return CommandOutcome.Applied();

        bool IsWithinStrike(Vector3 position)
        {
            Vector3 offset = position - player.LocalPosition;
            float distance = offset.Length();
            return distance <= _balance.StunReach &&
                (distance < 0.3f || Vector3.Dot(offset / distance, SectionGeometry.Forward(player.Yaw)) >= minimumFacing);
        }
    }

    private CommandOutcome HandleGrenadeUse(PlayerSession player, MessageEnvelope envelope)
    {
        GrenadeUsePayload payload = _serializer.DeserializePayload<GrenadeUsePayload>(envelope);
        if (GetHumanRejection(player) is { } rejection)
        {
            return rejection;
        }

        if (payload.Mode is not ("throw" or "trap"))
        {
            return CommandOutcome.Rejected("INVALID_MODE", "A flashbang can be used as 'throw' or 'trap'.");
        }

        if (player.Bag.Grenades == 0)
        {
            return CommandOutcome.Rejected("ITEM_NOT_OWNED", "You have no flashbangs.");
        }

        Grenade grenade = payload.Mode == "throw"
            ? _simulation!.Grenades.Throw(player.CurrentSectionId, player.LocalPosition, player.Yaw)
            : _simulation!.Grenades.SetTrap(player.CurrentSectionId, player.LocalPosition, player.Yaw);
        ChangeSupplies(player, player.Bag - new Supplies(0, 0, 1));
        PublishGrenade(grenade);
        return CommandOutcome.Applied();
    }

    private void UpdateGrenades(Simulation simulation)
    {
        List<GrenadeTarget> targets = _players.Values
            .Where(player => player.IsPresent)
            .Select(player => new GrenadeTarget(player.PlayerId, player.CurrentSectionId, player.LocalPosition))
            .Concat(simulation.Monsters.Monsters
                .Where(monster => monster.State != MonsterState.Dormant)
                .Select(monster => new GrenadeTarget(monster.Id, monster.SectionId, monster.Movement.Position)))
            .ToList();
        foreach (Grenade grenade in simulation.Grenades.Update(MovementSimulator.StepSeconds, targets))
        {
            PublishGrenade(grenade);
            if (grenade.State != GrenadeState.Exploded)
            {
                continue;
            }

            foreach (GrenadeTarget target in targets.Where(target => simulation.Grenades.IsHit(grenade, target)))
            {
                if (!_players.TryGetValue(target.Id, out PlayerSession? victim))
                {
                    simulation.Monsters.Monsters.Single(monster => monster.Id == target.Id).Condition.Scare();
                    continue;
                }

                victim.FlashedSeconds = _balance.FlashSeconds;
                if (victim.Role == PlayerRole.Monster)
                {
                    victim.MonsterCondition.Scare();
                }
            }

            simulation.Monsters.Hear(grenade.SectionId, grenade.Position);
        }
    }

    /// <summary>An explosion is told to everyone: whoever has seen the trap has to forget it.</summary>
    private void PublishGrenade(Grenade grenade)
    {
        foreach (PlayerSession player in _players.Values.Where(player =>
                     grenade.State == GrenadeState.Exploded || player.CurrentSectionId == grenade.SectionId))
        {
            _events.Grenade(player, grenade);
        }
    }

    private CommandOutcome HandleTraderBuy(PlayerSession player, MessageEnvelope envelope)
    {
        TraderBuyPayload payload = _serializer.DeserializePayload<TraderBuyPayload>(envelope);
        if (GetHumanRejection(player) is { } rejection)
        {
            return rejection;
        }

        SectionNode section = _simulation!.World.Sections[player.CurrentSectionId];
        if (!Trader.IsWithinReach(section, player.LocalPosition))
        {
            return CommandOutcome.Rejected("TRADER_OUT_OF_RANGE", "There is no trader here.");
        }

        if (player.ProfileId is null)
        {
            return CommandOutcome.Rejected("NO_WALLET", "You have no wallet. Open the game page again to get one.");
        }

        try
        {
            Supplies item = ProfileStore.OneOf(payload.ItemType);
            if (!HasRoomFor(player, item))
            {
                return CommandOutcome.Rejected("INVENTORY_FULL", "You cannot carry more of these.");
            }

            _profiles!.PayTrader(player.ProfileId, envelope.CommandId!, payload.ItemType);
            ChangeSupplies(player, player.Bag + item);
        }
        catch (EconomyException exception)
        {
            return CommandOutcome.Rejected("PURCHASE_REFUSED", exception.Message);
        }

        SendTrader(player, section);
        SoundToSection(SoundKind.PurchaseMade, section.Id, Trader.Position);
        return CommandOutcome.Applied();
    }

    private void SendTrader(PlayerSession player, SectionNode section) => _events.TraderOffers(
        player, section.Id, _profiles?.Config ?? new EconomyConfig(),
        player.ProfileId is null ? null : _profiles!.Find(player.ProfileId)?.Coins);

    private void SoundToSection(SoundKind sound, string sectionId, Vector3 position)
    {
        foreach (PlayerSession player in _players.Values.Where(player => player.CurrentSectionId == sectionId))
        {
            _events.Sound(player, sound, sectionId, position);
        }
    }

    private void DrainFlashlight(PlayerSession player)
    {
        if (!player.FlashlightOn)
        {
            return;
        }

        player.FlashlightCharge = Math.Max(
            0f, player.FlashlightCharge - (_balance.FlashlightDrainPerSecond * MovementSimulator.StepSeconds));
        if (player.FlashlightCharge == 0f)
        {
            player.FlashlightOn = false;
            player.EntityRevision++;
        }
    }

    private void SetCarriedFuse(PlayerSession player, string? fuseId)
    {
        player.CarriedFuseId = fuseId;
        player.InventoryRevision++;
        _events.Inventory(player);
    }

    private void PublishItem(FuseItem item, bool isAvailable)
    {
        foreach (PlayerSession player in _players.Values.Where(player => player.CurrentSectionId == item.SectionId))
        {
            _events.Item(player, item, isAvailable);
        }
    }

    private CommandOutcome HandlePlayerReady(PlayerSession player, MessageEnvelope envelope)
    {
        PlayerReadyPayload payload = _serializer.DeserializePayload<PlayerReadyPayload>(envelope);
        if (!_lobby.SetReady(_room.Code, player.PlayerId, payload.Ready))
        {
            return CommandOutcome.Rejected("MATCH_NOT_WAITING", "Readiness can only be changed while the room is waiting.");
        }

        if (payload.Ready && _lobby.AreAllPlayersReady(_room.Code) &&
            _room.GetPlayers().All(candidate => candidate.Role != PlayerRole.Human))
        {
            _lobby.SetReady(_room.Code, player.PlayerId, false);
            return CommandOutcome.Rejected("HUMAN_REQUIRED", "The match needs at least one human player.");
        }

        _events.SessionState(player, _room.State);
        TryStartMatch();
        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleSectionReady(MessageEnvelope envelope)
    {
        if (_simulation is null)
        {
            return MatchNotRunning();
        }

        SectionReadyPayload payload = _serializer.DeserializePayload<SectionReadyPayload>(envelope);
        return string.IsNullOrWhiteSpace(payload.SectionId) || !_simulation.World.Sections.ContainsKey(payload.SectionId)
            ? CommandOutcome.Rejected("SECTION_NOT_FOUND", $"Section '{payload.SectionId}' is not available in this match.")
            : CommandOutcome.Applied();
    }

    private CommandOutcome HandleFlashlight(PlayerSession player, MessageEnvelope envelope)
    {
        FlashlightSetEnabledPayload payload = _serializer.DeserializePayload<FlashlightSetEnabledPayload>(envelope);
        if (GetInactiveRejection(player) is { } rejection)
        {
            return rejection;
        }

        if (player.Role != PlayerRole.Human)
        {
            return CommandOutcome.Rejected("ROLE_NOT_ALLOWED", "Monsters have no flashlight.");
        }

        if (payload.Enabled && player.FlashlightCharge <= 0f)
        {
            return CommandOutcome.Rejected("FLASHLIGHT_EMPTY", "The flashlight is dead. Search boxes for batteries.");
        }

        player.FlashlightOn = payload.Enabled;
        player.EntityRevision++;
        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleCatchChoice(PlayerSession player, MessageEnvelope envelope)
    {
        CatchChoicePayload payload = _serializer.DeserializePayload<CatchChoicePayload>(envelope);
        if (Running is null)
        {
            return MatchNotRunning();
        }

        if (player.Status != PlayerStatus.Caught)
        {
            return CommandOutcome.Rejected("NOT_CAUGHT", "There is no pending choice.");
        }

        if (payload.Choice == CatchChoice.BecomeMonster)
        {
            player.Role = PlayerRole.Monster;
            player.Status = PlayerStatus.Active;
            player.Movement = player.Movement with { Stamina = _balance.StaminaMax, SprintExhausted = false };

            // Gives the humans nearby a chance to get away from the new monster.
            player.MonsterCondition.StartCooldown();
            player.EntityRevision++;
            foreach (PlayerSession recipient in _players.Values)
            {
                _events.RoleChanged(recipient, player);
            }
        }
        else if (payload.Choice == CatchChoice.ReturnToLobby)
        {
            player.Status = PlayerStatus.Left;
        }
        else
        {
            return CommandOutcome.Rejected("INVALID_CHOICE", "The choice is invalid.");
        }

        SendPlayerState(player);
        FinishIfDecided();
        return CommandOutcome.Applied();
    }

    private CommandOutcome HandleExitUse(PlayerSession player, MessageEnvelope envelope)
    {
        _ = _serializer.DeserializePayload<EmptyPayload>(envelope);
        if (GetInactiveRejection(player) is { } rejection)
        {
            return rejection;
        }

        if (player.Role != PlayerRole.Human)
        {
            return CommandOutcome.Rejected("ROLE_NOT_ALLOWED", "Only humans can escape.");
        }

        if (!SectionGeometry.IsAtStreetExit(_simulation!.World.Sections[player.CurrentSectionId], player.LocalPosition))
        {
            return CommandOutcome.Rejected("EXIT_OUT_OF_RANGE", "The player is not at the street exit.");
        }

        RemoveFromPlay(player, PlayerStatus.Escaped);
        if (_profiles is not null)
        {
            int floors = Math.Min(_room.StartFloor - 1, _profiles.Config.EscapeRewardMaxFloors);
            Reward(player, "escape", "Escape", floors * _profiles.Config.EscapeRewardPerFloor, escapes: 1);
        }

        foreach (PlayerSession recipient in _players.Values)
        {
            _events.PlayerEscaped(recipient, player.PlayerId);
        }

        SendPlayerState(player);
        FinishIfDecided();
        return CommandOutcome.Applied();
    }

    private void UpdateMonsters(Simulation simulation)
    {
        List<HumanPresence> humans = _players.Values
            .Where(player => player.IsPresent && player.Role == PlayerRole.Human)
            .Select(player => new HumanPresence(
                player.PlayerId, player.CurrentSectionId, player.LocalPosition, player.Yaw, player.Pitch,
                player.FlashlightOn, player.IsRunning, player.LightPower,
                IsElevatorClosed(player.CurrentSectionId)))
            .ToList();
        foreach (PlayerSession monster in _players.Values)
        {
            if (!monster.IsPresent || monster.Role != PlayerRole.Monster)
            {
                continue;
            }

            string? caughtId = monster.MonsterCondition.Update(
                MovementSimulator.StepSeconds, monster.CurrentSectionId, monster.LocalPosition, monster.Yaw, humans);
            if (monster.MonsterCondition.IsBlinded)
            {
                ReleaseHold(monster);
            }

            if (caughtId is not null)
            {
                Catch(_players[caughtId], monster.PlayerId);
                humans.RemoveAll(human => human.Id == caughtId);
            }
        }

        foreach (MonsterCatch caught in simulation.Monsters.Update(humans))
        {
            Catch(_players[caught.HumanId], caught.MonsterId);
        }

        foreach (DoorEndpoint door in simulation.Monsters.DrainKnocks())
        {
            foreach (PlayerSession player in _players.Values.Where(player => player.CurrentSectionId == door.SectionId))
            {
                _events.Sound(player, SoundKind.DoorKnock, door.SectionId, door.LocalTransform.LocalPosition);
            }
        }
    }

    private void Catch(PlayerSession player, string caughtById)
    {
        RemoveFromPlay(player, PlayerStatus.Caught);
        if (_players.TryGetValue(caughtById, out PlayerSession? hunter))
        {
            hunter.HasHunted = true;
            if (player.ProfileId is not null && player.ProfileId != hunter.ProfileId)
            {
                Reward(hunter, $"catch:{player.PlayerId}", "Catch", _profiles!.Config.CatchReward, catches: 1);
            }
        }

        foreach (PlayerSession recipient in _players.Values)
        {
            _events.PlayerCaught(recipient, player.PlayerId, caughtById);
        }

        SendPlayerState(player);
    }

    private void RemoveFromPlay(PlayerSession player, PlayerStatus status)
    {
        Disconnect(player);
        if (player.CarriedFuseId is not null)
        {
            SetCarriedFuse(player, null);
            if (status != PlayerStatus.Escaped)
            {
                PublishItem(_simulation!.Fuses.Place(player.CurrentSectionId, player.LocalPosition), isAvailable: true);
            }
        }

        ReturnSupplies(player, keepFindings: status == PlayerStatus.Escaped);
        if (status != PlayerStatus.Escaped && player.Bag != default)
        {
            ChangeSupplies(player, default);
        }

        player.Status = status;
        player.FlashlightOn = false;
        player.IsRunning = false;
        player.EntityRevision++;
    }

    private void TakeSupplies(PlayerSession player)
    {
        if (player.ProfileId is null || player.Role != PlayerRole.Human)
        {
            return;
        }

        UseProfiles(profiles =>
        {
            Supplies brought = profiles.TakeToMatch(player.ProfileId, MatchId, _balance.MaxSupplies);
            player.BroughtSupplies = brought;
            ChangeSupplies(player, player.Bag + brought);
        });
    }

    /// <summary>Puts items back into the stash: all of them after an escape, otherwise only unused ones of its own.</summary>
    private void ReturnSupplies(PlayerSession player, bool keepFindings)
    {
        if (player.BroughtSupplies is not { } brought)
        {
            return;
        }

        Supplies carried = player.Bag;
        player.BroughtSupplies = null;
        UseProfiles(profiles => profiles.ReturnFromMatch(
            player.ProfileId!, MatchId, keepFindings ? carried : Supplies.Min(carried, brought)));
    }

    private void Reward(PlayerSession player, string achievement, string reason, int coins, int escapes = 0, int catches = 0)
    {
        if (player.ProfileId is null)
        {
            return;
        }

        UseProfiles(profiles =>
        {
            profiles.Reward(player.ProfileId, $"{MatchId}:{achievement}", reason, coins, escapes, catches);
            _events.RewardGranted(player, reason, coins);
        });
    }

    /// <summary>A full disk must not stop a running match.</summary>
    private void UseProfiles(Action<ProfileStore> action)
    {
        try
        {
            action(_profiles!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or EconomyException)
        {
            _logger.LogError(exception, "Could not update a profile in match {MatchId}.", MatchId);
        }
    }

    private void ExpireDisconnectedHumans()
    {
        foreach (PlayerSession player in _players.Values)
        {
            if (player.Connection is null && player.IsHumanInPlay)
            {
                player.DisconnectedSeconds += MovementSimulator.StepSeconds;
                if (player.DisconnectedSeconds >= _balance.ReconnectSeconds)
                {
                    RemoveFromPlay(player, PlayerStatus.Left);
                }
            }
        }
    }

    private void FinishIfDecided()
    {
        if (Running is null || _players.Values.Any(player => player.IsHumanInPlay))
        {
            return;
        }

        _isFinished = true;
        _lobby.SetMatchState(_room.Code, MatchState.Finished);
        string[] escaped = GetEscapedPlayerIds();
        bool isContest = _players.Values.Select(player => player.ProfileId).Where(id => id is not null).Distinct().Count() > 1;
        if (escaped.Length == 0 && isContest)
        {
            foreach (PlayerSession player in _players.Values.Where(player =>
                         player.HasHunted && player.Role == PlayerRole.Monster && player.Status == PlayerStatus.Active))
            {
                Reward(player, "victory", "Victory", _profiles!.Config.MonsterVictoryReward);
            }
        }

        foreach (PlayerSession player in _players.Values)
        {
            _events.MatchFinished(player, escaped);
            _events.SessionState(player, MatchState.Finished);
        }

        _logger.LogInformation("Finished match {MatchId}; {EscapedCount} humans escaped.", MatchId, escaped.Length);
    }

    private string[] GetEscapedPlayerIds() => _players.Values
        .Where(player => player.Status == PlayerStatus.Escaped)
        .Select(player => player.PlayerId)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private void SendPlayerState(PlayerSession player) =>
        _events.PlayerState(player, _players.Values.Count(other => other.IsHumanInPlay));

    private CommandOutcome? GetImmobileRejection(PlayerSession player) => GetInactiveRejection(player) ??
        (player.MonsterCondition.IsBlinded ? CommandOutcome.Rejected("FROZEN", "You cannot move.") : null);

    private CommandOutcome? GetHumanRejection(PlayerSession player) => GetInactiveRejection(player) ??
        (player.Role != PlayerRole.Human ? CommandOutcome.Rejected("ROLE_NOT_ALLOWED", "Monsters cannot do this.") : null);

    private CommandOutcome? GetInactiveRejection(PlayerSession player) =>
        Running is null ? MatchNotRunning()
        : player.Status != PlayerStatus.Active ? CommandOutcome.Rejected("PLAYER_NOT_ACTIVE", "The player cannot act now.")
        : null;

    private CommandOutcome HandlePing(PlayerSession player, MessageEnvelope envelope)
    {
        _ = _serializer.DeserializePayload<EmptyPayload>(envelope);
        _events.Pong(player);
        return CommandOutcome.Applied();
    }

    private void TryStartMatch()
    {
        // Players who joined over HTTP but are not connected yet hold the start until they connect or expire.
        if (_simulation is not null || _players.Count != _room.PlayerCount ||
            _players.Values.Any(player => player.Connection is null) || !_room.TryBeginLoading())
        {
            return;
        }

        foreach (PlayerSession player in _players.Values)
        {
            _events.SessionState(player, MatchState.Loading);
        }

        var world = new WorldGraph(_room.Seed, _room.StartFloor);
        var generator = new WorldGenerator();
        CorridorNode corridor = generator.EnsureFloor(world, _room.StartFloor);
        var doors = new DoorStateMachine(world, generator, GetBlockingBodies);
        int humanCount = _players.Values.Count(player => player.Role == PlayerRole.Human);
        _simulation = new Simulation(
            world,
            doors,
            new ElevatorService(world, generator),
            new MonsterDirector(world, generator, doors, _balance, humanCount),
            new FuseService(world, _balance),
            new CrateService(world, _balance),
            new GrenadeService(world, _balance));

        _lobby.SetMatchState(_room.Code, MatchState.Running);
        PlayerSession[] players = _players.Values.OrderBy(player => player.PlayerId, StringComparer.Ordinal).ToArray();
        for (int index = 0; index < players.Length; index++)
        {
            PlayerSession player = players[index];
            foreach (PlayerSession other in players)
            {
                _events.RoleChanged(player, other);
            }

            _events.SessionState(player, MatchState.Running);
            float z = (index - ((players.Length - 1) / 2f)) * 1.25f;
            if (player.Role == PlayerRole.Monster)
            {
                // Monsters start far from the elevator and cannot catch at once, so humans get a head start.
                z = MonsterStartZ - (index * 0.7f);
                player.MonsterCondition.StartCooldown();
            }

            TakeSupplies(player);
            Teleport(player, corridor.Id, corridor.FloorNumber, new Vector3(0f, 0f, z));
        }

        foreach (PlayerSession player in players)
        {
            SendSnapshot(player);
        }

        if (_runTickLoop)
        {
            _tickTask = Task.Run(RunTickLoopAsync);
        }

        _logger.LogInformation(
            "Started match {MatchId} with {PlayerCount} players on floor {Floor}.", MatchId, players.Length, _room.StartFloor);
    }

    /// <summary>
    /// Puts a player who joined a running match where the others have started. Appearing next to them could be many
    /// floors closer to the street.
    /// </summary>
    private void PlaceLatePlayer(PlayerSession player)
    {
        CorridorNode corridor = _simulation!.World.Floors[_room.StartFloor];
        player.CurrentSectionId = corridor.Id;
        player.CurrentFloor = corridor.FloorNumber;
        player.Movement = player.Movement with
        {
            Position = FindFreePlace(corridor.Id, player.Role == PlayerRole.Monster ? MonsterStartZ : 0f)
        };
        if (player.Role == PlayerRole.Monster)
        {
            player.MonsterCondition.StartCooldown();
        }

        foreach (PlayerSession other in _players.Values.Where(other => other != player))
        {
            _events.RoleChanged(other, player);
        }

        TakeSupplies(player);
        _logger.LogInformation("A player joined the running match {MatchId}.", MatchId);
    }

    /// <summary>Finds a place on the axis of a corridor which is not inside somebody else.</summary>
    private Vector3 FindFreePlace(string corridorId, float preferredZ)
    {
        const float Spacing = 1.25f;
        Vector3[] occupied = _players.Values
            .Where(player => player.IsPresent && player.CurrentSectionId == corridorId)
            .Select(player => player.LocalPosition)
            .ToArray();
        return Enumerable.Range(0, 2 * Room.MaxPlayers)
            .Select(index => preferredZ + (Spacing * (index % 2 == 0 ? -(index / 2) : (index + 1) / 2)))
            .Where(z => MathF.Abs(z) <= MonsterStartZ)
            .Select(z => new Vector3(0f, 0f, z))
            .FirstOrDefault(
                place => occupied.All(other => Vector3.Distance(other, place) >= 1f), new Vector3(0f, 0f, preferredZ));
    }

    private async Task RunTickLoopAsync()
    {
        try
        {
            // Poll faster than the tick rate and measure real time: timer resolution alone would slow the game down.
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
            long previous = Stopwatch.GetTimestamp();
            TimeSpan accumulated = TimeSpan.Zero;
            while (await timer.WaitForNextTickAsync(_lifetime.Token).ConfigureAwait(false))
            {
                long now = Stopwatch.GetTimestamp();
                accumulated += Stopwatch.GetElapsedTime(previous, now);
                previous = now;
                accumulated = TimeSpan.FromTicks(Math.Min(accumulated.Ticks, TickInterval.Ticks * MaxCatchUpTicks));
                while (accumulated >= TickInterval)
                {
                    accumulated -= TickInterval;
                    try
                    {
                        AdvanceTick();
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(exception, "A tick of match {MatchId} failed.", MatchId);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Normal match disposal.
        }
    }

    private void ProcessInputs(PlayerSession player)
    {
        player.StepBudget = Math.Min(MaxStepBudget, player.StepBudget + 1);
        player.IsRunning &= player.PendingInputs.Count > 0;
        while (player.StepBudget > 0 && player.PendingInputs.TryDequeue(out PlayerInput input))
        {
            player.StepBudget--;
            ApplyLook(player, input);

            SectionNode section = _simulation!.World.Sections[player.CurrentSectionId];
            MovementState before = player.Movement;
            player.Movement = MovementSimulator.Step(
                section.SectionType, DoorsOf(section), before, player.Yaw,
                player.MonsterCondition.IsBlinded ? default : input.Intent, _balance, out DoorEndpoint? crossedDoor,
                IsElevatorClosed(section.Id));
            player.IsRunning = player.Movement.Stamina < before.Stamina;
            if (player.Movement.Position != before.Position)
            {
                player.EntityRevision++;
            }

            if (crossedDoor is not null)
            {
                TraverseDoor(player, crossedDoor);
            }
        }
    }

    private static void ApplyLook(PlayerSession player, PlayerInput input)
    {
        player.LastProcessedInputTick = input.Tick;
        if (input.LookX != 0f || input.LookY != 0f)
        {
            player.Yaw = MathF.IEEERemainder(player.Yaw - (input.LookX * LookSensitivity), MathF.Tau);
            player.Pitch = Math.Clamp(player.Pitch - (input.LookY * LookSensitivity), -MaxPitch, MaxPitch);
            player.EntityRevision++;
        }
    }

    private void TraverseDoor(PlayerSession player, DoorEndpoint door)
    {
        DoorEndpoint exit = GetOtherSide(door)!;
        // The client shows the next section through the open door, so the view has to continue in the same direction.
        float turn = SectionGeometry.YawTowards(SectionGeometry.InwardNormal(exit)) -
            SectionGeometry.YawTowards(-SectionGeometry.InwardNormal(door));
        player.Yaw = MathF.IEEERemainder(player.Yaw + turn, MathF.Tau);
        SectionNode section = _simulation!.World.Sections[exit.SectionId];
        Teleport(player, section.Id, section.FloorNumber, SectionGeometry.ArrivalPoint(exit));
    }

    /// <summary>Moves a player and sends the full state of the place where the player appears.</summary>
    private void Teleport(PlayerSession player, string sectionId, int floor, Vector3 position)
    {
        if (player.CurrentSectionId != sectionId)
        {
            ReleaseHold(player);
        }

        player.CurrentSectionId = sectionId;
        player.CurrentFloor = floor;
        player.Movement = player.Movement with { Position = position };
        player.TeleportRevision++;
        player.EntityRevision++;

        SectionNode section = _simulation!.World.Sections[sectionId];
        if (player.Role == PlayerRole.Human)
        {
            _simulation.Fuses.Reveal(section);
        }

        SendSection(player, section);
        foreach (string neighborId in GetReachableNeighbors(section))
        {
            SendSection(player, _simulation.World.Sections[neighborId]);
        }

        _events.Teleport(player);
        SendPlayerState(player);
    }

    private void SendSection(PlayerSession player, SectionNode section)
    {
        _events.Section(
            player, _simulation!.World, section, _simulation.Fuses.In(section.Id), _simulation.Crates.In(section),
            _simulation.Grenades.In(section.Id));
        if (Trader.IsIn(section))
        {
            SendTrader(player, section);
        }
    }

    private void Disconnect(PlayerSession player)
    {
        player.PendingInputs.Clear();
        ReleaseHold(player);
    }

    private void ReleaseUnreachableHold(PlayerSession player)
    {
        if (player.HeldEndpointId is not null &&
            !TryGetInteractableDoor(player, player.HeldEndpointId, out _, out _))
        {
            ReleaseHold(player);
        }
    }

    private void ReleaseHold(PlayerSession player)
    {
        if (player.HeldEndpointId is not { } endpointId)
        {
            return;
        }

        player.HeldEndpointId = null;
        if (_players.Values.All(other => other.HeldEndpointId != endpointId))
        {
            _simulation!.Doors.SetHold(endpointId, false);
        }
    }

    private void PublishDoorChanges()
    {
        if (_simulation is null)
        {
            return;
        }

        foreach (DoorEndpoint door in _simulation.Doors.DrainChanges())
        {
            DoorEndpoint? otherSide = door.State == DoorState.Closed ? null : GetOtherSide(door);
            foreach (PlayerSession player in _players.Values)
            {
                if (player.CurrentSectionId == door.SectionId)
                {
                    if (door.State == DoorState.Opening && otherSide is not null && otherSide.SectionId != door.SectionId)
                    {
                        // Give the client time to build the next section while the door is opening.
                        SendSection(player, _simulation.World.Sections[otherSide.SectionId]);
                    }

                    _events.Door(player, door);
                }
                else if (player.CurrentSectionId == otherSide?.SectionId)
                {
                    _events.Door(player, door);
                }
            }
        }
    }

    private void PublishElevator(Game.Core.Elevator elevator)
    {
        CorridorNode corridor = _simulation!.World.Floors[elevator.Floor];
        foreach (PlayerSession player in _players.Values)
        {
            if (player.CurrentSectionId == corridor.Id)
            {
                _events.Elevator(player, elevator);
            }
        }
    }

    private void SendSnapshot(PlayerSession player)
    {
        SectionNode section = _simulation!.World.Sections[player.CurrentSectionId];
        HashSet<string> neighbors = GetReachableNeighbors(section);
        _events.Snapshot(player, _players.Values.Where(other =>
            other != player && other.Connection is not null && other.Status is PlayerStatus.Active or PlayerStatus.Caught &&
            IsVisible(other.CurrentSectionId)),
            _simulation.Monsters.Monsters.Where(monster =>
                monster.State != MonsterState.Dormant && IsVisible(monster.SectionId)));

        bool IsVisible(string sectionId) => sectionId == section.Id || neighbors.Contains(sectionId);
    }

    private HashSet<string> GetReachableNeighbors(SectionNode section)
    {
        var neighbors = new HashSet<string>(StringComparer.Ordinal);
        foreach (DoorEndpoint door in DoorsOf(section))
        {
            if (door.State != DoorState.Closed && GetOtherSide(door) is { } other && other.SectionId != section.Id)
            {
                neighbors.Add(other.SectionId);
            }
        }

        return neighbors;
    }

    private DoorEndpoint? GetOtherSide(DoorEndpoint door) =>
        door.LinkId is null ? null : _simulation!.World.GetOtherEndpoint(_simulation.World.Links[door.LinkId], door.Id);

    private DoorEndpoint[] DoorsOf(SectionNode section) =>
        section.DoorEndpointIds.Select(id => _simulation!.World.Endpoints[id]).ToArray();

    private IEnumerable<BlockingBody> GetBlockingBodies() => _players.Values
        .Where(player => player.IsPresent)
        .Select(player => (player.CurrentSectionId, player.LocalPosition))
        .Concat(_simulation!.Monsters.Monsters
            .Where(monster => monster.State != MonsterState.Dormant)
            .Select(monster => (monster.SectionId, monster.Movement.Position)))
        .Select(body => new BlockingBody(
            body.Item1, body.Item2, SectionGeometry.CapsuleRadius, SectionGeometry.CapsuleHeight));

    private bool TryGetInteractableDoor(
        PlayerSession player,
        string endpointId,
        [NotNullWhen(true)] out DoorEndpoint? door,
        [NotNullWhen(false)] out CommandOutcome? rejection)
    {
        rejection = null;
        door = null;
        if (string.IsNullOrWhiteSpace(endpointId) || !_simulation!.World.Endpoints.TryGetValue(endpointId, out door))
        {
            rejection = CommandOutcome.Rejected("DOOR_NOT_FOUND", $"Door endpoint '{endpointId}' does not exist.");
            return false;
        }

        float reach = _balance.InteractionDistance;
        if (door.SectionId != player.CurrentSectionId ||
            Vector3.DistanceSquared(player.LocalPosition, door.LocalTransform.LocalPosition) > reach * reach)
        {
            rejection = CommandOutcome.Rejected("DOOR_OUT_OF_RANGE", "The player is too far from the door.");
            return false;
        }

        return true;
    }

    private void ReplayDuplicate(PlayerSession player, MessageEnvelope envelope, CommandOutcome outcome)
    {
        if (outcome.Kind == CommandOutcomeKind.Rejected)
        {
            _events.CommandRejected(player, envelope.CommandId!, outcome);
            return;
        }

        WorldGraph? world = _simulation?.World;
        switch (envelope.Type)
        {
            case "door.interact" or "door.hold":
                if (world is not null && envelope.Payload.TryGetProperty("endpointId", out JsonElement id) &&
                    id.ValueKind == JsonValueKind.String && world.Endpoints.TryGetValue(id.GetString()!, out DoorEndpoint? door) &&
                    door.SectionId == player.CurrentSectionId)
                {
                    _events.Door(player, door);
                }

                break;
            case "elevator.request":
                if (world?.Sections[player.CurrentSectionId] is CorridorNode corridor)
                {
                    _events.Elevator(player, corridor.Elevator);
                }

                break;
            case "item.pickup" or "item.use" or "crate.open" or "grenade.use" or "trader.buy":
                _events.Inventory(player);
                break;
            case "player.ready":
                _events.SessionState(player, _room.State);
                break;
            case "ping":
                _events.Pong(player);
                break;
        }
    }

    private void Complete(PlayerSession player, string commandId, CommandOutcome outcome, bool retainForMatch)
    {
        _deduplicator.Remember(player.PlayerId, commandId, outcome, retainForMatch);
        if (outcome.Kind == CommandOutcomeKind.Rejected)
        {
            _events.CommandRejected(player, commandId, outcome);
        }
    }

    private bool TryGetPlayer(IPlayerConnection connection, [NotNullWhen(true)] out PlayerSession? player) =>
        _players.TryGetValue(connection.PlayerId, out player) && ReferenceEquals(player.Connection, connection);

    private bool IsElevatorClosed(string sectionId) =>
        _simulation!.World.Sections[sectionId] is CorridorNode { Elevator.State: ElevatorState.Moving };

    private bool IsInsideElevator(PlayerSession player) => SectionGeometry.IsInsideElevator(
        _simulation!.World.Sections[player.CurrentSectionId].SectionType, player.LocalPosition);

    private static CommandOutcome MatchNotRunning() =>
        CommandOutcome.Rejected("MATCH_NOT_RUNNING", "The match is not currently running.");

    private sealed record Simulation(
        WorldGraph World, DoorStateMachine Doors, ElevatorService Elevators, MonsterDirector Monsters, FuseService Fuses,
        CrateService Crates, GrenadeService Grenades);
}
