import {
  AmbientLight,
  Color,
  Fog,
  FramebufferTexture,
  HemisphereLight,
  MathUtils,
  PerspectiveCamera,
  Scene,
  SpotLight,
  Vector3,
  Vector4,
} from "three";
import { AudioManager } from "./audio/AudioManager";
import { selectDefaultQuality } from "./engine/QualityProfiles";
import { Renderer } from "./engine/Renderer";
import { BatonView } from "./gameplay/BatonView";
import { CharacterController } from "./gameplay/CharacterController";
import { INTERACTION_DISTANCE, MAX_STAMINA, isAtStreetExit, isInsideElevator } from "./gameplay/movement";
import { RemoteCharacters } from "./gameplay/RemoteCharacters";
import { InputManager } from "./input/InputManager";
import type { InputSnapshot } from "./input/InputManager";
import { TouchControls } from "./input/TouchControls";
import { createRoom, getRoomSummary, joinRoom, realtimeUrl } from "./network/lobbyApi";
import type { RoomJoinResponse } from "./network/lobbyApi";
import { ClientCommand, ServerEvent } from "./network/messages";
import type { TraderStatePayload } from "./network/messages";
import { NetworkSession } from "./network/NetworkSession";
import { HUD } from "./ui/HUD";
import { Lobby } from "./ui/Lobby";
import { MatchOverlay } from "./ui/MatchOverlay";
import { CrateViews } from "./world/CrateViews";
import { DoorPortals, positionThroughDoor } from "./world/DoorPortals";
import { GrenadeViews } from "./world/GrenadeViews";
import { ItemViews } from "./world/ItemViews";
import { SectionManager } from "./world/SectionManager";
import { findNearestInView } from "./world/viewTargets";
import type { DoorEndpointView, MatchState, PlayerRole, PlayerStatus, SupplyType } from "./world/types";

const ROSTER_POLL_MILLISECONDS = 2000;
const ELEVATOR_DOORS = { x: 0, z: -17 };
/** The doors need this long to close, and only then does the cabin start. */
const RIDE_START_SECONDS = 1;
/** Matches Trader.Reach on the server. */
const TRADER_REACH = 2.2;
const BUY_ACTIONS = ["buy1", "buy2", "buy3"] as const;
const SUPPLY_NAMES: Record<SupplyType, string> = { Battery: "Battery", Water: "Water", Grenade: "Flashbang" };
/** An explosion blinds completely; the sight comes back during the last part. */
const FLASH_FADE_SECONDS = 1.6;
const FROZEN_GLARE = 0.55;
const RIDE_SHAKE = 0.007;
const FLASHLIGHT_INTENSITY = 16;
/** Matches FlashlightDimCharge on the server: below it the light gets weaker. */
const FLASHLIGHT_DIM_CHARGE = 30;

function requiredElement<TElement extends HTMLElement>(id: string): TElement {
  const element = document.getElementById(id);
  if (element === null) {
    throw new Error(`Required DOM element #${id} was not found.`);
  }
  return element as TElement;
}

function setRecoveryOverlay(visible: boolean, title?: string, message?: string): void {
  const overlay = requiredElement<HTMLDivElement>("recovery-overlay");
  overlay.hidden = !visible;
  if (title !== undefined) {
    requiredElement<HTMLHeadingElement>("recovery-title").textContent = title;
  }
  if (message !== undefined) {
    requiredElement<HTMLParagraphElement>("recovery-message").textContent = message;
  }
}

function createScene(): Scene {
  const scene = new Scene();
  scene.background = new Color(0x050606);
  scene.fog = new Fog(0x050606, 7, 34);
  scene.add(new HemisphereLight(0x9aa09c, 0x2a2824, 0.5));
  scene.add(new AmbientLight(0x858883, 0.24));
  return scene;
}

function createFlashlight(camera: PerspectiveCamera): SpotLight {
  const flashlight = new SpotLight(0xffedc2, FLASHLIGHT_INTENSITY, 20, MathUtils.degToRad(27), 0.48, 1.4);
  flashlight.position.set(0.14, -0.12, 0);
  flashlight.target.position.set(0, -0.05, -1);
  flashlight.intensity = 0;
  camera.add(flashlight, flashlight.target);
  return flashlight;
}

function isOpenOrOpening(door: DoorEndpointView): boolean {
  return door.state === "Open" || door.state === "Opening";
}

/** The cabin starts with a jerk and then trembles on its rails. */
function rideShake(rideSeconds: number): number {
  const time = rideSeconds - RIDE_START_SECONDS;
  return time < 0 ? 0 : -0.035 * Math.exp(-time * 5) * Math.sin(time * 16)
    + RIDE_SHAKE * Math.min(1, time) * (Math.sin(time * 31) + 0.6 * Math.sin(time * 47)) / 1.6;
}

function bootstrap(): void {
  const canvas = requiredElement<HTMLCanvasElement>("game-canvas");
  const renderer = new Renderer(canvas, {
    onContextLost: () => {
      setRecoveryOverlay(
        true,
        "Restoring graphics",
        "The graphics context was interrupted. You have not been removed from the match; rendering will resume after browser recovery.",
      );
    },
    onContextRestored: () => {
      setRecoveryOverlay(false);
      sections.refreshShadows();
    },
  });
  renderer.setQuality(selectDefaultQuality());

  const scene = createScene();
  const camera = new PerspectiveCamera(72, window.innerWidth / window.innerHeight, 0.05, 70);
  scene.add(camera);
  const flashlight = createFlashlight(camera);

  const controller = new CharacterController(camera);
  const touchControls = new TouchControls(requiredElement<HTMLDivElement>("touch-controls"));
  const input = new InputManager(canvas, touchControls);
  const hud = new HUD(requiredElement<HTMLDivElement>("hud"));
  const network = new NetworkSession();
  const sections = new SectionManager(scene);
  const characters = new RemoteCharacters(scene);
  const items = new ItemViews(scene);
  const crates = new CrateViews(scene);
  const grenades = new GrenadeViews(scene);
  const baton = new BatonView(camera);
  const traders = new Map<string, TraderStatePayload>();
  const portals = new DoorPortals();
  const audio = new AudioManager();
  const floorByElevator = new Map<string, number>();
  const viewDirection = new Vector3();

  let joinedRoom: RoomJoinResponse | null = null;
  let matchState: MatchState | null = null;
  let currentFloor = 10;
  let role: PlayerRole = "Human";
  let playerStatus: PlayerStatus = "Active";
  let humansRemaining = 0;
  let hasFuse = false;
  let batteries = 0;
  let water = 0;
  let grenadeCount = 0;
  let stunCharges = 0;
  let flashedSeconds = 0;
  let flashlightCharge = 100;
  let flashlightOn = false;
  let earnedCoins = 0;
  let notice = "";
  let noticeSecondsRemaining = 0;
  let heldDoorId: string | null = null;
  let rideSeconds = 0;
  let isFrozen = false;
  let frightenedSeconds = 0;

  const showNotice = (text: string, seconds = 2.5): void => {
    notice = text;
    noticeSecondsRemaining = seconds;
  };

  const earned = (): string => earnedCoins > 0 ? ` You earned ${earnedCoins} coins.` : "";

  const showSection = (sectionId: string): void => {
    sections.show(sectionId);
    characters.show(sectionId);
    items.show(sectionId);
    crates.show(sectionId);
    grenades.show(sectionId);
  };

  const lobby = new Lobby(requiredElement<HTMLDivElement>("lobby"), {
    onCreate: async (role, startFloor) => connectToRoom(await createRoom(role, startFloor)),
    onJoin: async (code, role) => connectToRoom(await joinRoom(code, role)),
    onReadyChange: (ready) => {
      network.sendCommand(ClientCommand.PlayerReady, { ready });
    },
  });

  const setMatchState = (state: MatchState | null): void => {
    matchState = state;
    touchControls.setActive(state === "Running" && playerStatus === "Active" && TouchControls.isTouchDevice());
    lobby.setMatchState(state);
    requiredElement<HTMLDivElement>("hud").hidden = state !== "Running" && state !== "Finished";
  };

  /** Drops everything that belongs to the previous match: section and revision numbers repeat between matches. */
  const resetMatch = (): void => {
    joinedRoom = null;
    heldDoorId = null;
    rideSeconds = 0;
    isFrozen = false;
    frightenedSeconds = 0;
    playerStatus = "Active";
    flashlightOn = false;
    overlay.hide();
    overlay.setGlare(0);
    setMatchState(null);
    controller.reset();
    sections.clear();
    items.clear();
    crates.clear();
    grenades.clear();
    traders.clear();
    grenadeCount = 0;
    flashedSeconds = 0;
    hasFuse = false;
    batteries = 0;
    water = 0;
    flashlightCharge = 100;
    earnedCoins = 0;
    characters.clear();
    floorByElevator.clear();
  };

  const releasePointer = (): void => {
    if (document.pointerLockElement !== null) {
      document.exitPointerLock();
    }
  };

  const leaveMatch = (status: string): void => {
    resetMatch();
    network.disconnect();
    lobby.setStatus(status);
  };

  const overlay = new MatchOverlay(requiredElement<HTMLDivElement>("app"), {
    onBecomeMonster: () => {
      network.sendCommand(ClientCommand.CatchChoice, { choice: "BecomeMonster" });
    },
    onLeave: () => {
      if (playerStatus === "Caught" && matchState === "Running" && network.isConnected) {
        // The server confirms with the status "Left".
        network.sendCommand(ClientCommand.CatchChoice, { choice: "ReturnToLobby" });
      } else {
        leaveMatch("Create or join another room.");
      }
    },
  });

  const setPlayerStatus = (status: PlayerStatus): void => {
    if (status === playerStatus) {
      return;
    }
    playerStatus = status;
    controller.clearPrediction();
    touchControls.setActive(status === "Active" && matchState === "Running" && TouchControls.isTouchDevice());
    if (status === "Active") {
      overlay.hide();
      return;
    }
    heldDoorId = null;
    flashlightOn = false;
    releasePointer();
    if (status === "Caught") {
      audio.caught();
      overlay.showCaught();
    } else if (status === "Escaped") {
      audio.escaped();
      overlay.showResult("You escaped", `The others are still inside. You can stay to learn how it ends.${earned()}`);
    } else if (matchState !== "Finished") {
      leaveMatch("You left the match.");
    }
  };

  async function connectToRoom(join: RoomJoinResponse): Promise<RoomJoinResponse> {
    resetMatch();
    network.disconnect();
    joinedRoom = join;
    currentFloor = join.startFloor;
    role = join.role;
    await network.connect(realtimeUrl(join.webSocketPath));
    return join;
  }

  const releaseDoorHold = (): void => {
    if (heldDoorId !== null && network.isConnected) {
      network.sendCommand(ClientCommand.DoorHold, { endpointId: heldDoorId, hold: false }, { queue: false });
    }
    heldDoorId = null;
  };

  network.onConnectionStateChange((state) => {
    if (joinedRoom === null) {
      return;
    }
    if (state === "connected") {
      controller.clearPrediction();
      heldDoorId = null;
    } else if (state === "reconnecting") {
      lobby.setStatus("Realtime connection interrupted. Reconnecting…");
      showNotice("Connection interrupted. Reconnecting…", 5);
    } else if (state === "disconnected") {
      resetMatch();
      releasePointer();
      lobby.setStatus("The connection to the room was closed. Create or join another room.");
    }
  });
  network.on(ServerEvent.SessionState, (message) => {
    if (message.payload.playerId === joinedRoom?.playerId) {
      setMatchState(message.payload.state);
    }
  });
  network.on(ServerEvent.WorldSectionPrepare, (message) => {
    if (sections.prepare(message.payload)) {
      network.sendCommand(ClientCommand.SectionReady, { sectionId: message.payload.sectionId });
    }
  });
  network.on(ServerEvent.DoorState, (message) => {
    const door = sections.applyDoorState(message.payload);
    if (door?.state === "Opening") {
      audio.doorOpens(door.localPosition);
    } else if (door?.state === "Closed") {
      audio.doorCloses(door.localPosition);
    }
  });
  network.on(ServerEvent.ItemState, (message) => items.apply(message.payload));
  network.on(ServerEvent.CrateState, (message) => {
    crates.apply(message.payload);
    sections.refreshShadows(message.payload.sectionId);
  });
  network.on(ServerEvent.CrateResult, (message) => {
    const { itemType } = message.payload;
    audio.searchBox();
    showNotice(itemType === "Battery"
      ? "A battery for the flashlight or the baton."
      : itemType === "Water" ? "A bottle of water. It helps to catch your breath."
        : itemType === "Grenade" ? "A flashbang. Throw it or set it as a trap, but keep away from it."
          : "Nothing but old newspapers.", 3);
  });
  network.on(ServerEvent.GrenadeState, (message) => {
    const { sectionId, localPosition } = message.payload;
    if (grenades.apply(message.payload) && sectionId === controller.sectionId) {
      audio.explosion(localPosition);
    }
  });
  network.on(ServerEvent.TraderState, (message) => traders.set(message.payload.sectionId, message.payload));
  network.on(ServerEvent.InventoryChanged, (message) => {
    if (message.payload.playerId !== joinedRoom?.playerId) {
      return;
    }
    const countOf = (itemType: string): number => message.payload.items
      .filter((item) => item.itemType === itemType)
      .reduce((total, item) => total + item.quantity, 0);
    if (playerStatus === "Active" && countOf("Battery") < batteries) {
      audio.insertBattery();
    }
    if (playerStatus === "Active" && countOf("Water") < water) {
      audio.drink();
    }
    batteries = countOf("Battery");
    water = countOf("Water");
    grenadeCount = countOf("Grenade");
    const hadFuse = hasFuse;
    hasFuse = countOf("Fuse") > 0;
    if (hasFuse && !hadFuse) {
      audio.pickUp();
      showNotice("A fuse. It will power the elevator for one floor.", 4);
    }
  });
  network.on(ServerEvent.WorldSound, (message) => {
    if (message.payload.sound === "FuseBurned") {
      audio.fuseBurns();
      showNotice("The fuse has burned out. Find another one on this floor.", 5);
    } else if (message.payload.sound === "DoorsSlam") {
      audio.doorsSlam();
      showNotice(role === "Human"
        ? "Someone took a fuse. All doors are closing! Hold E at a door to keep it open."
        : "Someone took a fuse. All doors are closing!", 5);
    } else if (message.payload.sectionId === controller.sectionId) {
      const { sound, sectionId, localPosition } = message.payload;
      if (sound === "StunHit" || sound === "StunMiss") {
        audio.stunBaton(localPosition, sound === "StunHit");
        characters.strikeAt(sectionId, localPosition);
      } else if (sound === "PurchaseMade") {
        audio.purchase(localPosition);
      } else {
        audio.knock(localPosition);
      }
    }
  });
  network.on(ServerEvent.PlayerRoleChanged, (message) => {
    if (message.payload.playerId === joinedRoom?.playerId) {
      if (role === "Human" && message.payload.role === "Monster") {
        showNotice("You are one of them now. Catch the others.", 6);
      }
      role = message.payload.role;
    }
  });
  network.on(ServerEvent.PlayerCaught, (message) => {
    characters.setCaught(message.payload.playerId);
    if (message.payload.playerId !== joinedRoom?.playerId) {
      showNotice("Someone has been caught.", 4);
    }
  });
  network.on(ServerEvent.PlayerEscaped, (message) => {
    if (message.payload.playerId !== joinedRoom?.playerId) {
      showNotice("Someone has escaped.", 4);
    }
  });
  network.on(ServerEvent.RewardGranted, (message) => {
    earnedCoins += message.payload.coins;
    if (message.payload.coins > 0) {
      showNotice(`${message.payload.reason}: +${message.payload.coins} coins`, 4);
    }
  });
  network.on(ServerEvent.MatchFinished, (message) => {
    const escaped = message.payload.escapedPlayerIds;
    releasePointer();
    if (escaped.includes(joinedRoom?.playerId ?? "")) {
      overlay.showResult("You escaped", `Humans who got out: ${escaped.length}.${earned()}`);
    } else if (escaped.length === 0) {
      overlay.showResult(role === "Monster" ? "The monsters win" : "Nobody got out", `The building keeps everyone.${earned()}`);
    } else {
      overlay.showResult("The hunt is over", `Humans who got out: ${escaped.length}. You are not one of them.${earned()}`);
    }
  });
  network.on(ServerEvent.WorldTeleport, (message) => {
    const { playerId, position, teleportRevision } = message.payload;
    if (playerId !== joinedRoom?.playerId) {
      return;
    }
    const passage = position.sectionId === controller.sectionId
      ? null
      : sections.findPassage(controller.position, position.sectionId);
    const cameFrom = passage === null ? null : positionThroughDoor(...passage, camera.position);
    if (controller.teleport(position, teleportRevision, cameFrom)) {
      sections.activate(position.sectionId);
      currentFloor = floorByElevator.get(`${position.sectionId}:elevator`) ?? currentFloor;
    }
  });
  network.on(ServerEvent.PlayerState, (message) => {
    if (message.payload.playerId === joinedRoom?.playerId) {
      humansRemaining = message.payload.humansRemaining;
      if (message.payload.flashedSeconds > flashedSeconds + 0.5) {
        audio.deafen(message.payload.flashedSeconds);
      }
      flashedSeconds = message.payload.flashedSeconds;
      stunCharges = message.payload.stunCharges;
      overlay.setGlare(Math.max(
        Math.min(1, flashedSeconds / FLASH_FADE_SECONDS),
        message.payload.blindedSeconds > 0 ? FROZEN_GLARE : 0,
      ));
      isFrozen = message.payload.blindedSeconds > 0;
      frightenedSeconds = message.payload.frightenedSeconds;
      controller.reconcile(message.payload, sections.movementWorld());
      setPlayerStatus(message.payload.status);
      if (message.payload.flashlightCharge === 0 && flashlightOn) {
        flashlightOn = false;
        showNotice(batteries > 0 ? "The flashlight has died. Insert a battery." : "The flashlight has died. Search boxes for batteries.", 4);
      }
      flashlightCharge = message.payload.flashlightCharge;
    }
  });
  network.on(ServerEvent.ElevatorState, (message) => {
    floorByElevator.set(message.payload.elevatorId, message.payload.floor);
    if (sections.applyElevatorState(message.payload)) {
      audio.elevatorDoorsMove(ELEVATOR_DOORS, message.payload.state === "Moving");
    }
  });
  network.on(ServerEvent.EntitySnapshot, (message) => characters.applySnapshot(message.payload.entities));
  network.on(ServerEvent.CommandRejected, (message) => {
    const { code, message: reason, commandId } = message.payload;
    console.warn(`Command ${commandId} rejected (${code}): ${reason}`);
    if (matchState === "Waiting") {
      lobby.rejectReady(reason);
    } else {
      showNotice(reason, 3.5);
    }
  });
  network.onError((error) => {
    console.warn("Realtime:", error.message);
  });

  const rosterTimer = window.setInterval(() => {
    const room = joinedRoom;
    if (room === null || matchState !== "Waiting") {
      return;
    }
    void getRoomSummary(room.roomCode).then((summary) => {
      if (joinedRoom === room) {
        lobby.showPlayers(summary.players, room.playerId, summary.ownerId);
      }
    }).catch(() => {
      // The realtime connection reports real problems; the roster just stays stale.
    });
  }, ROSTER_POLL_MILLISECONDS);

  const handleDoorInput = (snapshot: InputSnapshot, door: DoorEndpointView | null): void => {
    if (door !== null && snapshot.interactPressed) {
      network.sendCommand(ClientCommand.DoorInteract, {
        endpointId: door.id,
        action: isOpenOrOpening(door) ? "close" : "open",
      });
    }
    if (!snapshot.interactHeld) {
      releaseDoorHold();
    } else if (heldDoorId === null && door !== null) {
      // The hold lasts while the key is down, wherever the player looks; the server ends it out of reach.
      heldDoorId = door.id;
      network.sendCommand(ClientCommand.DoorHold, { endpointId: door.id, hold: true }, { queue: false });
    }
  };

  const drawOnce = (): void => renderer.renderTo(new FramebufferTexture(1, 1), new Vector4(0, 0, 1, 1), scene, camera);
  grenades.warmUp(() => characters.warmUp(() => sections.warmUp(drawOnce)));

  renderer.start(scene, camera, ({ deltaSeconds }) => {
    const snapshot = input.consumeSnapshot();
    const isPlaying = matchState === "Running" && playerStatus === "Active"
      && controller.sectionId !== "" && network.isConnected;
    let targetDoor: DoorEndpointView | null = null;
    let insideElevator = false;
    let isRiding = false;
    let atStreetExit = false;
    let targetItemId: string | null = null;
    let targetCrateId: string | null = null;
    let trader: TraderStatePayload | null = null;
    camera.getWorldDirection(viewDirection);

    if (isPlaying) {
      const world = sections.movementWorld();
      for (const command of controller.update(deltaSeconds, snapshot, world)) {
        network.sendCommand(ClientCommand.Move, command, { clientTick: command.tick, queue: false });
      }
      targetDoor = sections.findDoorInView(
        controller.position,
        viewDirection,
        INTERACTION_DISTANCE,
      );
      insideElevator = isInsideElevator(world.sectionType, controller.position.z);
      isRiding = insideElevator && world.isElevatorClosed;
      atStreetExit = role === "Human" && sections.hasStreetExit
        && isAtStreetExit(controller.position.z) && viewDirection.z > 0.6;
      if (atStreetExit) {
        targetDoor = null;
        if (snapshot.interactPressed) {
          network.sendCommand(ClientCommand.ExitUse, {});
        }
      }
      targetItemId = role === "Human" && !hasFuse
        ? items.findInView(controller.sectionId, controller.position, viewDirection)
        : null;
      if (targetItemId !== null) {
        targetDoor = null;
        if (snapshot.interactPressed) {
          network.sendCommand(ClientCommand.ItemPickup, { itemId: targetItemId });
        }
      }
      if (role === "Human" && !atStreetExit && targetItemId === null) {
        targetCrateId = crates.findInView(controller.sectionId, controller.position, viewDirection);
      }
      if (targetCrateId !== null) {
        targetDoor = null;
        if (snapshot.interactPressed) {
          network.sendCommand(ClientCommand.CrateOpen, { crateId: targetCrateId });
        }
      }
      const localTrader = role === "Human" ? traders.get(controller.sectionId) : undefined;
      if (localTrader !== undefined && targetCrateId === null && targetItemId === null) {
        trader = findNearestInView([[localTrader, localTrader.localPosition]], controller.position, viewDirection, TRADER_REACH);
      }
      if (trader !== null) {
        targetDoor = null;
        for (const [index, action] of BUY_ACTIONS.entries()) {
          const offer = trader.offers[index];
          if (offer !== undefined && snapshot.actions.has(action)) {
            network.sendCommand(ClientCommand.TraderBuy, { itemType: offer.itemType });
          }
        }
      }
      if (role === "Human") {
        if (snapshot.actions.has("strike")) {
          if (stunCharges === 0) {
            showNotice(batteries > 0 ? "The stun baton is dead. Load a battery into it." : "The stun baton is dead. Search the boxes for batteries.");
          } else {
            network.sendCommand(ClientCommand.StunStrike, {});
            baton.strike(characters.monstersIn(controller.sectionId)
              .some((monster) => monster.position.distanceTo(controller.position) < 2));
          }
        }
        if (snapshot.actions.has("loadBaton")) {
          if (batteries > 0) {
            network.sendCommand(ClientCommand.ItemUse, { itemId: "Baton" });
          } else {
            showNotice("No batteries. Search the boxes.");
          }
        }
        for (const [action, mode] of [["throwGrenade", "throw"], ["setTrap", "trap"]] as const) {
          if (snapshot.actions.has(action)) {
            if (grenadeCount > 0) {
              network.sendCommand(ClientCommand.GrenadeUse, { mode });
            } else {
              showNotice("No flashbangs. Traders on every fifth floor sell them.");
            }
          }
        }
      }
      handleDoorInput(snapshot, targetDoor);
      if (role === "Human" && snapshot.batteryPressed) {
        if (batteries > 0) {
          network.sendCommand(ClientCommand.ItemUse, { itemId: "Battery" });
        } else {
          showNotice("No batteries. Search the boxes.");
        }
      }
      if (role === "Human" && snapshot.waterPressed) {
        if (water > 0) {
          network.sendCommand(ClientCommand.ItemUse, { itemId: "Water" });
        } else {
          showNotice("No water. Search the boxes.");
        }
      }
      if (snapshot.flashlightPressed && role === "Human" && !flashlightOn && flashlightCharge === 0) {
        showNotice(batteries > 0 ? "The flashlight is dead. Insert a battery." : "The flashlight is dead. Search boxes for batteries.");
      } else if (snapshot.flashlightPressed && role === "Human") {
        flashlightOn = !flashlightOn;
        network.sendCommand(ClientCommand.FlashlightSetEnabled, { enabled: flashlightOn });
      }
      if (insideElevator && !isRiding && (snapshot.elevatorUpPressed || snapshot.elevatorDownPressed)) {
        network.sendCommand(ClientCommand.ElevatorRequest, {
          direction: snapshot.elevatorUpPressed ? "up" : "down",
        });
      }
    }
    // The lamp is only dimmed to zero: hiding a light would rebuild every shader.
    flashlight.intensity = !flashlightOn ? 0 : FLASHLIGHT_INTENSITY * Math.max(0.15, Math.min(1, flashlightCharge / FLASHLIGHT_DIM_CHARGE));
    touchControls.setSupplies(batteries, water);
    touchControls.setActionVisible("strike", role === "Human");
    touchControls.setActionVisible("loadBaton", role === "Human" && batteries > 0 && stunCharges === 0);
    touchControls.setActionVisible("throwGrenade", role === "Human" && grenadeCount > 0);
    touchControls.setActionVisible("setTrap", role === "Human" && grenadeCount > 0);
    for (const [index, action] of BUY_ACTIONS.entries()) {
      const offer = trader?.offers[index];
      touchControls.setActionVisible(action, offer !== undefined, offer && `${SUPPLY_NAMES[offer.itemType]} ${offer.price}`);
    }
    baton.update(deltaSeconds);
    touchControls.setElevatorVisible(insideElevator && !isRiding);
    rideSeconds = isRiding ? rideSeconds + deltaSeconds : 0;
    if (isRiding) {
      camera.position.y += rideShake(rideSeconds);
    }
    sections.update(deltaSeconds);
    characters.update(deltaSeconds);
    items.update(deltaSeconds);
    grenades.update(deltaSeconds);
    for (const sectionId of characters.occupiedSections) {
      sections.refreshShadows(sectionId);
    }
    showSection(controller.sectionId);
    portals.render(renderer, scene, camera, sections, showSection);

    audio.update({
      listener: camera.position,
      forward: viewDirection,
      monsters: characters.monstersIn(controller.sectionId),
      humans: characters.humansIn(controller.sectionId),
      sectionType: sections.activeType,
      isPlaying,
      role,
      isRiding: rideSeconds > RIDE_START_SECONDS,
    }, deltaSeconds);

    noticeSecondsRemaining = Math.max(0, noticeSecondsRemaining - deltaSeconds);
    if (noticeSecondsRemaining === 0) {
      notice = "";
    }
    let interactionPrompt = notice;
    if (isFrozen) {
      interactionPrompt = "You cannot move";
    } else if (frightenedSeconds > 0) {
      interactionPrompt = `The flash has scared you. You cannot catch for ${Math.ceil(frightenedSeconds)} s`;
    } else if (interactionPrompt === "" && atStreetExit) {
      interactionPrompt = `${snapshot.touchActive ? "INTERACT" : "E"} · Run outside`;
    } else if (interactionPrompt === "" && trader !== null) {
      const offers = trader.offers.map((offer, index) =>
        `${snapshot.touchActive ? "" : `${index + 1} `}${SUPPLY_NAMES[offer.itemType]} ${offer.price}`).join(" · ");
      interactionPrompt = trader.coins === null ? "The trader only deals with people who have a wallet" : `${offers} — you have ${trader.coins} coins`;
    } else if (interactionPrompt === "" && targetItemId !== null) {
      interactionPrompt = `${snapshot.touchActive ? "INTERACT" : "E"} · Take the fuse`;
    } else if (interactionPrompt === "" && targetCrateId !== null) {
      interactionPrompt = `${snapshot.touchActive ? "INTERACT" : "E"} · Search the box`;
    } else if (interactionPrompt === "" && insideElevator && !isRiding) {
      interactionPrompt = role === "Monster" || hasFuse
        ? "↑ / ↓ · Ride one floor"
        : humansRemaining > 1
          ? "↑ / ↓ · Works only if someone inside has a fuse"
          : "The elevator is dead. Find a fuse in the far rooms";
    } else if (interactionPrompt === "" && heldDoorId !== null) {
      interactionPrompt = "Holding the door · release to let go";
    } else if (interactionPrompt === "" && targetDoor !== null && (snapshot.pointerLocked || snapshot.touchActive)) {
      interactionPrompt = `${snapshot.touchActive ? "INTERACT" : "E"} · ${isOpenOrOpening(targetDoor) ? "Close door · hold to keep it open" : "Open door"}`;
    }

    hud.update({
      floor: currentFloor,
      stamina: controller.staminaValue,
      maxStamina: MAX_STAMINA,
      interactionPrompt,
      flashlightCharge,
      flashlightEnabled: flashlightOn,
      pointerLocked: snapshot.pointerLocked,
      touchActive: snapshot.touchActive,
      connectionState: network.connectionState,
      objective: matchState !== "Running" ? "" : role === "Monster"
        ? `Catch the humans. Left: ${humansRemaining}`
        : currentFloor === 1
          ? `Find the green exit sign. Humans left: ${humansRemaining}`
          : `${hasFuse ? "Bring the fuse to the elevator" : "Find a fuse in the far rooms"}. Exit: floor 1. Humans left: ${humansRemaining}`,
      hasFlashlight: role === "Human",
      hasFuse,
      batteries,
      water,
      grenades: grenadeCount,
      stunCharges,
      roomCode: joinedRoom?.roomCode ?? "",
    });
  });

  // Frames stop in a hidden tab, so a held door has to be released right away.
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) {
      input.releaseAll();
      releaseDoorHold();
    }
  });
  window.addEventListener("pagehide", (event: PageTransitionEvent) => {
    if (event.persisted) {
      return;
    }
    window.clearInterval(rosterTimer);
    joinedRoom = null;
    network.disconnect();
    renderer.dispose();
    input.dispose();
    touchControls.dispose();
    characters.dispose();
    items.dispose();
    crates.dispose();
    grenades.dispose();
    baton.dispose();
    portals.dispose();
    sections.dispose();
    hud.dispose();
    overlay.dispose();
    audio.dispose();
    lobby.dispose();
  });
}

try {
  bootstrap();
} catch (error) {
  console.error(error);
  setRecoveryOverlay(
    true,
    "Unable to start Room Horror",
    error instanceof Error ? error.message : String(error),
  );
  requiredElement<HTMLParagraphElement>("recovery-message").classList.add("fatal-error");
}
