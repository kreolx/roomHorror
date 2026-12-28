import type {
  CatchChoice,
  DoorState,
  ElevatorDirection,
  ElevatorState,
  EntityState,
  GrenadeState,
  MatchState,
  PlayerRole,
  PlayerStatus,
  QuaternionPayload,
  SectionType,
  SoundKind,
  SupplyType,
  Vector3Payload,
  WorldPosition,
} from "../world/types";

export const PROTOCOL_VERSION = 1 as const;

export const ClientCommand = {
  Move: "input.move",
  DoorInteract: "door.interact",
  DoorHold: "door.hold",
  ElevatorRequest: "elevator.request",
  CrateOpen: "crate.open",
  ItemPickup: "item.pickup",
  ItemUse: "item.use",
  StunStrike: "stun.strike",
  GrenadeUse: "grenade.use",
  TraderBuy: "trader.buy",
  FlashlightSetEnabled: "flashlight.setEnabled",
  CatchChoice: "catch.choice",
  ExitUse: "exit.use",
  PlayerReady: "player.ready",
  SectionReady: "section.ready",
  Ping: "ping",
} as const;

export type ClientCommandType = (typeof ClientCommand)[keyof typeof ClientCommand];

export const ServerEvent = {
  SessionState: "session.state",
  WorldSectionPrepare: "world.sectionPrepare",
  WorldTeleport: "world.teleport",
  EntitySnapshot: "entity.snapshot",
  PlayerState: "player.state",
  WorldSound: "world.sound",
  ItemState: "item.state",
  CrateState: "crate.state",
  CrateResult: "crate.result",
  GrenadeState: "grenade.state",
  TraderState: "trader.state",
  DoorState: "door.state",
  ElevatorState: "elevator.state",
  InventoryChanged: "inventory.changed",
  PlayerCaught: "player.caught",
  PlayerRoleChanged: "player.roleChanged",
  PlayerEscaped: "player.escaped",
  MatchFinished: "match.finished",
  RewardGranted: "reward.granted",
  CommandRejected: "error.commandRejected",
  Pong: "pong",
} as const;

export type ServerEventType = (typeof ServerEvent)[keyof typeof ServerEvent];

export interface InputMovePayload {
  forward: number;
  strafe: number;
  look: { x: number; y: number };
  sprint: boolean;
  tick: number;
}

export interface DoorInteractPayload {
  endpointId: string;
  action: "open" | "close";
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

export type PingPayload = Record<string, never>;

export interface ClientCommandPayloadMap {
  "input.move": InputMovePayload;
  "door.interact": DoorInteractPayload;
  "door.hold": DoorHoldPayload;
  "elevator.request": ElevatorRequestPayload;
  "crate.open": CrateOpenPayload;
  "item.pickup": ItemPickupPayload;
  "item.use": ItemUsePayload;
  "stun.strike": Record<string, never>;
  "grenade.use": GrenadeUsePayload;
  "trader.buy": TraderBuyPayload;
  "flashlight.setEnabled": FlashlightSetEnabledPayload;
  "catch.choice": CatchChoicePayload;
  "exit.use": Record<string, never>;
  "player.ready": PlayerReadyPayload;
  "section.ready": SectionReadyPayload;
  "ping": PingPayload;
}

export interface SessionStatePayload {
  playerId: string;
  state: MatchState;
}

export interface DoorEndpointInfo {
  endpointId: string;
  localPosition: Vector3Payload;
  localRotation: QuaternionPayload;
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
  teleportRevision: number;
}

export interface EntitySnapshot {
  entityId: string;
  role: PlayerRole;
  state: EntityState;
  flashlightOn: boolean;
  position: WorldPosition;
  revision: number;
}

export interface EntitySnapshotPayload {
  entities: EntitySnapshot[];
}

/** The recipient's own state after every input up to lastInputTick. */
export interface PlayerStatePayload {
  playerId: string;
  lastInputTick: number;
  position: WorldPosition;
  teleportRevision: number;
  stamina: number;
  sprintExhausted: boolean;
  status: PlayerStatus;
  flashlightOn: boolean;
  /** From 0 to 100. */
  flashlightCharge: number;
  /** Above zero while light or a stun baton keeps a monster motionless. */
  blindedSeconds: number;
  /** Above zero while a monster scared by a flashbang cannot catch. */
  frightenedSeconds: number;
  /** Above zero while a flashbang blinds and deafens the player. */
  flashedSeconds: number;
  /** Strikes left in the stun baton. */
  stunCharges: number;
  humansRemaining: number;
}

export interface ItemStatePayload {
  itemId: string;
  itemType: string;
  sectionId: string;
  localPosition: Vector3Payload;
  /** False when the item has been taken. */
  available: boolean;
}

export interface CrateStatePayload {
  crateId: string;
  sectionId: string;
  localPosition: Vector3Payload;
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
  origin: Vector3Payload;
  localPosition: Vector3Payload;
  state: GrenadeState;
}

export interface TraderStatePayload {
  sectionId: string;
  localPosition: Vector3Payload;
  offers: { itemType: SupplyType; price: number }[];
  /** Null for a player without a wallet. */
  coins: number | null;
}

export interface WorldSoundPayload {
  sound: SoundKind;
  sectionId: string;
  localPosition: Vector3Payload;
}

export interface DoorStatePayload {
  endpointId: string;
  state: DoorState;
  revision: number;
  linkId: string | null;
}

export interface ElevatorStatePayload {
  elevatorId: string;
  floor: number;
  /** Moving means closed doors at this stop, Idle means open ones. */
  state: ElevatorState;
  /** Where the current ride goes. */
  direction: ElevatorDirection | null;
}

export interface InventoryItem {
  itemId: string;
  itemType: string;
  quantity: number;
}

export interface InventoryChangedPayload {
  playerId: string;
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

export interface CommandRejectedPayload {
  commandId: string;
  code: string;
  message: string;
}

export type PongPayload = Record<string, never>;

export interface ServerEventPayloadMap {
  "session.state": SessionStatePayload;
  "world.sectionPrepare": WorldSectionPreparePayload;
  "world.teleport": WorldTeleportPayload;
  "entity.snapshot": EntitySnapshotPayload;
  "player.state": PlayerStatePayload;
  "world.sound": WorldSoundPayload;
  "item.state": ItemStatePayload;
  "crate.state": CrateStatePayload;
  "crate.result": CrateResultPayload;
  "grenade.state": GrenadeStatePayload;
  "trader.state": TraderStatePayload;
  "door.state": DoorStatePayload;
  "elevator.state": ElevatorStatePayload;
  "inventory.changed": InventoryChangedPayload;
  "player.caught": PlayerCaughtPayload;
  "player.roleChanged": PlayerRoleChangedPayload;
  "player.escaped": PlayerEscapedPayload;
  "match.finished": MatchFinishedPayload;
  "reward.granted": RewardGrantedPayload;
  "error.commandRejected": CommandRejectedPayload;
  "pong": PongPayload;
}

export interface MessageEnvelope<TType extends string, TPayload> {
  protocolVersion: typeof PROTOCOL_VERSION;
  type: TType;
  commandId?: string;
  clientTick?: number;
  payload: TPayload;
}

export type ClientMessage<TType extends ClientCommandType = ClientCommandType> =
  MessageEnvelope<TType, ClientCommandPayloadMap[TType]>;

export interface ServerMessageEnvelope<TType extends ServerEventType, TPayload>
  extends MessageEnvelope<TType, TPayload> {
  matchId: string;
  serverTick: number;
  sequence: number;
  revision?: number;
}

export type ServerEventMessage<TType extends ServerEventType = ServerEventType> =
  TType extends ServerEventType
    ? ServerMessageEnvelope<TType, ServerEventPayloadMap[TType]>
    : never;

export interface CommandInput<TType extends ClientCommandType = ClientCommandType> {
  type: TType;
  payload: ClientCommandPayloadMap[TType];
  commandId?: string;
  clientTick?: number;
}

export function createCommandId(): string {
  if (typeof globalThis.crypto.randomUUID === "function") {
    return globalThis.crypto.randomUUID();
  }

  // randomUUID needs a secure context, which http://<LAN address> is not. The server accepts only real UUIDs.
  const bytes = globalThis.crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = ((bytes[6] ?? 0) & 0x0f) | 0x40;
  bytes[8] = ((bytes[8] ?? 0) & 0x3f) | 0x80;
  const hex = Array.from(bytes, (value) => value.toString(16).padStart(2, "0")).join("");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

export function createCommandEnvelope<TType extends ClientCommandType>(
  command: CommandInput<TType>,
): ClientMessage<TType> {
  const envelope: MessageEnvelope<TType, ClientCommandPayloadMap[TType]> = {
    protocolVersion: PROTOCOL_VERSION,
    type: command.type,
    commandId: command.commandId ?? createCommandId(),
    payload: command.payload,
  };

  if (command.clientTick !== undefined) {
    envelope.clientTick = command.clientTick;
  }

  return envelope;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

const serverEventTypes: ReadonlySet<string> = new Set(Object.values(ServerEvent));

export function parseServerEnvelope(text: string): ServerEventMessage {
  const parsed: unknown = JSON.parse(text);
  if (!isRecord(parsed)) {
    throw new Error("Server message must be a JSON object.");
  }

  if (parsed.protocolVersion !== PROTOCOL_VERSION) {
    throw new Error(`Unsupported protocol version: ${String(parsed.protocolVersion)}.`);
  }

  if (typeof parsed.type !== "string" || !serverEventTypes.has(parsed.type)) {
    throw new Error(`Unknown server event type: ${String(parsed.type)}.`);
  }

  if (
    typeof parsed.matchId !== "string"
    || typeof parsed.serverTick !== "number"
    || !Number.isInteger(parsed.serverTick)
    || typeof parsed.sequence !== "number"
    || !Number.isInteger(parsed.sequence)
  ) {
    throw new Error("Server envelope is missing valid match/tick metadata.");
  }

  if ("revision" in parsed && typeof parsed.revision !== "number") {
    throw new Error("Server event revision must be a number.");
  }

  if (!isRecord(parsed.payload)) {
    throw new Error("Server event payload must be a JSON object.");
  }

  return parsed as unknown as ServerEventMessage;
}
