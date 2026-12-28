/**
 * Client copy of the server movement step (server/RoomHorror.Game/Movement and Config/GameBalanceConfig.cs).
 * Prediction is only smooth while both sides compute the same result, so change them together.
 */
export type MovementDoorState = "Closed" | "Opening" | "Open" | "Closing" | "Blocked";
export type MovementSectionType = "Apartment" | "Corridor";

export interface MovementDoor {
  readonly x: number;
  readonly z: number;
  /** Inward normal on the floor plane. */
  readonly normalX: number;
  readonly normalZ: number;
  readonly state: MovementDoorState;
}

export interface MovementWorld {
  readonly sectionType: MovementSectionType;
  readonly doors: readonly MovementDoor[];
  /** The elevator doors of a corridor are closed during a ride. */
  readonly isElevatorClosed: boolean;
}

export interface MovementIntent {
  readonly forward: number;
  readonly strafe: number;
  readonly sprint: boolean;
}

export interface MovementState {
  readonly x: number;
  readonly z: number;
  readonly stamina: number;
  readonly sprintExhausted: boolean;
}

export const STEP_SECONDS = 0.05;
export const LOOK_SENSITIVITY = 0.0022;
export const MAX_PITCH = (Math.PI * 89) / 180;
export const INTERACTION_DISTANCE = 3;
export const ITEM_PICKUP_DISTANCE = 1.6;
export const MAX_STAMINA = 100;

const WALK_SPEED = 3;
const RUN_SPEED = 5;
const STAMINA_DRAIN_PER_SECOND = 20;
const STAMINA_RECOVERY_PER_SECOND = 15;
const RUN_RESUME_THRESHOLD = 15;
const MAX_SUBSTEP_DISTANCE = 0.05;
/** Keeps the substep count equal in single and double precision. */
const SUBSTEP_EPSILON = 1e-4;
const DOORWAY_HALF_WIDTH = 0.375;
const DOORWAY_DEPTH = 0.5;

type FloorRect = readonly [minX: number, maxX: number, minZ: number, maxZ: number];

const CORRIDOR_AREA: FloorRect = [-1.61, 1.61, -16.61, 16.61];
const ELEVATOR_OPENING: FloorRect = [-0.58, 0.58, -17.45, -16.55];
const ELEVATOR_CABIN: FloorRect = [-1.13, 1.13, -19.13, -17.39];
const APARTMENT_AREA: FloorRect = [-2.11, 2.11, -2.11, 2.11];
const APARTMENT_OBSTACLES: readonly FloorRect[] = [
  [-1.32, 1.32, -2.6, -1.35], // kitchen table with two chairs under the window
  [1.38, 2.7, -2.6, -0.55], // sofa
  [-2.7, -1.56, -2.6, -0.8], // wardrobe at the west wall
  [-2.65, -0.85, 1.56, 2.7], // wardrobe at the south wall
  [0.85, 2.55, 1.66, 2.7], // sideboard
];

export function isInsideElevator(sectionType: MovementSectionType, z: number): boolean {
  return sectionType === "Corridor" && z <= -17.2;
}

/** The caller checks that the corridor has a street exit; it is on the +Z end. */
export function isAtStreetExit(z: number): boolean {
  return z >= 14.6;
}

function contains(rect: FloorRect, x: number, z: number): boolean {
  return x >= rect[0] && x <= rect[1] && z >= rect[2] && z <= rect[3];
}

function depthInside(door: MovementDoor, x: number, z: number): number {
  return (x - door.x) * door.normalX + (z - door.z) * door.normalZ;
}

function isWithinDoorway(door: MovementDoor, x: number, z: number): boolean {
  return Math.abs((z - door.z) * door.normalX - (x - door.x) * door.normalZ) <= DOORWAY_HALF_WIDTH;
}

function isWalkable(world: MovementWorld, x: number, z: number): boolean {
  for (const door of world.doors) {
    const depth = depthInside(door, x, z);
    if (door.state !== "Closed" && depth >= 0 && depth <= DOORWAY_DEPTH && isWithinDoorway(door, x, z)) {
      return true;
    }
  }
  return world.sectionType === "Corridor"
    ? contains(CORRIDOR_AREA, x, z) || contains(ELEVATOR_CABIN, x, z)
      || (!world.isElevatorClosed && contains(ELEVATOR_OPENING, x, z))
    : contains(APARTMENT_AREA, x, z) && !APARTMENT_OBSTACLES.some((obstacle) => contains(obstacle, x, z));
}

function crossesDoor(world: MovementWorld, fromX: number, fromZ: number, toX: number, toZ: number): boolean {
  return world.doors.some((door) => (door.state === "Open" || door.state === "Blocked")
    && depthInside(door, fromX, fromZ) >= 0
    && depthInside(door, toX, toZ) < 0
    && isWithinDoorway(door, toX, toZ));
}

/** Advances one fixed step. At a crossed door the player waits in place for the server teleport. */
export function stepMovement(
  world: MovementWorld,
  state: MovementState,
  yaw: number,
  intent: MovementIntent,
): MovementState {
  const magnitude = Math.hypot(intent.forward, intent.strafe);
  const isMoving = magnitude > 0.001;
  const exhausted = state.stamina <= 0 || (state.sprintExhausted && state.stamina < RUN_RESUME_THRESHOLD);
  const sprinting = intent.sprint && isMoving && !exhausted;
  const stamina = sprinting
    ? Math.max(0, state.stamina - STAMINA_DRAIN_PER_SECOND * STEP_SECONDS)
    : Math.min(MAX_STAMINA, state.stamina + STAMINA_RECOVERY_PER_SECOND * STEP_SECONDS);

  let { x, z } = state;
  if (isMoving) {
    const scale = ((sprinting ? RUN_SPEED : WALK_SPEED) * STEP_SECONDS) / Math.max(1, magnitude);
    const sinYaw = Math.sin(yaw);
    const cosYaw = Math.cos(yaw);
    const totalX = (-sinYaw * intent.forward + cosYaw * intent.strafe) * scale;
    const totalZ = (-cosYaw * intent.forward - sinYaw * intent.strafe) * scale;
    const substeps = Math.max(1, Math.ceil(Math.hypot(totalX, totalZ) / MAX_SUBSTEP_DISTANCE - SUBSTEP_EPSILON));
    const deltaX = totalX / substeps;
    const deltaZ = totalZ / substeps;

    walking: for (let index = 0; index < substeps; index += 1) {
      for (const [nextX, nextZ] of [[x + deltaX, z + deltaZ], [x + deltaX, z], [x, z + deltaZ]] as const) {
        if (crossesDoor(world, x, z, nextX, nextZ)) {
          break walking;
        }
        if (isWalkable(world, nextX, nextZ)) {
          x = nextX;
          z = nextZ;
          break;
        }
      }
    }
  }

  return { x, z, stamina, sprintExhausted: exhausted || stamina <= 0 };
}
