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
/// Catching rules and the effect of light, identical for AI monsters and players who play as monsters. A monster freezes
/// for as long as it is lit. Too much light frightens it: it can move again and ignores light, but catches nobody for
/// a while. So nobody can be held in the light forever.
/// </summary>
public sealed class MonsterCondition(GameBalanceConfig config)
{
    private float _exposure;
    private float _cooldown;
    private float _windup;
    private float _fear;
    private string? _windupTargetId;

    /// <summary>Gets how long the monster stays frozen after the light has left it, in seconds.</summary>
    public float BlindRemaining { get; private set; }

    /// <summary>Gets a value indicating whether the light has frozen the monster: it cannot move, act and catch.</summary>
    public bool IsBlinded => BlindRemaining > 0f;

    /// <summary>Gets how long the monster still fears the light, in seconds.</summary>
    public float FrightRemaining { get; private set; }

    /// <summary>Gets a value indicating whether the monster is afraid: it ignores light and catches nobody.</summary>
    public bool IsFrightened => FrightRemaining > 0f;

    /// <summary>Gets a value indicating whether the monster is recovering after a catch.</summary>
    public bool IsRecovering => _cooldown > 0f;

    /// <summary>Prevents catching for the configured cooldown.</summary>
    public void StartCooldown() => _cooldown = config.CatchCooldownSeconds;

    /// <summary>Advances the timers and decides whether someone is caught during this step.</summary>
    /// <returns>The identifier of the caught human, or <see langword="null"/>.</returns>
    public string? Update(
        float deltaSeconds, string sectionId, Vector3 position, float yaw, IReadOnlyList<HumanPresence> humans)
    {
        _cooldown = MathF.Max(0f, _cooldown - deltaSeconds);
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
        FrightRemaining = MathF.Max(0f, FrightRemaining - deltaSeconds);
        if (IsFrightened)
        {
            return; // Light must not stop it from getting away.
        }

        if (isLit)
        {
            _exposure += deltaSeconds;
            _fear += deltaSeconds;
            if (_exposure >= config.FreezeExposureSeconds)
            {
                BlindRemaining = config.FreezeLingerSeconds;
            }
        }
        else
        {
            _exposure = 0f;
            BlindRemaining = MathF.Max(0f, BlindRemaining - deltaSeconds);
            if (!IsBlinded)
            {
                _fear = 0f;
            }
        }

        if (_fear >= config.FrightExposureSeconds)
        {
            _fear = 0f;
            _exposure = 0f;
            BlindRemaining = 0f;
            FrightRemaining = config.FrightSeconds;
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
