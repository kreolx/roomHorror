import { MathUtils, Vector3 } from "three";
import type { Group, Scene } from "three";
import type { AudibleCharacter, AudibleMonster } from "../audio/AudioManager";
import type { EntitySnapshot } from "../network/messages";
import type { EntityState, PlayerRole } from "../world/types";
import { HumanBody } from "./HumanBody";
import { MonsterBody } from "./MonsterBody";
import { toYawPitch } from "./orientation";

/** Slightly longer than the 100 ms snapshot interval, so a late snapshot does not stop the motion. */
const INTERPOLATION_SECONDS = 0.12;

interface RemoteCharacter {
  readonly root: Group;
  readonly role: PlayerRole;
  readonly body: MonsterBody | HumanBody;
  state: EntityState;
  speed: number;
  readonly from: Vector3;
  readonly to: Vector3;
  fromYaw: number;
  toYaw: number;
  pitch: number;
  elapsed: number;
  revision: number;
  sectionId: string;
}

/** Interpolated bodies of the other players and monsters the server reports as visible. */
export class RemoteCharacters {
  private readonly characters = new Map<string, RemoteCharacter>();

  public constructor(private readonly scene: Scene) {}

  public applySnapshot(entities: readonly EntitySnapshot[]): void {
    const present = new Set(entities.map((entity) => entity.entityId));
    for (const [id, player] of this.characters) {
      if (!present.has(id)) {
        this.remove(id, player);
      }
    }
    for (const entity of entities) {
      this.applyEntity(entity);
    }
  }

  public update(deltaSeconds: number): void {
    for (const player of this.characters.values()) {
      player.elapsed += deltaSeconds;
      const progress = Math.min(1, player.elapsed / INTERPOLATION_SECONDS);
      player.root.position.lerpVectors(player.from, player.to, progress);
      player.root.rotation.y = player.fromYaw + shortestAngle(player.fromYaw, player.toYaw) * progress;
      const speed = progress < 1 ? player.speed : 0;
      if (player.body instanceof HumanBody) {
        player.body.update(deltaSeconds, speed, player.pitch);
      } else {
        player.body.update(deltaSeconds, speed, player.state);
      }
    }
  }

  public setCaught(id: string): void {
    const body = this.characters.get(id)?.body;
    if (body instanceof HumanBody) {
      body.setCaught();
    }
  }

  /** Animates a strike of the human who stands where its sound comes from. */
  public strikeAt(sectionId: string, { x, z }: { x: number; z: number }): void {
    let nearest: HumanBody | null = null;
    let nearestDistance = 0.8;
    for (const { body, root, sectionId: own } of this.characters.values()) {
      const distance = Math.hypot(root.position.x - x, root.position.z - z);
      if (body instanceof HumanBody && own === sectionId && distance < nearestDistance) {
        nearest = body;
        nearestDistance = distance;
      }
    }
    nearest?.strike();
  }

  /** Draws one body of each kind while the page loads, because building their shaders later freezes the game. */
  public warmUp(draw: () => void): void {
    const human = new HumanBody("warm-up");
    human.setFlashlight(true);
    const roots = [human.root, new MonsterBody().root];
    for (const root of roots) {
      root.traverse((object) => {
        object.frustumCulled = false;
      });
    }
    this.scene.add(...roots);
    draw();
    this.scene.remove(...roots);
    human.dispose();
  }

  /** Shows the characters of one section only: all sections share the same coordinates. */
  public show(sectionId: string): void {
    for (const player of this.characters.values()) {
      player.root.visible = player.sectionId === sectionId;
    }
  }

  /** Sections where somebody casts a moving shadow. */
  public get occupiedSections(): ReadonlySet<string> {
    return new Set([...this.characters.values()].map((character) => character.sectionId));
  }

  /** Monsters in a section, for sound. */
  public monstersIn(sectionId: string): AudibleMonster[] {
    return [...this.characters]
      .filter(([, character]) => character.role === "Monster" && character.sectionId === sectionId)
      .map(([id, { root, speed, state }]) => ({ id, position: root.position, speed, state }));
  }

  /** The other humans in a section, for the sound of their steps. */
  public humansIn(sectionId: string): AudibleCharacter[] {
    return [...this.characters]
      .filter(([, character]) => character.role === "Human" && character.sectionId === sectionId)
      .map(([id, { root, speed }]) => ({ id, position: root.position, speed }));
  }

  public clear(): void {
    this.applySnapshot([]);
  }

  public dispose(): void {
    this.clear();
  }

  private applyEntity(entity: EntitySnapshot): void {
    const { localPosition, localRotation, sectionId } = entity.position;
    const { yaw, pitch } = toYawPitch(localRotation);
    let player = this.characters.get(entity.entityId);
    if (player !== undefined && entity.revision <= player.revision) {
      return;
    }
    if (player !== undefined && player.role !== entity.role) {
      this.remove(entity.entityId, player); // A caught human comes back as a monster.
      player = undefined;
    }
    if (player === undefined) {
      const body = entity.role === "Monster" ? new MonsterBody() : new HumanBody(entity.entityId);
      const { root } = body;
      root.name = `character:${entity.entityId}`;
      this.scene.add(root);
      player = {
        root,
        role: entity.role,
        body,
        state: entity.state,
        speed: 0,
        from: new Vector3(),
        to: new Vector3(),
        fromYaw: yaw,
        toYaw: yaw,
        pitch,
        elapsed: 0,
        revision: 0,
        sectionId: "",
      };
      this.characters.set(entity.entityId, player);
    }

    player.to.set(localPosition.x, localPosition.y, localPosition.z);
    player.toYaw = yaw;
    player.pitch = pitch;
    if (player.sectionId === sectionId) {
      player.speed = player.root.position.distanceTo(player.to) / INTERPOLATION_SECONDS;
      player.from.copy(player.root.position);
      player.fromYaw = player.root.rotation.y;
    } else {
      player.from.copy(player.to);
      player.fromYaw = yaw;
    }
    player.elapsed = 0;
    player.state = entity.state;
    if (player.body instanceof HumanBody) {
      player.body.setFlashlight(entity.flashlightOn);
    }
    player.revision = entity.revision;
    player.sectionId = sectionId;
  }

  private remove(id: string, character: RemoteCharacter): void {
    this.scene.remove(character.root);
    if (character.body instanceof HumanBody) {
      character.body.dispose();
    }
    this.characters.delete(id);
  }
}

function shortestAngle(from: number, to: number): number {
  return MathUtils.euclideanModulo(to - from + Math.PI, Math.PI * 2) - Math.PI;
}
