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

    /// <summary>Gets the range at which a flashlight freezes a monster.</summary>
    public float FreezeRange { get; init; } = 6f;

    /// <summary>Gets the half-angle of the freezing cone in degrees; it is much narrower than the visible light.</summary>
    public float FreezeHalfAngleDegrees { get; init; } = 15f;

    /// <summary>Gets how long the light must touch a monster to freeze it.</summary>
    public float FreezeExposureSeconds { get; init; } = 0.4f;

    /// <summary>Gets how long a monster stays frozen after the light has left it.</summary>
    public float FreezeLingerSeconds { get; init; } = 0.8f;

    /// <summary>Gets how long the light can hold a monster at all; then its eyes get used to it.</summary>
    public float FreezeLimitSeconds { get; init; } = 2.5f;

    /// <summary>Gets how long the light does nothing to a monster which has got used to it.</summary>
    public float LightImmunitySeconds { get; init; } = 8f;

    /// <summary>Gets how long a monster scared by a flashbang cannot catch anyone; an AI monster runs away.</summary>
    public float FrightSeconds { get; init; } = 10f;

    /// <summary>Gets how far a stun baton reaches; it is more than a monster needs to catch.</summary>
    public float StunReach { get; init; } = 1.8f;

    /// <summary>Gets the half-angle of a strike in degrees.</summary>
    public float StunHalfAngleDegrees { get; init; } = 50f;

    /// <summary>Gets how long a strike paralyses a monster.</summary>
    public float StunSeconds { get; init; } = 5f;

    /// <summary>Gets the pause between two strikes.</summary>
    public float StunCooldownSeconds { get; init; } = 1.2f;

    /// <summary>Gets how many strikes a full baton holds. Every hit uses one, a miss is free.</summary>
    public int StunChargesMax { get; init; } = 3;

    /// <summary>Gets the strikes in the baton at the start of a match.</summary>
    public int StunChargesAtStart { get; init; } = 2;

    /// <summary>Gets the strikes added by one battery.</summary>
    public int StunChargesPerBattery { get; init; } = 1;

    /// <summary>Gets how far a flashbang can be thrown.</summary>
    public float GrenadeThrowDistance { get; init; } = 7f;

    /// <summary>Gets the time from a throw to the explosion.</summary>
    public float GrenadeFuseSeconds { get; init; } = 1.3f;

    /// <summary>Gets the radius of an explosion.</summary>
    public float GrenadeRadius { get; init; } = 5f;

    /// <summary>Gets how long an explosion blinds and deafens a player.</summary>
    public float FlashSeconds { get; init; } = 5f;

    /// <summary>Gets the time to walk away from a trap which has just been set.</summary>
    public float TrapArmingSeconds { get; init; } = 2.5f;

    /// <summary>Gets how close somebody must come to set off a trap.</summary>
    public float TrapTriggerDistance { get; init; } = 0.8f;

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
    public float CrateBatteryChance { get; init; } = 0.52f;

    /// <summary>Gets the chance that a box contains water.</summary>
    public float CrateWaterChance { get; init; } = 0.31f;

    /// <summary>Gets the chance that a box contains a flashbang; what remains is the chance of an empty box.</summary>
    public float CrateGrenadeChance { get; init; } = 0.08f;

    /// <summary>Gets how many items of each kind (batteries, water, flashbangs) a human can carry.</summary>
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
