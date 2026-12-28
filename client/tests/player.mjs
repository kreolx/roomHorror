// A minimal protocol client with the same movement prediction as the game.
import { randomUUID } from "node:crypto";
import { setTimeout as sleep } from "node:timers/promises";
import { LOOK_SENSITIVITY, STEP_SECONDS, stepMovement } from "../src/gameplay/movement.ts";

export const origin = process.argv[2] ?? "http://localhost:5000";

export async function api(path, body) {
  const response = await fetch(origin + path, {
    method: body === undefined ? "GET" : "POST",
    headers: { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  return { status: response.status, body: await response.json().catch(() => null) };
}

export class Player {
  sections = new Map();
  doors = new Map();
  elevators = new Map();
  rejections = [];
  sounds = [];
  items = new Map();
  crates = new Map();
  crateResults = [];
  rewards = [];
  grenades = new Map();
  trader = null;
  condition = null;
  inventory = [];
  caught = null;
  finished = null;
  entities = [];
  tick = 0;
  pending = [];
  maxError = 0;
  matchState = null;
  state = null;
  teleportRevision = 0;

  get hasFuse() {
    return this.inventory.some((item) => item.itemType === "Fuse");
  }

  async connect(join) {
    this.id = join.playerId;
    this.socket = new WebSocket(origin.replace(/^http/, "ws") + join.webSocketPath);
    this.socket.addEventListener("message", (event) => this.receive(JSON.parse(event.data)));
    this.socket.addEventListener("close", (event) => { this.closeCode = event.code; });
    await new Promise((resolve, reject) => {
      this.socket.addEventListener("open", resolve);
      this.socket.addEventListener("error", () => reject(new Error("WebSocket failed")));
    });
    return this;
  }

  send(type, payload) {
    this.socket.send(JSON.stringify({ protocolVersion: 1, type, commandId: randomUUID(), payload }));
  }

  receive({ type, payload }) {
    if (type === "session.state") this.matchState = payload.state;
    if (type === "world.sectionPrepare") this.sections.set(payload.sectionId, payload);
    if (type === "door.state") this.doors.set(payload.endpointId, payload);
    if (type === "elevator.state") this.elevators.set(payload.elevatorId, payload);
    if (type === "entity.snapshot") this.entities = payload.entities;
    if (type === "error.commandRejected") this.rejections.push(payload);
    if (type === "player.caught") this.caught = payload;
    if (type === "match.finished") this.finished = payload;
    if (type === "item.state") payload.available ? this.items.set(payload.itemId, payload) : this.items.delete(payload.itemId);
    if (type === "reward.granted") this.rewards.push(payload);
    if (type === "crate.state") this.crates.set(payload.crateId, payload);
    if (type === "grenade.state") this.grenades.set(payload.grenadeId, payload);
    if (type === "trader.state") this.trader = payload;
    if (type === "player.state") this.condition = payload;
    if (type === "crate.result") this.crateResults.push(payload);
    if (type === "inventory.changed") this.inventory = payload.items;
    if (type === "world.sound") this.sounds.push(payload.sound);
    if (type === "world.teleport") this.teleportRevision = payload.teleportRevision;
    if (type === "player.state") this.reconcile(payload);
  }

  reconcile(payload) {
    const isTeleport = this.state?.teleportRevision !== payload.teleportRevision;
    const predicted = this.state;
    this.sectionId = payload.position.sectionId;
    this.pending = this.pending.filter((command) => command.tick > payload.lastInputTick);
    const { localPosition, localRotation } = payload.position;
    this.state = {
      teleportRevision: payload.teleportRevision,
      yaw: 2 * Math.atan2(localRotation.y, localRotation.w),
      move: { x: localPosition.x, z: localPosition.z, stamina: payload.stamina, sprintExhausted: payload.sprintExhausted },
    };
    for (const command of this.pending) this.apply(command);
    if (!isTeleport) {
      const error = Math.hypot(this.state.move.x - predicted.move.x, this.state.move.z - predicted.move.z);
      this.maxError = Math.max(this.maxError, error);
    }
  }

  world() {
    const section = this.sections.get(this.sectionId);
    return {
      sectionType: section.sectionType,
      isElevatorClosed: this.elevators.get(`${this.sectionId}:elevator`)?.state === "Moving",
      doors: section.doorEndpoints.map(({ endpointId, localPosition, localRotation: { y, w } }) => ({
        id: endpointId,
        x: localPosition.x,
        z: localPosition.z,
        normalX: 1 - 2 * y * y,
        normalZ: -2 * y * w,
        state: this.doors.get(endpointId).state,
      })),
    };
  }

  apply(command) {
    this.state.yaw -= command.look.x * LOOK_SENSITIVITY;
    this.state.move = stepMovement(this.world(), this.state.move, this.state.yaw, command);
  }

  async step(forward, { strafe = 0, sprint = false, yaw } = {}) {
    let x = 0;
    if (yaw !== undefined) {
      const delta = Math.atan2(Math.sin(yaw - this.state.yaw), Math.cos(yaw - this.state.yaw));
      x = -delta / LOOK_SENSITIVITY;
    }
    const command = { forward, strafe, sprint, look: { x, y: 0 }, tick: ++this.tick };
    this.apply(command);
    this.pending.push(command);
    this.send("input.move", command);
    await sleep(STEP_SECONDS * 1000);
  }

  async walkTo(x, z, { sprint = false } = {}) {
    for (let i = 0; i < 400; i += 1) {
      const dx = x - this.state.move.x;
      const dz = z - this.state.move.z;
      const distance = Math.hypot(dx, dz);
      if (distance < 0.05) return;
      await this.step(Math.min(1, distance / 0.15), { yaw: Math.atan2(-dx, -dz), sprint: sprint && distance > 1 });
    }
    throw new Error(`Could not reach ${x}, ${z}; stopped at ${JSON.stringify(this.state.move)}`);
  }
}

/** Walks through an open or closed door of the current room and returns false when it leads back to a corridor. */
async function goThrough(player, door, inside) {
  const from = player.sectionId;
  await player.walkTo(...inside);
  if (player.doors.get(door.id).state !== "Open") {
    player.send("door.interact", { endpointId: door.id, action: "open" });
    await until("a door to search opens", () => player.doors.get(door.id).state === "Open");
  }
  for (let i = 0; i < 80 && player.sectionId === from; i += 1) await player.step(1, { yaw: Math.atan2(door.normalX, door.normalZ) });
  await sleep(200);
}

/**
 * Opens the nearest unexplored corridor door, takes a fuse from a room behind the first one and comes back. All doors
 * close when the fuse is taken, so a friend has to hold the door to the corridor.
 */
export async function fetchFuse(player, friend) {
  for (let attempt = 0; attempt < 6; attempt += 1) {
    const door = player.world().doors
      .filter((candidate) => candidate.state === "Closed" && player.doors.get(candidate.id).linkId === null)
      .sort((l, r) => Math.abs(l.z - player.state.move.z) - Math.abs(r.z - player.state.move.z))[0];
    const corridorId = player.sectionId;
    await player.walkTo(0, Math.max(door.z, -16.3));
    await player.walkTo(0, door.z);
    player.send("door.interact", { endpointId: door.id, action: "open" });
    await until("a door to search opens", () => player.doors.get(door.id).state === "Open");
    await friend.walkTo(0, Math.max(door.z, -16.3));
    await friend.walkTo(0.4, door.z);
    friend.send("door.hold", { endpointId: door.id, hold: true });
    for (let i = 0; i < 60 && player.sectionId === corridorId; i += 1) await player.step(1, { yaw: door.x < 0 ? Math.PI / 2 : -Math.PI / 2 });
    await sleep(200);
    await player.walkTo(0, 0);
    const firstRoom = player.sectionId;
    const fuseHere = () => [...player.items.values()].find((item) => item.sectionId === player.sectionId);
    if (fuseHere() !== undefined) throw new Error("The first room must not have a fuse.");
    const [, side] = player.world().doors;
    await goThrough(player, side, [0, 1.4]);
    const fuse = fuseHere();
    const back = player.world().doors.find((candidate) => player.doors.get(candidate.id).linkId === player.doors.get(side.id).linkId);
    await player.walkTo(0, 0);
    if (fuse !== undefined) {
      await player.walkTo(fuse.localPosition.x * 0.5, fuse.localPosition.z * 0.5);
      await sleep(200);
      player.send("item.pickup", { itemId: fuse.itemId });
      await until("the fuse is picked up", () => player.hasFuse);
      await until("the doors slam and only the held one stays open", () => player.doors.get(back.id).state === "Closed"
        && friend.sounds.includes("DoorsSlam") && friend.doors.get(door.id).state === "Blocked");
      await player.walkTo(0, 0);
    }
    await goThrough(player, back, [back.x * 0.5, back.z * 0.5]);
    if (player.sectionId !== firstRoom) throw new Error("The way back is lost.");
    await player.walkTo(0, 0);
    await player.walkTo(-1.2, 0);
    for (let i = 0; i < 60 && player.sectionId !== corridorId; i += 1) await player.step(1, { yaw: Math.PI / 2 });
    await sleep(200);
    await player.walkTo(0, door.z);
    friend.send("door.hold", { endpointId: door.id, hold: false });
    if (fuse !== undefined) return;
  }
  throw new Error("No fuse was found.");
}

export async function until(description, condition, timeoutMs = 5000) {
  const deadline = Date.now() + timeoutMs;
  while (!condition()) {
    if (Date.now() > deadline) throw new Error(`Timed out: ${description}`);
    await sleep(20);
  }
  console.log(`ok  ${description}`);
}
