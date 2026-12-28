import { CylinderGeometry, Group, Mesh, MeshStandardMaterial } from "three";
import type { Scene, Vector3 } from "three";
import type { ItemStatePayload } from "../network/messages";
import { ITEM_PICKUP_DISTANCE } from "../gameplay/movement";

/** Cosine of the angle from the view direction, about 45 degrees to each side. */
const MIN_ITEM_FACING = 0.7;

interface ItemView {
  readonly root: Group;
  readonly sectionId: string;
}

/** Fuses lying in the world. They glint faintly, so a careful look finds them without a marker. */
export class ItemViews {
  private readonly items = new Map<string, ItemView>();
  private readonly glassGeometry = new CylinderGeometry(0.045, 0.045, 0.2, 10);
  private readonly capGeometry = new CylinderGeometry(0.056, 0.056, 0.06, 10);
  private readonly glassMaterial = new MeshStandardMaterial({ color: 0xffd9a0, emissive: 0xff9a2e, roughness: 0.2 });
  private readonly capMaterial = new MeshStandardMaterial({ color: 0xc79a4b, roughness: 0.35, metalness: 0.7 });
  private time = 0;

  public constructor(private readonly scene: Scene) {}

  public apply(payload: ItemStatePayload): void {
    if (!payload.available) {
      this.remove(payload.itemId);
      return;
    }
    if (this.items.has(payload.itemId)) {
      return;
    }
    const root = new Group();
    const glass = new Mesh(this.glassGeometry, this.glassMaterial);
    root.add(glass);
    for (const side of [-1, 1]) {
      const cap = new Mesh(this.capGeometry, this.capMaterial);
      cap.position.y = side * 0.12;
      root.add(cap);
    }
    root.rotation.set(Math.PI / 2, 0, 0.7);
    root.position.set(payload.localPosition.x, payload.localPosition.y + 0.06, payload.localPosition.z);
    root.visible = false;
    this.scene.add(root);
    this.items.set(payload.itemId, { root, sectionId: payload.sectionId });
  }

  public update(deltaSeconds: number, activeSectionId: string): void {
    this.time += deltaSeconds;
    this.glassMaterial.emissiveIntensity = 0.35 + 0.25 * Math.sin(this.time * 2.2);
    for (const item of this.items.values()) {
      item.root.visible = item.sectionId === activeSectionId;
    }
  }

  /** Finds the nearest item of the section within reach that the player looks at. */
  public findInView(sectionId: string, position: Vector3, viewDirection: Vector3): string | null {
    const viewLength = Math.hypot(viewDirection.x, viewDirection.z);
    let nearestId: string | null = null;
    let nearestDistance = ITEM_PICKUP_DISTANCE;
    for (const [id, item] of this.items) {
      const x = item.root.position.x - position.x;
      const z = item.root.position.z - position.z;
      const distance = Math.hypot(x, z);
      const facing = (x * viewDirection.x + z * viewDirection.z) / (distance * viewLength);
      if (item.sectionId === sectionId && distance < nearestDistance && (distance < 0.4 || facing > MIN_ITEM_FACING)) {
        nearestId = id;
        nearestDistance = distance;
      }
    }
    return nearestId;
  }

  public clear(): void {
    for (const id of [...this.items.keys()]) {
      this.remove(id);
    }
  }

  public dispose(): void {
    this.clear();
    this.glassGeometry.dispose();
    this.capGeometry.dispose();
    this.glassMaterial.dispose();
    this.capMaterial.dispose();
  }

  private remove(id: string): void {
    const item = this.items.get(id);
    if (item !== undefined) {
      this.scene.remove(item.root);
      this.items.delete(id);
    }
  }
}
