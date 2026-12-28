# Room Horror realtime protocol

This directory is the shared contract for the TypeScript client and the C# authoritative server. It defines protocol version **1** for gameplay traffic described in `docs/02-technical-design.md`, sections 5 and 7.

The realtime transport is one JSON envelope per WebSocket text message. HTTP authentication, lobby, profile, shop, and realtime-ticket endpoints are outside this document. The client requests actions; the server remains authoritative for movement, interactions, inventory, roles, and match results.

## Schema layout

- `schemas/envelope.json` is the generic envelope.
- `schemas/common.json` contains shared definitions under `$defs`.
- Files under `schemas/commands/` and `schemas/events/` validate **complete messages**, not bare payloads. Each narrows the generic envelope through `allOf` and a constant `type`.
- References are relative to the containing schema. For example, an event resolves `../common.json#/$defs/WorldPosition` from the `schemas/events/` directory.
- `types/messages.ts` is a hand-written TypeScript reference for the same contracts.

The generic envelope permits direction-specific optional fields. A concrete command schema additionally requires `commandId`; a concrete event schema additionally requires `matchId`, `serverTick`, and `sequence`.

All fields shown in payload shapes are required unless marked optional (`?`) or nullable. Fully specified payloads are closed: unknown fields are rejected (`additionalProperties: false` in their schemas). Types without a dedicated JSON Schema file use the closed payload shapes documented below and mirrored in `types/messages.ts`.

In the tables, `integer` is a JSON Schema integer. TypeScript represents both JSON numbers and integers as `number`.

## 1. Message envelope

Generic wire form:

```json
{
  "protocolVersion": 1,
  "type": "<message type>",
  "commandId": "<optional UUID>",
  "clientTick": 0,
  "matchId": "<optional match id>",
  "serverTick": 0,
  "sequence": 0,
  "revision": 0,
  "payload": {}
}
```

The example above shows every allowed envelope field for illustration. Directions and requirements are:

| Field | JSON type | Client -> Server | Server -> Client | Meaning |
|---|---|---|---|---|
| `protocolVersion` | integer | Required; exactly `1` | Required; exactly `1` | Protocol contract version. |
| `type` | string | Required | Required | One command or event type from the tables below. |
| `commandId` | UUID string | **Required for every command** | Normally absent | Idempotency key for one logical client operation. |
| `clientTick` | integer | Optional | Normally absent | Client simulation/input tick for diagnostics and reconciliation. `input.move` also has its own required payload `tick`. |
| `matchId` | string | Not used | **Required** | Match/stream scope for `sequence`. |
| `serverTick` | integer | Not used | **Required** | Authoritative server simulation tick at emission. |
| `sequence` | integer | Not used | **Required** | Monotonic event sequence within the match. |
| `revision` | integer | Not used | Optional | Revision of the changed entity when the event concerns one entity. Not a global revision. |
| `payload` | object | Required | Required | Message-specific data. Use `{}` for an empty payload. |

No other envelope fields are allowed in version 1.

`door.state` deliberately carries the door revision in both places: the optional envelope `revision` and the required payload `revision`. When both are present they must have the same value; payload `revision` is always available for door-ordering logic. `world.teleport` uses its separate, required `teleportRevision` as described below.

## 2. Versioning

`protocolVersion` is exactly **1** for this contract. Version negotiation is not implicit. Until the first public release version 1 is still being edited in place, because the client and the server are always built together.

- A receiver must validate `protocolVersion` before dispatching the payload.
- A different or unsupported version is rejected explicitly; it must not be interpreted as version 1 and must not execute a command.
- For an otherwise parseable client command, the server rejects a mismatch with `error.commandRejected`, preserves the original payload `commandId`, and uses code `PROTOCOL_VERSION_MISMATCH`.
- There is no silent downgrade or best-effort dispatch. A message too malformed to associate with a command is rejected as a protocol error rather than processed.
- A future incompatible change requires a new protocol version and new contracts. Adding fields to a closed version-1 payload is not a backward-compatible loophole.

## 3. Idempotency, ordering, and stale data

### 3.1 Client commands and `commandId`

1. The client generates a new UUID `commandId` for each new logical operation.
2. A retry or reconnect resend uses the **same** `commandId`, `type`, and payload. A genuinely new action uses a new `commandId`.
3. The server deduplicates commands by `commandId` within the owning player/match scope. A duplicate must return the original outcome or a current authoritative state event; it must not apply the gameplay effect twice.
4. Deduplication must survive connection retries for the server-supported reconnect period. It is not a license for the client to invent a new ID when retrying.
5. This applies to one-shot operations such as opening crates, picking up items, catch choices, and door interactions. Repeated `door.hold` values represent the latest hold state, not repeated toggle actions.
6. `input.move` is a stream of input, not a requested final position. Duplicate IDs and stale input ticks are ignored; movement is still validated and simulated by the server.

The server may keep the deduplication result longer than the minimum reconnect window, but clients must not depend on an unspecified retention duration beyond that window.

### 3.1.1 Movement reconciliation

The client predicts movement with the same fixed 50 ms step as the server (`client/src/gameplay/movement.ts` mirrors `server/RoomHorror.Game/Movement`). On `player.state` it drops inputs with `tick <= lastInputTick`, takes the server state, and replays the rest. `world.teleport` is always followed by a `player.state` with the same `teleportRevision`; a `player.state` with another revision is ignored.

### 3.1.2 Who receives an event

`world.teleport`, `player.state` and `session.state` go only to the player they describe. Section, door and elevator events go only to players who are in the section or right behind its opening door. The server sends `world.sectionPrepare` with current door states before every teleport, so a client may unload any section it is not in.

### 3.2 Server `sequence`

- `sequence` is monotonic and strictly increasing for events emitted in one `matchId`; consumers must not compare sequences from different matches.
- Values are not contiguous for one client, because many events are sent to particular players only. WebSocket provides ordered delivery, while `sequence` also lets clients identify duplicates and stream inconsistencies.
- An event without entity revision information is ordered by `sequence`, not by `serverTick` alone.

### 3.3 Per-entity `revision`

- A revision is scoped to one entity and increases monotonically when that entity's authoritative state changes. Door revisions change on both state and link changes.
- Clients keep the last applied revision for each entity and discard duplicate or stale updates (`incomingRevision <= lastAppliedRevision`). Revisions of different entities are never compared.
- For `door.state`, use payload `revision` with `endpointId` as the entity key.
- For `entity.snapshot`, apply the revision check independently to every entry using `entityId`.
- For other single-entity events, use envelope `revision` when present. Events without a revision still use `sequence`.
- `world.teleport` is ordered by `teleportRevision` per `playerId`. Discard an old or duplicate teleport. After accepting a newer teleport, reset local movement prediction and do not allow an older snapshot to move the player back to the previous section.

A reconnect full snapshot establishes a new authoritative baseline. Subsequent revision checks still apply per entity; an old connection's delayed messages must not overwrite that baseline.

## 4. Shared types and enums

### 4.1 Shared object types

```text
Vector3 = { x: number, y: number, z: number }

Quaternion = { x: number, y: number, z: number, w: number }

WorldPosition = {
  sectionId: string,
  localPosition: Vector3,
  localRotation: Quaternion
}
```

Every section has its own local coordinate space. A world position therefore includes `sectionId`; equal local coordinates in different sections do not represent the same place. `localPosition` and `localRotation` are relative to that section. Quaternion component order is exactly `x`, `y`, `z`, `w`.

These definitions live in `schemas/common.json` and are referenced by the message schemas.

### 4.2 `DoorState`

| Value | Meaning |
|---|---|
| `Closed` | Fully closed. Closing an anomalous entry can commit its unlink operation once. |
| `Opening` | Server-approved opening transition is in progress. |
| `Open` | Fully open; an existing open door link is traversable in both directions. |
| `Closing` | Closing transition is in progress. |
| `Blocked` | Closing is prevented by a character in the doorway or an active hold. |

The client animates the server state; it does not decide transitions locally.

### 4.3 `LinkKind`

| Value | Meaning |
|---|---|
| `Fixed` | Stable door link. |
| `AnomalousEntry` | Corridor/apartment entry that can be reassigned after closing. |
| `CorridorLoop` | Stable link between two ends of one corridor. |
| `Unresolved` | Destination is not revealed yet and will be resolved by generation. |

A physical `DoorEndpoint` and a `DoorLink` are different entities. `door.state.linkId` is `null` when the endpoint currently has no link.

### 4.4 `SectionType`

| Value | Meaning |
|---|---|
| `Apartment` | Apartment section with apartment door slots. |
| `Corridor` | Corridor section with side slots and elevator/exit capabilities. |

### 4.5 Additional payload enums

These are used by payload schemas or the reference payload table:

- `ElevatorState = "Idle" | "Moving"`.
- `MatchState = "Waiting" | "Loading" | "Running" | "Finished"`.
- `PlayerRole = "Human" | "Monster"`.
- `PlayerStatus = "Active" | "Caught" | "Escaped" | "Left"`.
- `EntityState = "Normal" | "Chasing" | "Blinded"`.
- `SoundKind = "DoorKnock" | "FuseBurned" | "DoorsSlam" | "StunHit" | "StunMiss" | "PurchaseMade"`.
- `GrenadeState = "Thrown" | "Arming" | "Armed" | "Exploded"`.
- `CatchChoice = "BecomeMonster" | "ReturnToLobby"`.

## 5. Client -> Server commands

Every command uses `protocolVersion: 1`, its exact `type`, a unique `commandId`, and `payload`. `clientTick` is optional. All listed payload fields are required.

| `type` | Payload shape | Dedicated schema | Purpose |
|---|---|---|---|
| `input.move` | `{ forward: number, strafe: number, look: { x: number, y: number }, sprint: boolean, tick: integer }` | `commands/input.move.json` | Send input, never final coordinates. One command covers exactly one 50 ms movement step; `look` is summed over the step. `tick` orders input. |
| `door.interact` | `{ endpointId: string, action: "open" \| "close" }` | `commands/door.interact.json` | Request a server door transition. |
| `door.hold` | `{ endpointId: string, hold: boolean }` | `commands/door.hold.json` | Stream current hold state; this is not a toggle. |
| `elevator.request` | `{ direction: "up" \| "down" }` | `commands/elevator.request.json` | Request a ride of one floor. With humans inside, someone in the cabin must carry a fuse; otherwise the code is `FUSE_REQUIRED`. During a ride the code is `ELEVATOR_BUSY`. |
| `crate.open` | `{ crateId: string }` | — | Search a box within reach. It can be done once; with no room for the find the code is `INVENTORY_FULL` and the box stays closed. |
| `item.pickup` | `{ itemId: string }` | — | Request pickup of a world item. |
| `item.use` | `{ itemId: string }` | — | Use an owned item: `Battery` charges the flashlight, `Baton` loads a battery into the stun baton instead, `Water` restores stamina. The code is `ITEM_NOT_NEEDED` when it would have no effect. |
| `stun.strike` | `{}` | — | Strike the nearest monster in front of the player with the stun baton. A hit uses one charge, a miss is free; an empty baton answers `BATON_EMPTY`. |
| `grenade.use` | `{ mode: "throw" \| "trap" }` | — | Throw a flashbang along the view or set it on the floor as a trap. |
| `trader.buy` | `{ itemType: "Battery" \| "Water" \| "Grenade" }` | — | Buy from the trader within reach. Codes: `TRADER_OUT_OF_RANGE`, `NO_WALLET`, `INVENTORY_FULL`, `PURCHASE_REFUSED`. |
| `flashlight.setEnabled` | `{ enabled: boolean }` | — | Request flashlight on/off state. An empty flashlight answers `FLASHLIGHT_EMPTY`. |
| `catch.choice` | `{ choice: CatchChoice }` | — | Resolve `CaughtChoice` once: become a monster or return to lobby. |
| `exit.use` | `{}` | — | Leave the building through the street exit of floor one. |
| `player.ready` | `{ ready: boolean }` | `commands/player.ready.json` | Publish lobby readiness. |
| `section.ready` | `{ sectionId: string }` | `commands/section.ready.json` | Acknowledge that the prepared section is loaded and ready. |
| `ping` | `{}` | — | Transport/application liveness check. |

A dash in the schema column means this increment intentionally has no separate schema file; the payload shape here and in `types/messages.ts` is still the version-1 reference contract.

## 6. Server -> Client events

Every event uses `protocolVersion: 1`, its exact `type`, `matchId`, `serverTick`, `sequence`, and `payload`. Envelope `revision` is included when there is a single changed entity revision to publish.

| `type` | Payload shape | Dedicated schema | Purpose |
|---|---|---|---|
| `session.state` | `{ playerId: string, state: MatchState }` | `events/session.state.json` | Publish the receiving player's identity and current match state. |
| `world.sectionPrepare` | `{ sectionId: string, sectionType: SectionType, templateId: string, doorEndpoints: DoorEndpointInfo[] }` | `events/world.sectionPrepare.json` | Tell the client to instantiate/prepare a section before use. |
| `world.teleport` | `{ playerId: string, position: WorldPosition, teleportRevision: integer }` | `events/world.teleport.json` | Apply an authoritative section/local-transform transition. |
| `entity.snapshot` | `{ entities: EntitySnapshot[] }` | `events/entity.snapshot.json` | Supply transforms and revisions of the **other** players and AI monsters in the recipient's section and in sections behind doors that are not closed. An entity missing from the list is not visible. |
| `player.state` | `{ playerId: string, lastInputTick: integer, position: WorldPosition, teleportRevision: integer, stamina: number, sprintExhausted: boolean, status: PlayerStatus, flashlightOn: boolean, flashlightCharge: number, blindedSeconds: number, frightenedSeconds: number, flashedSeconds: number, stunCharges: integer, humansRemaining: integer }` | `events/player.state.json` | Acknowledge the recipient's own inputs up to `lastInputTick` with the state they produced. |
| `door.state` | `{ endpointId: string, state: DoorState, revision: integer, linkId: string \| null }` | `events/door.state.json` | Publish door animation state and current link atomically. |
| `elevator.state` | `{ elevatorId: string, floor: integer, state: ElevatorState, direction: "up" \| "down" \| null }` | `events/elevator.state.json` | Publish the state of one stop. `Moving` means closed doors there for the whole ride (4.4 s), `Idle` means open ones; `direction` is set only while moving. Occupants are teleported in the middle of the ride. |
| `world.sound` | `{ sound: SoundKind, sectionId: string, localPosition: Vector3 }` | `events/world.sound.json` | A sound without a visible source in the recipient's section, such as a monster knocking from behind a closed door. |
| `item.state` | `{ itemId: string, itemType: string, sectionId: string, localPosition: Vector3, available: boolean }` | `events/item.state.json` | An item lying in a section; `available: false` means that it has been taken. The only item type so far is `Fuse`. |
| `crate.state` | `{ crateId: string, sectionId: string, localPosition: Vector3, opened: boolean }` | — | A box standing in a section; `opened: true` means that it has been searched. Its content is never sent before that. |
| `crate.result` | `{ crateId: string, itemType: string \| null }` | — | What the recipient has found in a box; `null` when it was empty. |
| `grenade.state` | `{ grenadeId: string, sectionId: string, origin: Vector3, localPosition: Vector3, state: GrenadeState }` | — | A flashbang; it is thrown from `origin` and lies at `localPosition`. `Exploded` removes it and goes to every player of the match. |
| `trader.state` | `{ sectionId: string, localPosition: Vector3, offers: { itemType: string, price: integer }[], coins: integer \| null }` | — | The trader of a corridor and the wallet of the recipient, after every purchase and together with the section. |
| `inventory.changed` | `{ playerId: string, revision: integer, items: InventoryItem[] }` | — | Replace the published inventory view at a new player-inventory revision. |
| `player.caught` | `{ playerId: string, caughtById: string \| null }` | — | Enter `CaughtChoice`; `caughtById` is null if no attacker ID is available. |
| `player.roleChanged` | `{ playerId: string, role: PlayerRole }` | — | Publish an authoritative human/monster role. |
| `player.escaped` | `{ playerId: string }` | — | Confirm a player's successful escape. |
| `match.finished` | `{ escapedPlayerIds: string[] }` | — | Finish the match and identify all escaped players. |
| `reward.granted` | `{ reason: string, coins: integer }` | — | Coins the recipient has just earned; they are already in the wallet. |
| `error.commandRejected` | `{ commandId: string, code: string, message: string }` | `events/error.commandRejected.json` | Explicitly reject a command; `code` is machine-readable and `message` is diagnostic. |
| `pong` | `{}` | — | Answer `ping`. |

Helper payload types:

```text
DoorEndpointInfo = {
  endpointId: string,
  localPosition: Vector3,
  localRotation: Quaternion
}

EntitySnapshot = {
  entityId: string,
  role: PlayerRole,
  state: EntityState,
  flashlightOn: boolean,
  position: WorldPosition,
  revision: integer
}

InventoryItem = {
  itemId: string,
  itemType: string,
  quantity: integer
}
```

`EntitySnapshot[]` may contain multiple entities, so each entry owns its revision. `InventoryItem.itemType` remains a string so content definitions can add item kinds without changing the envelope. The server must still validate quantities and ownership; the client never treats an inventory command as proof of a change.

## 7. Complete JSON examples

### 7.1 Command: `door.interact`

```json
{
  "protocolVersion": 1,
  "type": "door.interact",
  "commandId": "0f8fad5b-d9cb-469f-a165-70867728950c",
  "clientTick": 1842,
  "payload": {
    "endpointId": "door-corridor-07",
    "action": "open"
  }
}
```

A retry of this exact operation reuses `0f8fad5b-d9cb-469f-a165-70867728950c`.

### 7.2 Event: `door.state`

```json
{
  "protocolVersion": 1,
  "type": "door.state",
  "matchId": "match-01J5M3N8E4",
  "serverTick": 2201,
  "sequence": 913,
  "revision": 17,
  "payload": {
    "endpointId": "door-corridor-07",
    "state": "Opening",
    "revision": 17,
    "linkId": "link-corridor-07-apartment-12"
  }
}
```

The client keys this update by `door-corridor-07`, discards it if it has already applied door revision 17 or newer, and otherwise animates `Opening` using the supplied authoritative link.
