using System.Numerics;
using RoomHorror.Api.Networking;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Config;
using RoomHorror.Game.Monsters;
using RoomHorror.Game.Movement;

namespace RoomHorror.Api.Match;

/// <summary>One accepted client input, which covers exactly one movement step.</summary>
internal readonly record struct PlayerInput(long Tick, MovementIntent Intent, float LookX, float LookY);

/// <summary>The authoritative state of one participant of a match.</summary>
internal sealed class PlayerSession(string playerId, PlayerRole role, GameBalanceConfig balance)
{
    public string PlayerId { get; } = playerId;
    public PlayerRole Role { get; set; } = role;
    public PlayerStatus Status { get; set; } = PlayerStatus.Active;
    public MonsterCondition MonsterCondition { get; } = new(balance);
    public bool FlashlightOn { get; set; }
    public bool IsRunning { get; set; }

    /// <summary>Whether the player still decides the outcome of the match as a human.</summary>
    public bool IsHumanInPlay => Role == PlayerRole.Human && Status is PlayerStatus.Active or PlayerStatus.Caught;

    /// <summary>Whether the player currently has a body in the world.</summary>
    public bool IsPresent => Connection is not null && Status == PlayerStatus.Active;

    public float DisconnectedSeconds { get; set; }

    /// <summary>The elevator fuse the player carries; there is room for only one.</summary>
    public string? CarriedFuseId { get; set; }
    public long InventoryRevision { get; set; }
    public IPlayerConnection? Connection { get; set; }

    public string CurrentSectionId { get; set; } = string.Empty;
    public int CurrentFloor { get; set; }
    public MovementState Movement { get; set; } = new(Vector3.Zero, balance.StaminaMax, false);
    public Vector3 LocalPosition => Movement.Position;
    public float Yaw { get; set; }
    public float Pitch { get; set; }
    public Quaternion LocalRotation => Quaternion.CreateFromYawPitchRoll(Yaw, Pitch, 0f);

    public Queue<PlayerInput> PendingInputs { get; } = new();
    public long LastReceivedInputTick { get; set; } = -1;
    public long LastProcessedInputTick { get; set; } = -1;

    /// <summary>Movement steps the player may still make; it bounds speed to real time plus a small burst.</summary>
    public int StepBudget { get; set; }

    public long EntityRevision { get; set; } = 1;
    public long TeleportRevision { get; set; }
    public string? HeldEndpointId { get; set; }
}
