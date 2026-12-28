import { CapsuleGeometry, Group, MathUtils, Mesh, MeshBasicMaterial, MeshStandardMaterial, SphereGeometry, Vector3 } from "three";
import type { Scene } from "three";
import type { AudibleMonster } from "../audio/AudioManager";
import type { EntitySnapshot } from "../network/messages";
import type { EntityState, PlayerRole } from "../world/types";
import { MonsterBody } from "./MonsterBody";

/** Slightly longer than the 100 ms snapshot interval, so a late snapshot does not stop the motion. */
const INTERPOLATION_SECONDS = 0.12;

interface RemoteCharacter {
  readonly root: Group;
  readonly role: PlayerRole;
  readonly monster: MonsterBody | null;
  readonly lamp: Mesh | null;
  state: EntityState;
  speed: number;
  readonly from: Vector3;
  readonly to: Vector3;
  fromYaw: number;
  toYaw: number;
  elapsed: number;
  revision: number;
  sectionId: string;
}

/** Interpolated bodies of the other players and monsters the server reports as visible. */
export class RemoteCharacters {
  private readonly characters = new Map<string, RemoteCharacter>();
  private readonly geometry = new CapsuleGeometry(0.3, 1.2, 4, 8);
  private readonly lampGeometry = new SphereGeometry(0.07, 8, 6);
  private readonly lampMaterial = new MeshBasicMaterial({ color: 0xfff3cf });
  private readonly material = new MeshStandardMaterial({ color: 0x9b6f72, roughness: 0.85 });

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

  public update(deltaSeconds: number, activeSectionId: string): void {
    for (const player of this.characters.values()) {
      player.elapsed += deltaSeconds;
      const progress = Math.min(1, player.elapsed / INTERPOLATION_SECONDS);
      player.root.position.lerpVectors(player.from, player.to, progress);
      player.root.rotation.y = player.fromYaw + shortestAngle(player.fromYaw, player.toYaw) * progress;
      player.root.visible = player.sectionId === activeSectionId;
      player.monster?.update(deltaSeconds, progress < 1 ? player.speed : 0, player.state);
    }
  }

  /** Monsters in a section, for sound. */
  public monstersIn(sectionId: string): AudibleMonster[] {
    return [...this.characters]
      .filter(([, character]) => character.role === "Monster" && character.sectionId === sectionId)
      .map(([id, { root, speed, state }]) => ({ id, position: root.position, speed, state }));
  }

  public clear(): void {
    this.applySnapshot([]);
  }

  public dispose(): void {
    this.clear();
    this.geometry.dispose();
    this.lampGeometry.dispose();
    this.lampMaterial.dispose();
    this.material.dispose();
  }

  private applyEntity(entity: EntitySnapshot): void {
    const { localPosition, localRotation, sectionId } = entity.position;
    const yaw = 2 * Math.atan2(localRotation.y, localRotation.w);
    let player = this.characters.get(entity.entityId);
    if (player !== undefined && entity.revision <= player.revision) {
      return;
    }
    if (player !== undefined && player.role !== entity.role) {
      this.remove(entity.entityId, player); // A caught human comes back as a monster.
      player = undefined;
    }
    if (player === undefined) {
      const monster = entity.role === "Monster" ? new MonsterBody() : null;
      const root = monster?.root ?? this.createHuman();
      root.name = `character:${entity.entityId}`;
      this.scene.add(root);
      player = {
        root,
        role: entity.role,
        monster,
        lamp: root.getObjectByName("lamp") as Mesh | undefined ?? null,
        state: entity.state,
        speed: 0,
        from: new Vector3(),
        to: new Vector3(),
        fromYaw: yaw,
        toYaw: yaw,
        elapsed: 0,
        revision: 0,
        sectionId: "",
      };
      this.characters.set(entity.entityId, player);
    }

    player.to.set(localPosition.x, localPosition.y, localPosition.z);
    player.toYaw = yaw;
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
    if (player.lamp !== null) {
      player.lamp.visible = entity.flashlightOn;
    }
    player.revision = entity.revision;
    player.sectionId = sectionId;
  }

  private remove(id: string, character: RemoteCharacter): void {
    this.scene.remove(character.root);
    this.characters.delete(id);
  }

  private createHuman(): Group {
    const root = new Group();
    const capsule = new Mesh(this.geometry, this.material);
    capsule.position.y = 0.9;
    capsule.castShadow = true;
    const lamp = new Mesh(this.lampGeometry, this.lampMaterial);
    lamp.name = "lamp";
    lamp.position.set(0.2, 1.3, -0.32);
    root.add(capsule, lamp);
    return root;
  }
}

function shortestAngle(from: number, to: number): number {
  return MathUtils.euclideanModulo(to - from + Math.PI, Math.PI * 2) - Math.PI;
}
