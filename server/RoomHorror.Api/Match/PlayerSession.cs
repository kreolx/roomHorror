using System.Numerics;
using RoomHorror.Api.Economy;
using RoomHorror.Api.Networking;
using RoomHorror.Api.Protocol;
using RoomHorror.Game.Config;
using RoomHorror.Game.Monsters;
using RoomHorror.Game.Movement;

namespace RoomHorror.Api.Match;

/// <summary>One accepted client input, which covers exactly one movement step.</summary>
internal readonly record struct PlayerInput(long Tick, MovementIntent Intent, float LookX, float LookY);

/// <summary>The authoritative state of one participant of a match.</summary>
internal sealed class PlayerSession(string playerId, PlayerRole role, GameBalanceConfig balance, string? profileId = null)
{
    public string PlayerId { get; } = playerId;
    /// <summary>The wallet and the stash of the player; null for players without a profile.</summary>
    public string? ProfileId { get; } = profileId;

    /// <summary>What the player took from the stash; null when nothing has to be returned.</summary>
    public Supplies? BroughtSupplies { get; set; }

    /// <summary>Whether a victory of the monsters is also an achievement of this player.</summary>
    public bool HasHunted { get; set; } = role == PlayerRole.Monster;

    public PlayerRole Role { get; set; } = role;
    public PlayerStatus Status { get; set; } = PlayerStatus.Active;
    public MonsterCondition MonsterCondition { get; } = new(balance);
    public bool FlashlightOn { get; set; }
    public float FlashlightCharge { get; set; } = balance.FlashlightChargeMax;

    /// <summary>The strength of the light from 0 to 1; it falls when the battery is almost empty.</summary>
    public float LightPower => Math.Clamp(FlashlightCharge / balance.FlashlightDimCharge, 0f, 1f);

    public bool IsRunning { get; set; }

    /// <summary>Whether the player still decides the outcome of the match as a human.</summary>
    public bool IsHumanInPlay => Role == PlayerRole.Human && Status is PlayerStatus.Active or PlayerStatus.Caught;

    /// <summary>Whether the player currently has a body in the world.</summary>
    public bool IsPresent => Connection is not null && Status == PlayerStatus.Active;

    public float DisconnectedSeconds { get; set; }

    /// <summary>The elevator fuse the player carries; there is room for only one.</summary>
    public string? CarriedFuseId { get; set; }
    /// <summary>The consumables in the bag.</summary>
    public Supplies Bag { get; set; }

    /// <summary>The strikes left in the stun baton.</summary>
    public int StunCharges { get; set; } = balance.StunChargesAtStart;

    /// <summary>The time until the baton can strike again.</summary>
    public float StunCooldown { get; set; }

    /// <summary>How long a flashbang still blinds and deafens the player.</summary>
    public float FlashedSeconds { get; set; }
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
