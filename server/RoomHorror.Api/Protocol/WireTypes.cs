using System.Text.Json;
using System.Text.Json.Serialization;
using RoomHorror.Game.Core;
using RoomHorror.Game.Items;

namespace RoomHorror.Api.Protocol;

public static class ProtocolConstants
{
    public const int Version = 1;
}

public enum MatchState
{
    Waiting,
    Loading,
    Running,
    Finished
}

public enum PlayerRole
{
    Human,
    Monster
}

public enum PlayerStatus
{
    Active,
    Caught,
    Escaped,
    Left
}

public enum EntityState
{
    Normal,
    Chasing,
    Blinded
}

public enum SoundKind
{
    DoorKnock,
    FuseBurned,
    DoorsSlam,
    StunHit,
    StunMiss,
    PurchaseMade
}

public enum CatchChoice
{
    BecomeMonster,
    ReturnToLobby
}

public sealed record Vector2Dto
{
    public required float X { get; init; }
    public required float Y { get; init; }
}

public sealed record Vector3Dto
{
    public required float X { get; init; }
    public required float Y { get; init; }
    public required float Z { get; init; }
}

public sealed record QuaternionDto
{
    public required float X { get; init; }
    public required float Y { get; init; }
    public required float Z { get; init; }
    public required float W { get; init; }
}

public sealed record WorldPositionDto
{
    public required string SectionId { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
    public required QuaternionDto LocalRotation { get; init; }
}

public sealed record MessageEnvelope
{
    public required int ProtocolVersion { get; init; }
    public required string Type { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CommandId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ClientTick { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MatchId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ServerTick { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Sequence { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Revision { get; init; }

    public required JsonElement Payload { get; init; }
}

public sealed record ServerEventEnvelope<TPayload>
{
    public required int ProtocolVersion { get; init; }
    public required string Type { get; init; }
    public required string MatchId { get; init; }
    public required long ServerTick { get; init; }
    public required long Sequence { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Revision { get; init; }

    public required TPayload Payload { get; init; }
}

// Client -> Server payloads.
public sealed record InputMovePayload
{
    public required float Forward { get; init; }
    public required float Strafe { get; init; }
    public required Vector2Dto Look { get; init; }
    public required bool Sprint { get; init; }
    public required long Tick { get; init; }
}

public sealed record DoorInteractPayload
{
    public required string EndpointId { get; init; }
    public required string Action { get; init; }
}

public sealed record DoorHoldPayload
{
    public required string EndpointId { get; init; }
    public required bool Hold { get; init; }
}

public sealed record ElevatorRequestPayload
{
    public required string Direction { get; init; }
}

public sealed record CrateOpenPayload
{
    public required string CrateId { get; init; }
}

public sealed record ItemPickupPayload
{
    public required string ItemId { get; init; }
}

public sealed record ItemUsePayload
{
    public required string ItemId { get; init; }
}

public sealed record GrenadeUsePayload
{
    public required string Mode { get; init; }
}

public sealed record TraderBuyPayload
{
    public required string ItemType { get; init; }
}

public sealed record FlashlightSetEnabledPayload
{
    public required bool Enabled { get; init; }
}

public sealed record CatchChoicePayload
{
    public required CatchChoice Choice { get; init; }
}

public sealed record PlayerReadyPayload
{
    public required bool Ready { get; init; }
}

public sealed record SectionReadyPayload
{
    public required string SectionId { get; init; }
}

public sealed record EmptyPayload;

// Server -> Client payloads.
public sealed record SessionStatePayload
{
    public required string PlayerId { get; init; }
    public required MatchState State { get; init; }
}

public sealed record DoorEndpointInfoDto
{
    public required string EndpointId { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
    public required QuaternionDto LocalRotation { get; init; }
}

public sealed record WorldSectionPreparePayload
{
    public required string SectionId { get; init; }
    public required SectionType SectionType { get; init; }
    public required string TemplateId { get; init; }
    public required IReadOnlyList<DoorEndpointInfoDto> DoorEndpoints { get; init; }
}

public sealed record WorldTeleportPayload
{
    public required string PlayerId { get; init; }
    public required WorldPositionDto Position { get; init; }
    public required long TeleportRevision { get; init; }
}

/// <summary>The recipient's own state after applying every input up to <see cref="LastInputTick"/>.</summary>
public sealed record PlayerStatePayload
{
    public required string PlayerId { get; init; }
    public required long LastInputTick { get; init; }
    public required WorldPositionDto Position { get; init; }
    public required long TeleportRevision { get; init; }
    public required float Stamina { get; init; }
    public required bool SprintExhausted { get; init; }
    public required PlayerStatus Status { get; init; }
    public required bool FlashlightOn { get; init; }
    public required float FlashlightCharge { get; init; }
    public required float BlindedSeconds { get; init; }
    public required float FrightenedSeconds { get; init; }
    public required float FlashedSeconds { get; init; }
    public required int StunCharges { get; init; }
    public required int HumansRemaining { get; init; }
}

public sealed record GrenadeStatePayload
{
    public required string GrenadeId { get; init; }
    public required string SectionId { get; init; }
    public required Vector3Dto Origin { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
    public required GrenadeState State { get; init; }
}

public sealed record TraderOfferDto
{
    public required string ItemType { get; init; }
    public required int Price { get; init; }
}

public sealed record TraderStatePayload
{
    public required string SectionId { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
    public required IReadOnlyList<TraderOfferDto> Offers { get; init; }

    /// <summary>The wallet of the recipient; null without a profile.</summary>
    public required int? Coins { get; init; }
}

public sealed record ItemStatePayload
{
    public required string ItemId { get; init; }
    public required string ItemType { get; init; }
    public required string SectionId { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
    public required bool Available { get; init; }
}

public sealed record CrateStatePayload
{
    public required string CrateId { get; init; }
    public required string SectionId { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
    public required bool Opened { get; init; }
}

/// <summary>What the recipient has found in a box; the item type is null when it was empty.</summary>
public sealed record CrateResultPayload
{
    public required string CrateId { get; init; }
    public required string? ItemType { get; init; }
}

public sealed record WorldSoundPayload
{
    public required SoundKind Sound { get; init; }
    public required string SectionId { get; init; }
    public required Vector3Dto LocalPosition { get; init; }
}

public sealed record EntitySnapshotDto
{
    public required string EntityId { get; init; }
    public required PlayerRole Role { get; init; }
    public required EntityState State { get; init; }
    public required bool FlashlightOn { get; init; }
    public required WorldPositionDto Position { get; init; }
    public required long Revision { get; init; }
}

public sealed record EntitySnapshotPayload
{
    public required IReadOnlyList<EntitySnapshotDto> Entities { get; init; }
}

public sealed record DoorStatePayload
{
    public required string EndpointId { get; init; }
    public required DoorState State { get; init; }
    public required long Revision { get; init; }
    public required string? LinkId { get; init; }
}

public sealed record ElevatorStatePayload
{
    public required string ElevatorId { get; init; }
    public required int Floor { get; init; }
    public required ElevatorState State { get; init; }
    public required string? Direction { get; init; }
}

public sealed record InventoryItemDto
{
    public required string ItemId { get; init; }
    public required string ItemType { get; init; }
    public required int Quantity { get; init; }
}

public sealed record InventoryChangedPayload
{
    public required string PlayerId { get; init; }
    public required long Revision { get; init; }
    public required IReadOnlyList<InventoryItemDto> Items { get; init; }
}

public sealed record PlayerCaughtPayload
{
    public required string PlayerId { get; init; }
    public required string? CaughtById { get; init; }
}

public sealed record PlayerRoleChangedPayload
{
    public required string PlayerId { get; init; }
    public required PlayerRole Role { get; init; }
}

/// <summary>Coins the recipient has just earned.</summary>
public sealed record RewardGrantedPayload
{
    public required string Reason { get; init; }
    public required int Coins { get; init; }
}

public sealed record PlayerEscapedPayload
{
    public required string PlayerId { get; init; }
}

public sealed record MatchFinishedPayload
{
    public required IReadOnlyList<string> EscapedPlayerIds { get; init; }
}

public sealed record ErrorCommandRejectedPayload
{
    public required string CommandId { get; init; }
    public required string Code { get; init; }
    public required string Message { get; init; }
}
