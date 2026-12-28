using System.Numerics;
using RoomHorror.Game.Config;
using RoomHorror.Game.Core;

namespace RoomHorror.Game.Movement;

/// <summary>One fixed-step movement request in the character's own axes.</summary>
public readonly record struct MovementIntent(float Forward, float Strafe, bool Sprint);

/// <summary>The part of a character that movement changes.</summary>
public readonly record struct MovementState(Vector3 Position, float Stamina, bool SprintExhausted);

/// <summary>
/// Fixed-step character movement with collisions and stamina. The client runs the same algorithm for prediction
/// (src/gameplay/movement.ts), so any change here must be mirrored there.
/// </summary>
public static class MovementSimulator
{
    /// <summary>Duration of one movement step. Clients send exactly one input per step.</summary>
    public const float StepSeconds = 0.05f;

    private const float MaxSubstepDistance = 0.05f;

    // Keeps the substep count equal in single and double precision.
    private const float SubstepEpsilon = 1e-4f;

    /// <summary>Advances a character by one step.</summary>
    /// <param name="sectionType">The template of the current section.</param>
    /// <param name="doors">The doors of the current section.</param>
    /// <param name="state">The state before the step.</param>
    /// <param name="yaw">The view yaw in radians; zero looks along -Z.</param>
    /// <param name="intent">The requested movement.</param>
    /// <param name="config">The balance values.</param>
    /// <param name="crossedDoor">The door whose plane was crossed; the caller performs the transition.</param>
    /// <param name="isElevatorClosed">Whether the elevator doors of a corridor are closed.</param>
    /// <returns>The state after the step.</returns>
    public static MovementState Step(
        SectionType sectionType,
        IReadOnlyList<DoorEndpoint> doors,
        MovementState state,
        float yaw,
        MovementIntent intent,
        GameBalanceConfig config,
        out DoorEndpoint? crossedDoor,
        bool isElevatorClosed = false)
    {
        crossedDoor = null;
        float magnitude = MathF.Sqrt((intent.Forward * intent.Forward) + (intent.Strafe * intent.Strafe));
        bool isMoving = magnitude > 0.001f;
        bool exhausted = state.Stamina <= 0f ||
            (state.SprintExhausted && state.Stamina < config.RunResumeThreshold);
        bool sprinting = intent.Sprint && isMoving && !exhausted;

        float stamina = sprinting
            ? MathF.Max(0f, state.Stamina - (config.StaminaDrainPerSecond * StepSeconds))
            : MathF.Min(config.StaminaMax, state.Stamina + (config.StaminaRecoveryPerSecond * StepSeconds));
        Vector3 position = state.Position;
        if (isMoving)
        {
            float scale = (sprinting ? config.RunSpeed : config.WalkSpeed) * StepSeconds / MathF.Max(1f, magnitude);
            float sinYaw = MathF.Sin(yaw);
            float cosYaw = MathF.Cos(yaw);
            var displacement = new Vector3(
                ((-sinYaw * intent.Forward) + (cosYaw * intent.Strafe)) * scale,
                0f,
                ((-cosYaw * intent.Forward) - (sinYaw * intent.Strafe)) * scale);
            position = Slide(sectionType, doors, position, displacement, isElevatorClosed, out crossedDoor);
        }

        return new MovementState(position, stamina, exhausted || stamina <= 0f);
    }

    private static Vector3 Slide(
        SectionType sectionType,
        IReadOnlyList<DoorEndpoint> doors,
        Vector3 position,
        Vector3 displacement,
        bool isElevatorClosed,
        out DoorEndpoint? crossedDoor)
    {
        crossedDoor = null;
        int substeps = Math.Max(1, (int)MathF.Ceiling((displacement.Length() / MaxSubstepDistance) - SubstepEpsilon));
        Vector3 delta = displacement / substeps;
        for (int index = 0; index < substeps; index++)
        {
            // Try the full move first, then slide along each axis.
            Vector3[] candidates =
            [
                position + delta,
                position + new Vector3(delta.X, 0f, 0f),
                position + new Vector3(0f, 0f, delta.Z),
            ];
            foreach (Vector3 candidate in candidates)
            {
                crossedDoor = SectionGeometry.FindCrossedDoor(doors, position, candidate);
                if (crossedDoor is not null)
                {
                    return position;
                }

                if (SectionGeometry.IsWalkable(sectionType, doors, candidate, isElevatorClosed))
                {
                    position = candidate;
                    break;
                }
            }
        }

        return position;
    }
}
