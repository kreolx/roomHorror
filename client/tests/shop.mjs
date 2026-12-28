// The economy against a running server: profiles, purchases, items in a match, rewards and the leaderboard.
// Start the server with --GameBalance:FirstMonsterDelaySeconds=1000 and a temporary --Storage:ProfilesPath.
// Usage: node tests/shop.mjs [serverOrigin]
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { setTimeout as sleep } from "node:timers/promises";
import { Player, origin, until } from "./player.mjs";

class Browser {
  cookie = "";
  async call(method, path, body) {
    const response = await fetch(origin + path, {
      method,
      headers: { "Content-Type": "application/json", Cookie: this.cookie },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const created = response.headers.get("set-cookie");
    if (created !== null) {
      assert.match(created, /httponly/i);
      this.cookie = created.split(";")[0];
    }
    return { status: response.status, body: await response.json() };
  }
}

const stranger = new Browser();
assert.equal((await stranger.call("POST", "/api/shop/purchases", { operationId: randomUUID(), itemType: "Battery" })).status, 401);
const human = new Browser();
const hunter = new Browser();
const start = (await human.call("POST", "/api/profile")).body;
await hunter.call("POST", "/api/profile");
assert.equal((await human.call("POST", "/api/profile")).body.name, start.name);
const suffix = randomUUID().slice(0, 6);
assert.equal((await human.call("PUT", "/api/profile/name", { name: `Prey ${suffix}` })).body.name, `Prey ${suffix}`);
assert.equal((await human.call("PUT", "/api/profile/name", { name: "<img>" })).status, 409);
await hunter.call("PUT", "/api/profile/name", { name: `Hunter ${suffix}` });
console.log("ok  a browser keeps its profile and name");

const shop = (await human.call("GET", "/api/shop")).body;
const price = (itemType) => shop.items.find((item) => item.itemType === itemType).price;
const purchase = { operationId: randomUUID(), itemType: "Battery" };
await human.call("POST", "/api/shop/purchases", purchase);
await human.call("POST", "/api/shop/purchases", purchase);
const bought = (await human.call("POST", "/api/shop/purchases", { operationId: randomUUID(), itemType: "Water" })).body;
assert.deepEqual([bought.coins, bought.batteries, bought.water], [start.coins - price("Battery") - price("Water"), 1, 1]);
assert.equal((await human.call("POST", "/api/shop/purchases", { operationId: randomUUID(), itemType: "Fuse" })).status, 409);
console.log("ok  a repeated purchase is paid once");

const room = (await human.call("POST", "/api/rooms", { role: "Human", startFloor: 5 })).body;
const prey = await new Player().connect(room);
const monster = await new Player().connect((await hunter.call("POST", `/api/rooms/${room.roomCode}/join`, { role: "Monster" })).body);
const names = (await human.call("GET", `/api/rooms/${room.roomCode}`)).body.players.map((player) => player.name);
assert.deepEqual(names.sort(), [`Hunter ${suffix}`, `Prey ${suffix}`]);
prey.send("player.ready", { ready: true });
monster.send("player.ready", { ready: true });
await until("the purchases are in the bag", () => prey.state && monster.state && prey.inventory.length === 2);
assert.equal((await human.call("POST", "/api/profile")).body.batteries, 0);

let wasScared = false;
// --- the trader on the fifth floor: a flashbang for the coins that are left, set as a trap
const wallet = (await human.call("POST", "/api/profile")).body.coins;
assert.equal(prey.trader.coins, wallet);
await prey.walkTo(0, -15.5, { sprint: true });
await sleep(200);
prey.send("trader.buy", { itemType: "Grenade" });
await until("the trader sells a flashbang", () => prey.trader.coins === wallet - price("Grenade") && prey.inventory.length === 3);
await prey.step(0, { yaw: Math.PI });
prey.send("grenade.use", { mode: "trap" });
await prey.walkTo(0, -16.5);
await until("the trap is armed", () => [...prey.grenades.values()][0]?.state === "Armed");

for (let i = 0; i < 700 && prey.caught === null; i += 1) {
  const dz = prey.state.move.z - monster.state.move.z;
  wasScared ||= monster.condition.frightenedSeconds > 0 && monster.condition.flashedSeconds > 0;
  await monster.step(Math.abs(dz) > 0.8 ? 1 : 0, { yaw: dz < 0 ? 0 : Math.PI });
}
const [trap] = prey.grenades.values();
assert.equal(trap.state, "Exploded");
assert.ok(wasScared, "the flashbang must scare the monster");
await until("the monster player catches the human", () => prey.caught !== null);
prey.send("catch.choice", { choice: "ReturnToLobby" });
await until("the match ends", () => monster.finished !== null);
const after = (await human.call("POST", "/api/profile")).body;
assert.deepEqual([after.batteries, after.water], [1, 1], "unused purchases come back");
const winner = (await hunter.call("POST", "/api/profile")).body;
assert.equal(winner.catches, 1);
assert.equal(winner.coins - start.coins, winner.score);
assert.equal(monster.rewards.reduce((total, reward) => total + reward.coins, 0), winner.score);
const board = (await hunter.call("GET", "/api/leaderboard")).body;
assert.ok(board.some((row) => row.isYou && row.name === `Hunter ${suffix}` && row.score === winner.score));
assert.ok(!JSON.stringify(board).includes("token") && !board.some((row) => row.name === `Prey ${suffix}`));
console.log(`ok  the hunter earned ${winner.score} coins and is on the leaderboard`);
console.log("Shop scenario passed.");
process.exit(0);
