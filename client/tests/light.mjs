// Defends against the AI monster with the flashlight: it freezes in the light and then runs away.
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
let frozenSnapshots = 0;
const deadline = Date.now() + 40_000;
while (Date.now() < deadline && (frozenSnapshots === 0 || monster() !== undefined)) {
  const seen = monster();
  const { x, z } = seen?.position.localPosition ?? human.state.move;
  const [dx, dz] = [x - human.state.move.x, z - human.state.move.z];
  await human.step(0, { yaw: Math.hypot(dx, dz) > 0.1 ? Math.atan2(-dx, -dz) : undefined });
  if (seen?.state === "Blinded") {
    if (frozenAt !== null) assert.ok(Math.hypot(x - frozenAt.x, z - frozenAt.z) < 0.01, "a frozen monster must not move");
    frozenAt = { x, z };
    frozenSnapshots += 1;
  } else {
    frozenAt = null;
  }
}
assert.ok(frozenSnapshots > 10, "the light must freeze the monster");
assert.equal(monster(), undefined, "the monster must run away");
assert.equal(human.caught, null);
console.log("ok  the monster froze in the light and ran away");
console.log("Light scenario passed.");
process.exit(0);
