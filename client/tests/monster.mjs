// Waits for the AI monster, gets caught, becomes a monster and sees the end of the match.
// Usage: node tests/monster.mjs [serverOrigin]
import assert from "node:assert/strict";
import { Player, api, until } from "./player.mjs";

const room = (await api("/api/rooms", { role: "Human", startFloor: 3 })).body;
const human = await new Player().connect(room);
human.send("player.ready", { ready: true });
await until("the match runs", () => human.state !== null);
await until("something knocks on a door", () => human.sounds.includes("DoorKnock"), 45_000);
await until("a monster comes in", () => human.entities.some((entity) => entity.role === "Monster"), 10_000);
await until("it notices the human", () => human.entities.some((entity) => entity.state === "Chasing"), 40_000);
await until("it catches the human", () => human.caught?.playerId === room.playerId, 40_000);
assert.match(human.caught.caughtById, /^monster:/);
assert.equal(human.finished, null, "the match waits for the choice");
human.send("catch.choice", { choice: "BecomeMonster" });
await until("without humans the monsters win", () => human.finished?.escapedPlayerIds.length === 0);
assert.deepEqual(human.rejections, []);
console.log("Monster scenario passed.");
process.exit(0);
