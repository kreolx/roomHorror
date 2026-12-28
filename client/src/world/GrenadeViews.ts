import {
  AdditiveBlending, BoxGeometry, CanvasTexture, CylinderGeometry, Group, Mesh, MeshBasicMaterial, MeshStandardMaterial, SphereGeometry,
  Sprite, SpriteMaterial, Vector3,
} from "three";
import type { Scene } from "three";
import type { GrenadeStatePayload } from "../network/messages";
import type { GrenadeState } from "./types";

const FLIGHT_SECONDS = 0.55;
const FLIGHT_HEIGHT = 0.9;
const HAND_HEIGHT = 1.35;
const LYING_HEIGHT = 0.045;
const BURST_SECONDS = 0.55;
const BURST_SIZE = 11;

interface GrenadeView {
  readonly root: Group;
  readonly led: Mesh;
  readonly sectionId: string;
  readonly from: Vector3;
  readonly to: Vector3;
  state: GrenadeState;
  age: number;
}

interface Burst {
  readonly glow: Sprite;
  readonly sectionId: string;
  age: number;
}

/** Flashbangs: thrown ones fly in an arc, traps stand on the floor and blink when they are armed. */
export class GrenadeViews {
  private readonly grenades = new Map<string, GrenadeView>();
  private readonly bursts: Burst[] = [];
  private readonly can = new CylinderGeometry(0.035, 0.035, 0.13, 10);
  private readonly cap = new CylinderGeometry(0.022, 0.026, 0.04, 8);
  private readonly lever = new BoxGeometry(0.012, 0.09, 0.02);
  private readonly lamp = new SphereGeometry(0.009, 6, 5);
  private readonly paint = new MeshStandardMaterial({ color: 0x4d5648, roughness: 0.6 });
  private readonly metal = new MeshStandardMaterial({ color: 0x8b8d86, roughness: 0.4, metalness: 0.6 });
  private readonly red = new MeshBasicMaterial({ color: 0xff3a22 });
  private readonly glare = createGlare();
  private readonly flash = new SpriteMaterial({ map: this.glare, blending: AdditiveBlending, depthWrite: false, depthTest: false, fog: false });
  private time = 0;

  public constructor(private readonly scene: Scene) {}

  /** Draws everything once while the page loads, because building the shaders later freezes the game. */
  public warmUp(draw: () => void): void {
    const root = this.build().root;
    root.add(new Sprite(this.flash));
    root.traverse((object) => {
      object.frustumCulled = false;
    });
    this.scene.add(root);
    draw();
    this.scene.remove(root);
  }

  /** Returns true for an explosion. */
  public apply(payload: GrenadeStatePayload): boolean {
    const { grenadeId, sectionId, origin, localPosition, state } = payload;
    let grenade = this.grenades.get(grenadeId);
    if (state === "Exploded") {
      if (grenade !== undefined) {
        this.scene.remove(grenade.root);
        this.grenades.delete(grenadeId);
      }
      const glow = new Sprite(this.flash.clone());
      glow.position.set(localPosition.x, 0.6, localPosition.z);
      glow.visible = false;
      this.scene.add(glow);
      this.bursts.push({ glow, sectionId, age: 0 });
      return true;
    }
    if (grenade === undefined) {
      const { root, led } = this.build();
      const isThrown = state === "Thrown";
      grenade = {
        root,
        led,
        sectionId,
        from: new Vector3(origin.x, isThrown ? HAND_HEIGHT : LYING_HEIGHT, origin.z),
        to: new Vector3(localPosition.x, LYING_HEIGHT, localPosition.z),
        state,
        age: isThrown ? 0 : FLIGHT_SECONDS,
      };
      root.visible = false;
      this.scene.add(root);
      this.grenades.set(grenadeId, grenade);
    }
    grenade.state = state;
    return false;
  }

  public update(deltaSeconds: number): void {
    this.time += deltaSeconds;
    for (const { root, led, from, to, state } of this.move(deltaSeconds)) {
      led.visible = state === "Armed" ? this.time % 0.8 < 0.12 : state === "Arming" && this.time % 0.2 < 0.1;
      if (state !== "Thrown") {
        root.position.set(to.x, 0.07, to.z);
        root.rotation.set(0, from.x + to.z, 0);
      }
    }
    for (const burst of [...this.bursts]) {
      burst.age += deltaSeconds;
      const progress = burst.age / BURST_SECONDS;
      burst.glow.scale.setScalar(BURST_SIZE * (0.5 + 0.5 * Math.sqrt(Math.min(1, progress))));
      burst.glow.material.opacity = Math.max(0, 1 - progress) ** 1.5;
      if (progress >= 1) {
        this.removeBurst(burst);
      }
    }
  }

  /** Shows the grenades of one section only: all sections share the same coordinates. */
  public show(sectionId: string): void {
    for (const { root, sectionId: own } of this.grenades.values()) {
      root.visible = own === sectionId;
    }
    for (const { glow, sectionId: own } of this.bursts) {
      glow.visible = own === sectionId;
    }
  }

  public clear(): void {
    for (const { root } of this.grenades.values()) {
      this.scene.remove(root);
    }
    this.grenades.clear();
    for (const burst of [...this.bursts]) {
      this.removeBurst(burst);
    }
  }

  public dispose(): void {
    this.clear();
    for (const resource of [this.can, this.cap, this.lever, this.lamp, this.glare, this.paint, this.metal, this.red, this.flash]) {
      resource.dispose();
    }
  }

  private *move(deltaSeconds: number): Iterable<GrenadeView> {
    for (const grenade of this.grenades.values()) {
      grenade.age += deltaSeconds;
      if (grenade.state === "Thrown") {
        const progress = Math.min(1, grenade.age / FLIGHT_SECONDS);
        grenade.root.position.lerpVectors(grenade.from, grenade.to, progress);
        grenade.root.position.y += FLIGHT_HEIGHT * 4 * progress * (1 - progress) * 0.5;
        grenade.root.rotation.set(progress * 9 + Math.PI / 2, 0, progress * 5);
      }
      yield grenade;
    }
  }

  private removeBurst(burst: Burst): void {
    this.scene.remove(burst.glow);
    burst.glow.material.dispose();
    this.bursts.splice(this.bursts.indexOf(burst), 1);
  }

  private build(): { root: Group; led: Mesh } {
    const root = new Group();
    const cap = new Mesh(this.cap, this.metal);
    cap.position.y = 0.085;
    const lever = new Mesh(this.lever, this.metal);
    lever.position.set(0.036, 0.055, 0);
    const led = new Mesh(this.lamp, this.red);
    led.position.y = 0.112;
    root.add(new Mesh(this.can, this.paint), cap, lever, led);
    return { root, led };
  }
}

function createGlare(): CanvasTexture {
  const size = 128;
  const canvas = document.createElement("canvas");
  canvas.width = size;
  canvas.height = size;
  const context = canvas.getContext("2d");
  if (context === null) {
    throw new Error("Could not create a texture canvas.");
  }
  const gradient = context.createRadialGradient(size / 2, size / 2, 0, size / 2, size / 2, size / 2);
  gradient.addColorStop(0, "rgba(255, 255, 255, 1)");
  gradient.addColorStop(0.18, "rgba(255, 250, 230, 0.95)");
  gradient.addColorStop(0.45, "rgba(255, 236, 190, 0.35)");
  gradient.addColorStop(1, "rgba(255, 226, 170, 0)");
  context.fillStyle = gradient;
  context.fillRect(0, 0, size, size);
  return new CanvasTexture(canvas);
}
