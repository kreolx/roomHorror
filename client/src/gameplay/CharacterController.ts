import { MathUtils, PerspectiveCamera, Vector3 } from "three";
import type { InputSnapshot } from "../input/InputManager";
import type { InputMovePayload, PlayerStatePayload } from "../network/messages";
import type { QuaternionPayload, WorldPosition } from "../world/types";
import { LOOK_SENSITIVITY, MAX_PITCH, MAX_STAMINA, STEP_SECONDS, stepMovement } from "./movement";
import type { MovementIntent, MovementState, MovementWorld } from "./movement";
import { toYawPitch } from "./orientation";

const EYE_HEIGHT = 1.62;
const MAX_PENDING_INPUTS = 60;
/** Corrections above this distance are shown at once instead of being smoothed. */
const MAX_SMOOTHED_ERROR = 1;
const ERROR_DECAY_PER_SECOND = 12;
const STANDING: MovementIntent = { forward: 0, strafe: 0, sprint: false };

/**
 * First-person prediction. Input is sampled into fixed steps identical to the server's; every server state
 * acknowledges some of them, and the remaining ones are replayed on top of it.
 */
export class CharacterController {
  /** Predicted floor position after the latest step. */
  public readonly position = new Vector3();

  private readonly previousPosition = new Vector3();
  private readonly errorOffset = new Vector3();
  private pending: InputMovePayload[] = [];
  private stepAccumulator = 0;
  private lookX = 0;
  private lookY = 0;
  private yaw = 0;
  private pitch = 0;
  private stamina = MAX_STAMINA;
  private sprintExhausted = false;
  private tick = 0;
  private lastTeleportRevision = -1;
  private currentSectionId = "";
  /** A monster in the light can only look around. */
  private isFrozen = false;

  public constructor(private readonly camera: PerspectiveCamera) {
    this.syncCamera();
  }

  public get staminaValue(): number {
    return this.stamina;
  }

  public get sectionId(): string {
    return this.currentSectionId;
  }

  /** Forgets everything about the previous match. */
  public reset(): void {
    this.clearPrediction();
    this.yaw = 0;
    this.pitch = 0;
    this.stamina = MAX_STAMINA;
    this.sprintExhausted = false;
    this.isFrozen = false;
    this.lastTeleportRevision = -1;
    this.currentSectionId = "";
    this.moveTo(0, 0);
    this.syncCamera();
  }

  /** Drops inputs which may have been lost together with the connection. */
  public clearPrediction(): void {
    this.pending = [];
    this.stepAccumulator = 0;
    this.lookX = 0;
    this.lookY = 0;
  }

  /** Advances prediction and returns the inputs to send, one per completed fixed step. */
  public update(deltaSeconds: number, input: InputSnapshot, world: MovementWorld): InputMovePayload[] {
    this.lookX += input.look.x;
    this.lookY += input.look.y;
    this.stepAccumulator += deltaSeconds;

    const commands: InputMovePayload[] = [];
    while (this.stepAccumulator >= STEP_SECONDS) {
      this.stepAccumulator -= STEP_SECONDS;
      this.tick += 1;
      const command: InputMovePayload = {
        forward: input.forward,
        strafe: input.strafe,
        look: { x: this.lookX, y: this.lookY },
        sprint: input.sprint,
        tick: this.tick,
      };
      this.lookX = 0;
      this.lookY = 0;
      this.applyStep(command, world);
      this.pending.push(command);
      commands.push(command);
    }
    if (this.pending.length > MAX_PENDING_INPUTS) {
      this.pending = this.pending.slice(-MAX_PENDING_INPUTS);
    }

    this.errorOffset.multiplyScalar(Math.exp(-ERROR_DECAY_PER_SECOND * deltaSeconds));
    this.syncCamera();
    return commands;
  }

  /**
   * Applies a server teleport; returns false for a stale one. A player.state with the same revision follows it.
   * With a `cameFrom` position in the new section the camera glides from there instead of jumping.
   */
  public teleport(target: WorldPosition, teleportRevision: number, cameFrom: Vector3 | null = null): boolean {
    if (teleportRevision <= this.lastTeleportRevision) {
      return false;
    }
    this.lastTeleportRevision = teleportRevision;
    this.currentSectionId = target.sectionId;
    this.setOrientation(target.localRotation);
    this.moveTo(target.localPosition.x, target.localPosition.z);
    if (cameFrom !== null) {
      this.errorOffset.subVectors(cameFrom, this.position).setY(0).clampLength(0, MAX_SMOOTHED_ERROR);
    }
    this.syncCamera();
    return true;
  }

  /** Rebases prediction on an acknowledged server state and replays newer inputs. */
  public reconcile(state: PlayerStatePayload, world: MovementWorld): void {
    if (state.teleportRevision !== this.lastTeleportRevision) {
      return;
    }
    const predicted = this.position.clone();
    const interpolatedFrom = this.previousPosition.clone();

    this.pending = this.pending.filter((command) => command.tick > state.lastInputTick);
    this.position.set(state.position.localPosition.x, 0, state.position.localPosition.z);
    this.setOrientation(state.position.localRotation);
    this.stamina = state.stamina;
    this.sprintExhausted = state.sprintExhausted;
    this.isFrozen = state.blindedSeconds > 0;
    for (const command of this.pending) {
      this.applyStep(command, world);
    }

    // The camera is between two steps now. Both of them move by the correction, and the offset hides it, so the
    // picture does not jump; with a correct prediction nothing changes at all.
    const correction = this.position.clone().sub(predicted);
    this.previousPosition.copy(interpolatedFrom).add(correction);
    this.errorOffset.sub(correction);
    if (this.errorOffset.length() > MAX_SMOOTHED_ERROR) {
      this.errorOffset.set(0, 0, 0);
    }
  }

  private applyStep(command: InputMovePayload, world: MovementWorld): void {
    this.yaw = MathUtils.euclideanModulo(this.yaw - command.look.x * LOOK_SENSITIVITY + Math.PI, Math.PI * 2) - Math.PI;
    this.pitch = clampPitch(this.pitch - command.look.y * LOOK_SENSITIVITY);
    this.previousPosition.copy(this.position);
    const next: MovementState = stepMovement(world, {
      x: this.position.x,
      z: this.position.z,
      stamina: this.stamina,
      sprintExhausted: this.sprintExhausted,
    }, this.yaw, this.isFrozen ? STANDING : command);
    this.position.set(next.x, 0, next.z);
    this.stamina = next.stamina;
    this.sprintExhausted = next.sprintExhausted;
  }

  private moveTo(x: number, z: number): void {
    this.position.set(x, 0, z);
    this.previousPosition.copy(this.position);
    this.errorOffset.set(0, 0, 0);
  }

  private setOrientation(rotation: QuaternionPayload): void {
    const { yaw, pitch } = toYawPitch(rotation);
    this.yaw = MathUtils.euclideanModulo(yaw + Math.PI, Math.PI * 2) - Math.PI;
    this.pitch = clampPitch(pitch);
  }

  private syncCamera(): void {
    this.camera.position
      .lerpVectors(this.previousPosition, this.position, this.stepAccumulator / STEP_SECONDS)
      .add(this.errorOffset);
    this.camera.position.y += EYE_HEIGHT;
    // Look which is not part of a step yet is still visible immediately.
    this.camera.rotation.set(
      clampPitch(this.pitch - this.lookY * LOOK_SENSITIVITY),
      this.yaw - this.lookX * LOOK_SENSITIVITY,
      0,
      "YXZ",
    );
  }
}

function clampPitch(pitch: number): number {
  return MathUtils.clamp(pitch, -MAX_PITCH, MAX_PITCH);
}
