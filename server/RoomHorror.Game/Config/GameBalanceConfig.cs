namespace RoomHorror.Game.Config;

/// <summary>
/// The single source of movement, stamina and interaction balance. The client mirrors it in src/gameplay/movement.ts.
/// </summary>
public sealed record GameBalanceConfig
{
    /// <summary>Gets the base walking speed in local section units per second.</summary>
    public float WalkSpeed { get; init; } = 3f;

    /// <summary>Gets the base running speed in local section units per second.</summary>
    public float RunSpeed { get; init; } = 5f;

    /// <summary>Gets the maximum stamina.</summary>
    public float StaminaMax { get; init; } = 100f;

    /// <summary>Gets the stamina consumed per second while running.</summary>
    public float StaminaDrainPerSecond { get; init; } = 20f;

    /// <summary>Gets the stamina restored per second while not running.</summary>
    public float StaminaRecoveryPerSecond { get; init; } = 15f;

    /// <summary>Gets the stamina threshold required to resume running after exhaustion.</summary>
    public float RunResumeThreshold { get; init; } = 15f;

    /// <summary>Gets the maximum authoritative door/item interaction distance.</summary>
    public float InteractionDistance { get; init; } = 3f;

    /// <summary>Gets the distance at which a monster can catch a human.</summary>
    public float CatchDistance { get; init; } = 1.1f;

    /// <summary>Gets how long a human must stay within reach before being caught.</summary>
    public float CatchWindupSeconds { get; init; } = 0.35f;

    /// <summary>Gets how long a monster cannot catch anyone after a catch or a transformation.</summary>
    public float CatchCooldownSeconds { get; init; } = 4f;

    /// <summary>Gets the range at which a flashlight blinds.</summary>
    public float BlindRange { get; init; } = 8f;

    /// <summary>Gets the half-angle of the blinding cone in degrees.</summary>
    public float BlindHalfAngleDegrees { get; init; } = 15f;

    /// <summary>Gets how long the light must stay on the face of a monster to blind it.</summary>
    public float BlindExposureSeconds { get; init; } = 0.4f;

    /// <summary>Gets how long a monster stays blinded.</summary>
    public float BlindSeconds { get; init; } = 3f;

    /// <summary>Gets the immunity after recovering, which prevents endless blinding.</summary>
    public float BlindProtectionSeconds { get; init; } = 6f;

    /// <summary>Gets the range at which a flashlight freezes an AI monster.</summary>
    public float FreezeRange { get; init; } = 10f;

    /// <summary>Gets the half-angle of the freezing cone in degrees; it is a little narrower than the visible light.</summary>
    public float FreezeHalfAngleDegrees { get; init; } = 22f;

    /// <summary>Gets how long the light must touch an AI monster to freeze it.</summary>
    public float FreezeExposureSeconds { get; init; } = 0.15f;

    /// <summary>Gets how long an AI monster stays frozen after the light has left it.</summary>
    public float FreezeLingerSeconds { get; init; } = 2.5f;

    /// <summary>Gets how much light in one freeze makes an AI monster run away.</summary>
    public float FrightExposureSeconds { get; init; } = 3f;

    /// <summary>Gets how long a frightened monster runs away without noticing or catching anyone.</summary>
    public float FrightSeconds { get; init; } = 8f;

    /// <summary>Gets the speed of a chasing AI monster relative to a human, who can therefore gain distance.</summary>
    public float ChaseSpeedFactor { get; init; } = 0.88f;

    /// <summary>Gets how far AI monsters see a human.</summary>
    public float SightRange { get; init; } = 14f;

    /// <summary>Gets how far AI monsters see a human with a lit flashlight.</summary>
    public float LitSightRange { get; init; } = 24f;

    /// <summary>Gets the half-angle of AI vision in degrees.</summary>
    public float SightHalfAngleDegrees { get; init; } = 65f;

    /// <summary>Gets how far AI monsters hear running.</summary>
    public float RunningNoiseRange { get; init; } = 12f;

    /// <summary>Gets the delay before the first AI monster appears.</summary>
    public float FirstMonsterDelaySeconds { get; init; } = 30f;

    /// <summary>Gets the minimum delay before a monster that lost everyone comes back.</summary>
    public float MonsterReturnMinSeconds { get; init; } = 15f;

    /// <summary>Gets the maximum delay before a monster that lost everyone comes back.</summary>
    public float MonsterReturnMaxSeconds { get; init; } = 35f;

    /// <summary>Gets how many humans one additional AI monster is added for.</summary>
    public int HumansPerExtraMonster { get; init; } = 3;

    /// <summary>Gets the chance that the first searched apartment of a floor contains an elevator fuse.</summary>
    public float FuseBaseChance { get; init; } = 0.25f;

    /// <summary>Gets how much every empty apartment in a row raises the chance of the next one.</summary>
    public float FuseChanceStep { get; init; } = 0.25f;

    /// <summary>Gets the distance at which items can be picked up.</summary>
    public float PickupDistance { get; init; } = 1.6f;

    /// <summary>Gets the smallest number of boxes in a corridor.</summary>
    public int CorridorCratesMin { get; init; } = 2;

    /// <summary>Gets the largest number of boxes in a corridor.</summary>
    public int CorridorCratesMax { get; init; } = 4;

    /// <summary>Gets the smallest number of boxes in an apartment.</summary>
    public int ApartmentCratesMin { get; init; }

    /// <summary>Gets the largest number of boxes in an apartment.</summary>
    public int ApartmentCratesMax { get; init; } = 2;

    /// <summary>Gets the chance that a box contains a battery.</summary>
    public float CrateBatteryChance { get; init; } = 0.55f;

    /// <summary>Gets the chance that a box contains water; what remains is the chance of an empty box.</summary>
    public float CrateWaterChance { get; init; } = 0.34f;

    /// <summary>Gets how many batteries, and separately how many bottles of water, a human can carry.</summary>
    public int MaxSupplies { get; init; } = 3;

    /// <summary>Gets the charge of a full flashlight.</summary>
    public float FlashlightChargeMax { get; init; } = 100f;

    /// <summary>Gets the charge a lit flashlight uses per second.</summary>
    public float FlashlightDrainPerSecond { get; init; } = 0.8f;

    /// <summary>Gets the charge below which the light gets weaker and reaches less far.</summary>
    public float FlashlightDimCharge { get; init; } = 30f;

    /// <summary>Gets the charge added by one battery.</summary>
    public float BatteryCharge { get; init; } = 50f;

    /// <summary>Gets how long a disconnected human may return before being counted as lost.</summary>
    public float ReconnectSeconds { get; init; } = 60f;
}
