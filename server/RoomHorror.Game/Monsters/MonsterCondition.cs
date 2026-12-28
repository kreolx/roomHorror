using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Monsters;

/// <summary>What monsters can perceive about an active human.</summary>
/// <remarks>
/// LightPower is 1 for a well charged flashlight and falls together with its charge. IsCabinClosed tells that the
/// elevator doors in the corridor of the human are closed, whichever side the human is on.
/// </remarks>
public readonly record struct HumanPresence(
    string Id, string SectionId, Vector3 Position, float Yaw, float Pitch, bool FlashlightOn, bool IsRunning,
    float LightPower = 1f, bool IsCabinClosed = false)
{
    /// <summary>Tests whether nothing separates a monster from the human: neither a section nor closed elevator doors.</summary>
    /// <param name="sectionId">The section of the monster.</param>
    /// <param name="position">The position of the monster.</param>
    /// <returns><see langword="true"/> when they are in the same space.</returns>
    public bool IsInSameSpace(string sectionId, Vector3 position) => SectionId == sectionId && (!IsCabinClosed ||
        SectionGeometry.IsInsideElevator(SectionType.Corridor, Position) ==
        SectionGeometry.IsInsideElevator(SectionType.Corridor, position));
}

/// <summary>
/// Catching rules and everything that stops a monster, identical for AI monsters and players who play as monsters.
/// Light holds a monster for a moment, then its eyes get used to it. A stun baton paralyses it for a fixed time. Only a
/// flashbang puts it to flight: a scared monster catches nobody for a while.
/// </summary>
public sealed class MonsterCondition(GameBalanceConfig config)
{
    private float _exposure;
    private float _cooldown;
    private float _windup;
    private float _lightFreeze;
    private float _lightTotal;
    private float _lightImmunity;
    private float _stun;
    private string? _windupTargetId;

    /// <summary>Gets how long the monster stays motionless at least, in seconds.</summary>
    public float BlindRemaining => MathF.Max(_lightFreeze, _stun);

    /// <summary>Gets a value indicating whether light or a baton has stopped the monster: it cannot move, act and catch.</summary>
    public bool IsBlinded => BlindRemaining > 0f;

    /// <summary>Gets how long the monster is still scared, in seconds.</summary>
    public float FrightRemaining { get; private set; }

    /// <summary>Gets a value indicating whether the monster is scared: it ignores light and catches nobody.</summary>
    public bool IsFrightened => FrightRemaining > 0f;

    /// <summary>Gets a value indicating whether the monster is recovering after a catch.</summary>
    public bool IsRecovering => _cooldown > 0f;

    /// <summary>Prevents catching for the configured cooldown.</summary>
    public void StartCooldown() => _cooldown = config.CatchCooldownSeconds;

    /// <summary>Paralyses the monster with a stun baton.</summary>
    public void Stun() => _stun = config.StunSeconds;

    /// <summary>Scares the monster with a flashbang, which also ends a paralysis: it has to run.</summary>
    public void Scare()
    {
        _stun = 0f;
        _lightFreeze = 0f;
        _lightTotal = 0f;
        FrightRemaining = config.FrightSeconds;
    }

    /// <summary>Advances the timers and decides whether someone is caught during this step.</summary>
    /// <returns>The identifier of the caught human, or <see langword="null"/>.</returns>
    public string? Update(
        float deltaSeconds, string sectionId, Vector3 position, float yaw, IReadOnlyList<HumanPresence> humans)
    {
        _cooldown = MathF.Max(0f, _cooldown - deltaSeconds);
        _stun = MathF.Max(0f, _stun - deltaSeconds);
        FrightRemaining = MathF.Max(0f, FrightRemaining - deltaSeconds);
        UpdateFreeze(deltaSeconds, humans.Any(human => human.IsInSameSpace(sectionId, position) &&
            IsLit(human, position, config.FreezeRange, config.FreezeHalfAngleDegrees)));

        string? targetId = IsBlinded || IsRecovering || IsFrightened ? null : FindReachable(sectionId, position, yaw, humans);
        _windup = targetId is not null && targetId == _windupTargetId ? _windup + deltaSeconds : 0f;
        _windupTargetId = targetId;
        if (targetId is null || _windup < config.CatchWindupSeconds)
        {
            return null;
        }

        _windupTargetId = null;
        StartCooldown();
        return targetId;
    }

    private void UpdateFreeze(float deltaSeconds, bool isLit)
    {
        _lightImmunity = MathF.Max(0f, _lightImmunity - deltaSeconds);
        if (IsFrightened || _lightImmunity > 0f)
        {
            _exposure = 0f;
            _lightFreeze = 0f;
            return;
        }

        _lightFreeze = MathF.Max(0f, _lightFreeze - deltaSeconds);
        _exposure = isLit ? _exposure + deltaSeconds : 0f;
        if (_exposure >= config.FreezeExposureSeconds)
        {
            _lightFreeze = config.FreezeLingerSeconds;
        }

        // The whole time counts, so switching the light on and off does not hold a monster any longer.
        _lightTotal = _lightFreeze > 0f ? _lightTotal + deltaSeconds : 0f;
        if (_lightTotal >= config.FreezeLimitSeconds)
        {
            _lightTotal = 0f;
            _exposure = 0f;
            _lightFreeze = 0f;
            _lightImmunity = config.LightImmunitySeconds;
        }
    }

    private string? FindReachable(string sectionId, Vector3 position, float yaw, IReadOnlyList<HumanPresence> humans)
    {
        string? nearestId = null;
        float nearestDistance = config.CatchDistance;
        foreach (HumanPresence human in humans)
        {
            Vector3 offset = human.Position - position;
            float distance = offset.Length();
            bool isInFront = distance < 0.3f || Vector3.Dot(offset / distance, SectionGeometry.Forward(yaw)) > 0.3f;
            if (human.IsInSameSpace(sectionId, position) && distance <= nearestDistance && isInFront)
            {
                nearestId = human.Id;
                nearestDistance = distance;
            }
        }

        return nearestId;
    }

    private static bool IsLit(HumanPresence human, Vector3 position, float range, float halfAngleDegrees)
    {
        Vector3 toMonster = position - human.Position;
        float distance = toMonster.Length();
        if (!human.FlashlightOn || distance > range * human.LightPower || distance < 0.01f)
        {
            return false;
        }

        // The eyes of both are at about the same height, so the beam has to be roughly level.
        Vector3 beam = SectionGeometry.Forward(human.Yaw) * MathF.Cos(human.Pitch);
        beam.Y = MathF.Sin(human.Pitch);
        return Vector3.Dot(beam, toMonster / distance) >= MathF.Cos(halfAngleDegrees * MathF.PI / 180f);
    }
}
