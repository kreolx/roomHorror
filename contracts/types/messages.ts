/**
 * Room Horror protocol v1 reference types.
 *
 * This module is intentionally hand-written. JSON Schemas under ../schemas are
 * the validation contracts; the TypeScript client may mirror or generate from
 * them, but the wire names and payload shapes must remain identical.
 */

export const PROTOCOL_VERSION = 1 as const;
export type ProtocolVersion = typeof PROTOCOL_VERSION;

export const CommandType = {
  InputMove: "input.move",
  DoorInteract: "door.interact",
  DoorHold: "door.hold",
  ElevatorRequest: "elevator.request",
  CrateOpen: "crate.open",
  ItemPickup: "item.pickup",
  ItemUse: "item.use",
  FlashlightSetEnabled: "flashlight.setEnabled",
  CatchChoice: "catch.choice",
  ExitUse: "exit.use",
  PlayerReady: "player.ready",
  SectionReady: "section.ready",
  Ping: "ping",
} as const;

export type CommandType = (typeof CommandType)[keyof typeof CommandType];

export const EventType = {
  SessionState: "session.state",
  WorldSectionPrepare: "world.sectionPrepare",
  WorldTeleport: "world.teleport",
  EntitySnapshot: "entity.snapshot",
  PlayerState: "player.state",
  WorldSound: "world.sound",
  ItemState: "item.state",
  CrateState: "crate.state",
  CrateResult: "crate.result",
  DoorState: "door.state",
  ElevatorState: "elevator.state",
  InventoryChanged: "inventory.changed",
  PlayerCaught: "player.caught",
  PlayerRoleChanged: "player.roleChanged",
  PlayerEscaped: "player.escaped",
  MatchFinished: "match.finished",
  RewardGranted: "reward.granted",
  ErrorCommandRejected: "error.commandRejected",
  Pong: "pong",
} as const;

export type EventType = (typeof EventType)[keyof typeof EventType];
export type MessageType = CommandType | EventType;

// Shared definitions from schemas/common.json.
export interface Vector3 {
  x: number;
  y: number;
  z: number;
}

export interface Quaternion {
  x: number;
  y: number;
  z: number;
  w: number;
}

export interface WorldPosition {
  sectionId: string;
  localPosition: Vector3;
  localRotation: Quaternion;
}

export type DoorState = "Closed" | "Opening" | "Open" | "Closing" | "Blocked";
export type LinkKind = "Fixed" | "AnomalousEntry" | "CorridorLoop" | "Unresolved";
export type SectionType = "Apartment" | "Corridor";

// Additional payload enums.
export type ElevatorState = "Idle" | "Moving";
export type MatchState = "Waiting" | "Loading" | "Running" | "Finished";
export type PlayerRole = "Human" | "Monster";
export type PlayerStatus = "Active" | "Caught" | "Escaped" | "Left";
export type EntityState = "Normal" | "Chasing" | "Blinded";
export type SoundKind = "DoorKnock" | "FuseBurned" | "DoorsSlam" | "StunHit" | "StunMiss" | "PurchaseMade";
export type GrenadeState = "Thrown" | "Arming" | "Armed" | "Exploded";
export type SupplyType = "Battery" | "Water" | "Grenade";
export type CatchChoice = "BecomeMonster" | "ReturnToLobby";
export type DoorInteractAction = "open" | "close";
export type ElevatorDirection = "up" | "down";

export interface Vector2 {
  x: number;
  y: number;
}

export type EmptyPayload = Record<string, never>;

// Client -> Server payloads.
export interface InputMovePayload {
  forward: number;
  strafe: number;
  look: Vector2;
  sprint: boolean;
  /** Integer input tick on the wire. */
  tick: number;
}

export interface DoorInteractPayload {
  endpointId: string;
  action: DoorInteractAction;
}

export interface DoorHoldPayload {
  endpointId: string;
  hold: boolean;
}

export interface ElevatorRequestPayload {
  direction: ElevatorDirection;
}

export interface CrateOpenPayload {
  crateId: string;
}

export interface ItemPickupPayload {
  itemId: string;
}

export interface ItemUsePayload {
  itemId: string;
}

export interface GrenadeUsePayload {
  mode: "throw" | "trap";
}

export interface TraderBuyPayload {
  itemType: SupplyType;
}

export interface FlashlightSetEnabledPayload {
  enabled: boolean;
}

export interface CatchChoicePayload {
  choice: CatchChoice;
}

export interface PlayerReadyPayload {
  ready: boolean;
}

export interface SectionReadyPayload {
  sectionId: string;
}

export type PingPayload = EmptyPayload;

// Server -> Client payloads and helper records.
export interface SessionStatePayload {
  playerId: string;
  state: MatchState;
}

export interface DoorEndpointInfo {
  endpointId: string;
  localPosition: Vector3;
  localRotation: Quaternion;
}

export interface WorldSectionPreparePayload {
  sectionId: string;
  sectionType: SectionType;
  templateId: string;
  doorEndpoints: DoorEndpointInfo[];
}

export interface WorldTeleportPayload {
  playerId: string;
  position: WorldPosition;
  /** Integer, monotonic per player. */
  teleportRevision: number;
}

export interface EntitySnapshot {
  entityId: string;
  role: PlayerRole;
  state: EntityState;
  flashlightOn: boolean;
  position: WorldPosition;
  /** Integer, monotonic per entity. */
  revision: number;
}

export interface EntitySnapshotPayload {
  entities: EntitySnapshot[];
}

export interface PlayerStatePayload {
  playerId: string;
  /** Integer; every input up to this tick is already part of the state. */
  lastInputTick: number;
  position: WorldPosition;
  /** Integer; ignore the event unless it equals the last applied teleport revision. */
  teleportRevision: number;
  stamina: number;
  sprintExhausted: boolean;
  status: PlayerStatus;
  flashlightOn: boolean;
  /** From 0 to 100; at 0 the flashlight switches itself off. */
  flashlightCharge: number;
  /** Above zero while light or a baton keeps a player who is a monster motionless. */
  blindedSeconds: number;
  /** Above zero while such a player is scared by a flashbang and cannot catch. */
  frightenedSeconds: number;
  /** Above zero while a flashbang blinds and deafens the player. */
  flashedSeconds: number;
  /** Integer; strikes left in the stun baton. */
  stunCharges: number;
  /** Integer; humans who are still playing or choosing after a catch. */
  humansRemaining: number;
}

export interface ItemStatePayload {
  itemId: string;
  itemType: string;
  sectionId: string;
  localPosition: Vector3;
  /** False when the item has been taken. */
  available: boolean;
}

export interface CrateStatePayload {
  crateId: string;
  sectionId: string;
  localPosition: Vector3;
  /** True when the box has been searched. */
  opened: boolean;
}

/** What the recipient has found; null means that the box was empty. */
export interface CrateResultPayload {
  crateId: string;
  itemType: string | null;
}

export interface GrenadeStatePayload {
  grenadeId: string;
  sectionId: string;
  /** Where it left the hand. */
  origin: Vector3;
  localPosition: Vector3;
  state: GrenadeState;
}

export interface TraderStatePayload {
  sectionId: string;
  localPosition: Vector3;
  offers: { itemType: SupplyType; price: number }[];
  /** Null for a player without a wallet. */
  coins: number | null;
}

export interface WorldSoundPayload {
  sound: SoundKind;
  sectionId: string;
  localPosition: Vector3;
}

export interface DoorStatePayload {
  endpointId: string;
  state: DoorState;
  /** Integer, monotonic per door endpoint. */
  revision: number;
  linkId: string | null;
}

export interface ElevatorStatePayload {
  elevatorId: string;
  /** Integer floor number on the wire. */
  floor: number;
  state: ElevatorState;
}

export interface InventoryItem {
  itemId: string;
  itemType: string;
  /** Integer quantity on the wire. */
  quantity: number;
}

export interface InventoryChangedPayload {
  playerId: string;
  /** Integer, monotonic per player inventory. */
  revision: number;
  items: InventoryItem[];
}

export interface PlayerCaughtPayload {
  playerId: string;
  caughtById: string | null;
}

export interface PlayerRoleChangedPayload {
  playerId: string;
  role: PlayerRole;
}

export interface PlayerEscapedPayload {
  playerId: string;
}

export interface MatchFinishedPayload {
  escapedPlayerIds: string[];
}

/** Coins the recipient has just earned. */
export interface RewardGrantedPayload {
  reason: string;
  coins: number;
}

export interface ErrorCommandRejectedPayload {
  commandId: string;
  code: string;
  message: string;
}

export type PongPayload = EmptyPayload;

export interface CommandPayloadMap {
  "input.move": InputMovePayload;
  "door.interact": DoorInteractPayload;
  "door.hold": DoorHoldPayload;
  "elevator.request": ElevatorRequestPayload;
  "crate.open": CrateOpenPayload;
  "item.pickup": ItemPickupPayload;
  "item.use": ItemUsePayload;
  "stun.strike": EmptyPayload;
  "grenade.use": GrenadeUsePayload;
  "trader.buy": TraderBuyPayload;
  "flashlight.setEnabled": FlashlightSetEnabledPayload;
  "catch.choice": CatchChoicePayload;
  "exit.use": EmptyPayload;
  "player.ready": PlayerReadyPayload;
  "section.ready": SectionReadyPayload;
  "ping": PingPayload;
}

export interface EventPayloadMap {
  "session.state": SessionStatePayload;
  "world.sectionPrepare": WorldSectionPreparePayload;
  "world.teleport": WorldTeleportPayload;
  "entity.snapshot": EntitySnapshotPayload;
  "player.state": PlayerStatePayload;
  "crate.state": CrateStatePayload;
  "crate.result": CrateResultPayload;
  "grenade.state": GrenadeStatePayload;
  "trader.state": TraderStatePayload;
  "world.sound": WorldSoundPayload;
  "item.state": ItemStatePayload;
  "door.state": DoorStatePayload;
  "elevator.state": ElevatorStatePayload;
  "inventory.changed": InventoryChangedPayload;
  "player.caught": PlayerCaughtPayload;
  "player.roleChanged": PlayerRoleChangedPayload;
  "player.escaped": PlayerEscapedPayload;
  "match.finished": MatchFinishedPayload;
  "reward.granted": RewardGrantedPayload;
  "error.commandRejected": ErrorCommandRejectedPayload;
  "pong": PongPayload;
}

/** Generic form corresponding to schemas/envelope.json. */
export interface MessageEnvelope<
  TType extends MessageType = MessageType,
  TPayload = unknown,
> {
  protocolVersion: ProtocolVersion;
  type: TType;
  commandId?: string;
  clientTick?: number;
  matchId?: string;
  serverTick?: number;
  sequence?: number;
  revision?: number;
  payload: TPayload;
}

/** Directional command form: server-only envelope fields are not permitted. */
export type ClientCommandEnvelope<
  TType extends CommandType,
  TPayload,
> = {
  protocolVersion: ProtocolVersion;
  type: TType;
  commandId: string;
  clientTick?: number;
  payload: TPayload;
};

/** Directional event form: commandId/clientTick are not part of normal events. */
export type ServerEventEnvelope<
  TType extends EventType,
  TPayload,
> = {
  protocolVersion: ProtocolVersion;
  type: TType;
  matchId: string;
  serverTick: number;
  sequence: number;
  revision?: number;
  payload: TPayload;
};

export type CommandMessage<TType extends CommandType = CommandType> =
  TType extends CommandType
    ? ClientCommandEnvelope<TType, CommandPayloadMap[TType]>
    : never;

export type EventMessage<TType extends EventType = EventType> =
  TType extends EventType
    ? ServerEventEnvelope<TType, EventPayloadMap[TType]>
    : never;

export type ProtocolMessage = CommandMessage | EventMessage;
