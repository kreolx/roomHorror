import type { Group, PointLight } from "three";

export type DoorState = "Closed" | "Opening" | "Open" | "Closing" | "Blocked";
export type SectionType = "Apartment" | "Corridor";
export type ElevatorState = "Idle" | "Moving";
export type MatchState = "Waiting" | "Loading" | "Running" | "Finished";
export type PlayerRole = "Human" | "Monster";
export type PlayerStatus = "Active" | "Caught" | "Escaped" | "Left";
export type EntityState = "Normal" | "Chasing" | "Blinded";
export type SoundKind = "DoorKnock" | "FuseBurned";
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
  setState(state: DoorState): void;
  update(deltaSeconds: number): void;
}

export interface SectionView {
  readonly group: Group;
  readonly doorEndpoints: DoorEndpointView[];
  readonly lamps: readonly PointLight[];
  /** Releases what belongs to this section only; shared materials stay. */
  dispose(): void;
}
