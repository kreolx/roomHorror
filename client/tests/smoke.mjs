// Two players against a running server: lobby, prediction parity, a held door, separation the elevator and the escape.
// Start the server with --GameBalance:FirstMonsterDelaySeconds=1000 --GameBalance:FuseBaseChance=1.
// Usage: node tests/smoke.mjs [serverOrigin]
import assert from "node:assert/strict";
import { setTimeout as sleep } from "node:timers/promises";
import { Player, api, fetchFuse, origin, until } from "./player.mjs";

// --- lobby
const owner = (await api("/api/rooms", { role: "Human", startFloor: 10 })).body;
const a = await new Player().connect(owner);
await sleep(300);
assert.equal(a.matchState, "Waiting", "creating a room must not start the match");
const joined = await api(`/api/rooms/${owner.roomCode}/join`, { role: "Human" });
assert.equal(joined.status, 200);
const b = await new Player().connect(joined.body);
assert.notEqual((await api("/api/rooms")).status, 200);
const summary = JSON.stringify((await api(`/api/rooms/${owner.roomCode}`)).body);
assert.ok(!summary.includes(new URL(owner.webSocketPath, origin).searchParams.get("token")));
await assert.rejects(new Player().connect({ ...owner, webSocketPath: `/ws?roomCode=${owner.roomCode}&token=${owner.playerId}` }));
console.log("ok  a second player can join; rooms and tokens stay private");
a.send("player.ready", { ready: true });
b.send("player.ready", { ready: true });
await until("both players are in the running match", () => a.state && b.state && a.entities.length === 1);

// --- a box is searched once, and everyone nearby sees it open
const box = [...a.crates.values()]
  .filter((crate) => crate.sectionId === a.sectionId)
  .sort((l, r) => Math.abs(l.localPosition.z) - Math.abs(r.localPosition.z))[0];
await a.walkTo(Math.sign(box.localPosition.x) * 0.8, box.localPosition.z);
await sleep(200);
a.send("crate.open", { crateId: box.crateId });
await until("both see the searched box", () => [a, b].every((p) => p.crates.get(box.crateId).opened));
await until("the finder learns what was inside", () => a.crateResults.length === 1);
assert.equal(b.crateResults.length, 0);
assert.equal(a.inventory.length, a.crateResults[0].itemType === null ? 0 : 1);
await a.walkTo(0, box.localPosition.z);

// --- door: A holds it, B walks through while it is blocked
const door = a.world().doors
  .filter((candidate) => candidate.x < 0 && a.doors.get(candidate.id).linkId === null)
  .sort((l, r) => Math.abs(l.z) - Math.abs(r.z))[0];
await a.walkTo(-0.4, door.z + 1.1);
a.send("door.interact", { endpointId: door.id, action: "open" });
await until("both see the door open", () => [a, b].every((p) => p.doors.get(door.id).state === "Open"));
a.send("door.hold", { endpointId: door.id, hold: true });
a.send("door.interact", { endpointId: door.id, action: "close" });
await until("the held door is blocked, not closed", () => b.doors.get(door.id).state === "Blocked");
await b.walkTo(0, door.z);
for (let i = 0; i < 60 && b.sectionId.startsWith("corridor"); i += 1) await b.step(1, { yaw: Math.PI / 2 });
assert.match(b.sectionId, /^apartment:/);
console.log("ok  a player walks through a held door");
await b.walkTo(0, 0);

// --- release: the door closes for both and separates the players
const linkBefore = a.doors.get(door.id).linkId;
a.send("door.hold", { endpointId: door.id, hold: false });
await until("the released door closes and detaches", () => {
  const state = a.doors.get(door.id);
  return state.state === "Closed" && state.linkId === null && linkBefore !== null;
});
await until("separated players no longer see each other", () => a.entities.length === 0 && b.entities.length === 0);

// --- elevator: one fuse, one floor, even when the button is pressed twice
await a.walkTo(0, door.z);
const friend = await new Player().connect((await api(`/api/rooms/${owner.roomCode}/join`, { role: "Human" })).body);
await until("a late player appears on the start floor", () => friend.sectionId === "corridor:10" && friend.matchState === "Running");
const lastCode = () => a.rejections.at(-1)?.code;
for (const floor of [9, 8]) {
  await fetchFuse(a, friend);
  await Promise.all([a, friend].map(async (p, index) => {
    await p.walkTo(0, -16.3, { sprint: true });
    await p.walkTo(0, -18.6 + index * 0.6);
  }));
  await sleep(200);
  a.send("elevator.request", { direction: "down" });
  a.send("elevator.request", { direction: "down" });
  await until(`the elevator arrives at floor ${floor}`, () => a.sectionId === `corridor:${floor}`);
  await until("the fuse has burned out", () => !a.hasFuse && a.sounds.includes("FuseBurned"));
  await until("the elevator is ready again", () => a.elevators.get(`corridor:${floor}:elevator`).state === "Idle");
  assert.equal(lastCode(), "ELEVATOR_BUSY", "the second press during the ride is ignored");
  a.send("elevator.request", { direction: "down" });
  await until("without a fuse it stays", () => lastCode() === "FUSE_REQUIRED");
  assert.equal(a.sectionId, `corridor:${floor}`);
  await friend.walkTo(0, -16);
  await a.walkTo(0, -16.3);
}

// --- reconnect replaces the socket
const again = await new Player().connect(owner);
await until("reconnect restores the section and closes the old socket",
  () => again.sectionId === "corridor:8" && a.closeCode === 4001);

console.log(`Prediction error, metres: A ${a.maxError.toFixed(4)}, B ${b.maxError.toFixed(4)}`);
assert.ok(Math.max(a.maxError, b.maxError) < 0.05, "client prediction must match the server");
const unexpected = [...a.rejections, ...b.rejections].filter((r) => !["FUSE_REQUIRED", "ELEVATOR_BUSY"].includes(r.code));
assert.deepEqual(unexpected, []);
// --- escape
const solo = (await api("/api/rooms", { role: "Human", startFloor: 1 })).body;
const runner = await new Player().connect(solo);
runner.send("player.ready", { ready: true });
await until("a solo match starts on floor 1", () => runner.sectionId === "corridor:1");
assert.equal(runner.sections.get("corridor:1").templateId, "corridor-exit-graybox");
await runner.walkTo(0, 15.5, { sprint: true });
runner.send("exit.use", {});
await until("the human escapes and the match ends", () => runner.finished?.escapedPlayerIds[0] === solo.playerId);

console.log("Smoke test passed.");
process.exit(0);
