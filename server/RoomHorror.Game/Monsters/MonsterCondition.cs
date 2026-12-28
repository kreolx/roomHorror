using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Movement;

namespace RoomHorror.Game.Monsters;

/// <summary>What monsters can perceive about an active human.</summary>
public readonly record struct HumanPresence(
    string Id, string SectionId, Vector3 Position, float Yaw, float Pitch, bool FlashlightOn, bool IsRunning);

/// <summary>Blinding and catching rules, identical for AI monsters and players who play as monsters.</summary>
public sealed class MonsterCondition(GameBalanceConfig config)
{
    private float _exposure;
    private float _protection;
    private float _cooldown;
    private float _windup;
    private string? _windupTargetId;

    /// <summary>Gets the remaining blindness in seconds.</summary>
    public float BlindRemaining { get; private set; }

    /// <summary>Gets a value indicating whether the monster is blinded.</summary>
    public bool IsBlinded => BlindRemaining > 0f;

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
        _protection = MathF.Max(0f, _protection - deltaSeconds);
        if (IsBlinded)
        {
            BlindRemaining = MathF.Max(0f, BlindRemaining - deltaSeconds);
            _protection = config.BlindProtectionSeconds;
        }
        else if (_protection <= 0f && humans.Any(human => human.SectionId == sectionId && IsLit(human, position, yaw)))
        {
            _exposure += deltaSeconds;
            if (_exposure >= config.BlindExposureSeconds)
            {
                _exposure = 0f;
                BlindRemaining = config.BlindSeconds;
            }
        }
        else
        {
            _exposure = 0f;
        }

        string? targetId = IsBlinded || IsRecovering ? null : FindReachable(sectionId, position, yaw, humans);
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

    private string? FindReachable(string sectionId, Vector3 position, float yaw, IReadOnlyList<HumanPresence> humans)
    {
        string? nearestId = null;
        float nearestDistance = config.CatchDistance;
        foreach (HumanPresence human in humans)
        {
            Vector3 offset = human.Position - position;
            float distance = offset.Length();
            bool isInFront = distance < 0.3f || Vector3.Dot(offset / distance, SectionGeometry.Forward(yaw)) > 0.3f;
            if (human.SectionId == sectionId && distance <= nearestDistance && isInFront)
            {
                nearestId = human.Id;
                nearestDistance = distance;
            }
        }

        return nearestId;
    }

    private bool IsLit(HumanPresence human, Vector3 position, float yaw)
    {
        Vector3 toMonster = position - human.Position;
        float distance = toMonster.Length();
        if (!human.FlashlightOn || distance > config.BlindRange || distance < 0.01f)
        {
            return false;
        }

        // Eyes and the face of the monster are at about the same height, so the beam has to be roughly level.
        Vector3 beam = SectionGeometry.Forward(human.Yaw) * MathF.Cos(human.Pitch);
        beam.Y = MathF.Sin(human.Pitch);
        Vector3 direction = toMonster / distance;
        return Vector3.Dot(beam, direction) >= MathF.Cos(config.BlindHalfAngleDegrees * MathF.PI / 180f) &&
            Vector3.Dot(SectionGeometry.Forward(yaw), -direction) > 0.3f;
    }
}
