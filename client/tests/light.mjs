// Defends against the AI monster: light holds it for a moment, then the stun baton paralyses it.
// Start the server with --GameBalance:FirstMonsterDelaySeconds=2. Usage: node tests/light.mjs [serverOrigin]
import assert from "node:assert/strict";
import { Player, api, until } from "./player.mjs";

const human = await new Player().connect((await api("/api/rooms", { role: "Human", startFloor: 3 })).body);
human.send("player.ready", { ready: true });
await until("the match runs", () => human.state !== null);
const monster = () => human.entities.find((entity) => entity.role === "Monster" && entity.position.sectionId === human.sectionId);
await until("a monster comes in", () => monster() !== undefined, 50_000);
human.send("flashlight.setEnabled", { enabled: true });

let frozenAt = null;
let frozenByLight = 0;
let strikes = 0;
let stunnedSnapshots = 0;
const deadline = Date.now() + 50_000;
while (Date.now() < deadline && stunnedSnapshots < 60 && human.caught === null) {
  const seen = monster();
  const { x, z } = seen?.position.localPosition ?? human.state.move;
  const [dx, dz] = [x - human.state.move.x, z - human.state.move.z];
  const distance = Math.hypot(dx, dz);
  await human.step(0, { yaw: distance > 0.1 ? Math.atan2(-dx, -dz) : undefined });
  if (seen === undefined) continue;
  if (seen.state === "Blinded") {
    if (frozenAt !== null) assert.ok(Math.hypot(x - frozenAt.x, z - frozenAt.z) < 0.01, "a stopped monster must not move");
    frozenAt = { x, z };
    if (strikes === 0) frozenByLight += 1;
    else stunnedSnapshots += 1;
  } else {
    frozenAt = null;
    if (distance < 1.7 && human.condition.stunCharges > 0) {
      human.send("stun.strike", {});
      await human.step(0);
      await human.step(0);
      strikes = 2 - human.condition.stunCharges;
    }
  }
}
assert.equal(human.caught, null);
assert.ok(frozenByLight > 5, "the light must hold the monster for a moment");
assert.ok(stunnedSnapshots >= 60, "the baton must paralyse the monster for some seconds");
assert.ok(human.sounds.includes("StunHit"));
console.log("ok  the light held the monster for a moment and the baton paralysed it");
console.log("Light scenario passed.");
process.exit(0);
