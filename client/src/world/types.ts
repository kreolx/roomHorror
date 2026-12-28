import type { Group, Material, PointLight } from "three";
import type { ElevatorDoors } from "./ElevatorDoors";

export type DoorState = "Closed" | "Opening" | "Open" | "Closing" | "Blocked";
export type SectionType = "Apartment" | "Corridor";
export type ElevatorState = "Idle" | "Moving";
export type MatchState = "Waiting" | "Loading" | "Running" | "Finished";
export type PlayerRole = "Human" | "Monster";
export type PlayerStatus = "Active" | "Caught" | "Escaped" | "Left";
export type EntityState = "Normal" | "Chasing" | "Blinded";
export type SoundKind = "DoorKnock" | "FuseBurned" | "DoorsSlam" | "StunHit" | "StunMiss" | "PurchaseMade";
export type GrenadeState = "Thrown" | "Arming" | "Armed" | "Exploded";
export type SupplyType = "Battery" | "Water" | "Grenade";
export type CatchChoice = "BecomeMonster" | "ReturnToLobby";
export type ElevatorDirection = "up" | "down";

export interface Vector3Payload {
  x: number;
  y: number;
  z: number;
}

export interface QuaternionPayload {
  x: number;
  y: number;
  z: number;
  w: number;
}

export interface WorldPosition {
  sectionId: string;
  localPosition: Vector3Payload;
  localRotation: QuaternionPayload;
}

/** Client-side view contract; transforms are expressed in section-local coordinates. */
export interface DoorEndpointView {
  readonly id: string;
  readonly sectionId: string;
  readonly localPosition: Vector3Payload;
  readonly localRotation: QuaternionPayload;
  readonly state: DoorState;
  readonly root: Group;
  /** The latest link; the door on its other side has the same one. */
  readonly linkId: string | null;
  readonly isAjar: boolean;
  readonly isMoving: boolean;
  /** Fills the open doorway with the picture of what is behind it. */
  readonly passage: { material: Material };
  setPassable(isPassable: boolean): void;
  setState(state: DoorState, linkId: string | null): void;
  update(deltaSeconds: number): void;
}

export interface SectionView {
  readonly group: Group;
  readonly doorEndpoints: DoorEndpointView[];
  readonly lamps: readonly PointLight[];
  /** Only corridors have an elevator. */
  readonly elevatorDoors: ElevatorDoors | null;
  /** Releases what belongs to this section only; shared materials stay. */
  dispose(): void;
}
