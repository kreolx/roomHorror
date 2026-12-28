import { Group } from "three";
import type { BufferGeometry, Scene, Vector3 } from "three";
import { ITEM_PICKUP_DISTANCE } from "../gameplay/movement";
import type { CrateStatePayload } from "../network/messages";
import { InteriorKit, age, hash, mergeStaticMeshes, pick } from "./InteriorKit";
import { findNearestInView } from "./viewTargets";

const WIDTH = 0.42;
const HEIGHT = 0.3;
const DEPTH = 0.34;
const CARD = 0.008;
const LABELS = ["ПОСУДА", "КНИГИ", "НЕ ТРОГАТЬ", "ВЕЩИ"];

interface CrateView {
  readonly root: Group;
  readonly closed: Group;
  readonly opened: Group;
  readonly sectionId: string;
  isOpened: boolean;
}

/** Cardboard boxes left behind by the tenants. An open lid shows that a box has already been searched. */
export class CrateViews {
  private readonly crates = new Map<string, CrateView>();
  private readonly kit = new InteriorKit();
  private readonly mergedGeometries: BufferGeometry[] = [];
  private readonly cardboard = this.kit.painted(paintCardboard, 0.95);
  private readonly tape = this.kit.matte(0x9a8354, 0.5);
  private readonly inside = this.kit.matte(0x120d08);
  private readonly labels = LABELS.map((text) => this.kit.decal((context, width, height) => {
    context.font = "700 40px Arial, sans-serif";
    context.textAlign = "center";
    context.textBaseline = "middle";
    context.fillStyle = "rgba(30, 24, 40, 0.8)";
    context.fillText(text, width / 2, height / 2, width - 8);
  }, 256, 64));
  private readonly closedTemplates = this.labels.map((_, index) => this.build(index, false));
  private readonly openedTemplates = this.labels.map((_, index) => this.build(index, true));

  public constructor(private readonly scene: Scene) {}

  public apply(payload: CrateStatePayload): void {
    let crate = this.crates.get(payload.crateId);
    if (crate === undefined) {
      const look = hash(payload.crateId);
      const root = new Group();
      const closed = pick(this.closedTemplates, look).clone();
      const opened = pick(this.openedTemplates, look).clone();
      root.add(closed, opened);
      const { x, y, z } = payload.localPosition;
      root.position.set(x, y, z);
      // The label faces the middle of the section, a bit askew.
      const facing = payload.sectionId.startsWith("corridor") ? (x < 0 ? Math.PI / 2 : -Math.PI / 2) : (z > 0 ? Math.PI : 0);
      root.rotation.y = facing + (((look >>> 5) % 11) - 5) * 0.05;
      root.visible = false;
      this.scene.add(root);
      crate = { root, closed, opened, sectionId: payload.sectionId, isOpened: false };
      this.crates.set(payload.crateId, crate);
    }
    crate.isOpened = payload.opened;
    crate.closed.visible = !payload.opened;
    crate.opened.visible = payload.opened;
  }

  /** Shows the boxes of one section only: all sections share the same coordinates. */
  public show(sectionId: string): void {
    for (const crate of this.crates.values()) {
      crate.root.visible = crate.sectionId === sectionId;
    }
  }

  public findInView(sectionId: string, position: Vector3, viewDirection: Vector3): string | null {
    return findNearestInView(
      [...this.crates]
        .filter(([, crate]) => crate.sectionId === sectionId && !crate.isOpened)
        .map(([id, crate]) => [id, crate.root.position] as const),
      position,
      viewDirection,
      ITEM_PICKUP_DISTANCE,
    );
  }

  public clear(): void {
    for (const crate of this.crates.values()) {
      this.scene.remove(crate.root);
    }
    this.crates.clear();
  }

  public dispose(): void {
    this.clear();
    for (const geometry of this.mergedGeometries) {
      geometry.dispose();
    }
    this.kit.dispose();
  }

  private build(labelIndex: number, isOpened: boolean): Group {
    const box = new Group();
    for (const side of [-1, 1]) {
      this.kit.box(box, [CARD, HEIGHT, DEPTH], [side * (WIDTH / 2), HEIGHT / 2, 0], this.cardboard);
      this.kit.box(box, [WIDTH, HEIGHT, CARD], [0, HEIGHT / 2, side * (DEPTH / 2)], this.cardboard);
      // Two long flaps meet in the middle of the lid; an open box has all of them hanging outwards.
      const flap = new Group();
      flap.position.set(0, HEIGHT, side * (DEPTH / 2));
      flap.rotation.x = isOpened ? side * 2.1 : 0;
      this.kit.box(flap, [WIDTH, CARD, DEPTH / 2], [0, 0, -side * (DEPTH / 4)], this.cardboard);
      box.add(flap);
      if (isOpened) {
        const end = new Group();
        end.position.set(side * (WIDTH / 2), HEIGHT, 0);
        end.rotation.z = -side * 2.3;
        this.kit.box(end, [DEPTH / 2, CARD, DEPTH], [-side * (DEPTH / 4), 0, 0], this.cardboard);
        box.add(end);
      }
    }
    if (isOpened) {
      this.kit.box(box, [WIDTH - CARD, CARD, DEPTH - CARD], [0, 0.03, 0], this.inside, false);
    } else {
      this.kit.box(box, [WIDTH + 0.004, 0.003, 0.05], [0, HEIGHT + CARD / 2 + 0.001, 0], this.tape, false);
      for (const side of [-1, 1]) {
        this.kit.box(box, [0.003, 0.09, 0.05], [side * (WIDTH / 2 + CARD / 2 + 0.001), HEIGHT - 0.04, 0], this.tape, false);
      }
    }
    this.kit.plane(box, 0.3, 0.075, [0, 0.14, DEPTH / 2 + CARD / 2 + 0.002], pick(this.labels, labelIndex));
    this.mergedGeometries.push(...mergeStaticMeshes(box));
    return box;
  }
}

function paintCardboard(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.fillStyle = "#7d6242";
  context.fillRect(0, 0, width, height);
  for (let line = 0; line < width; line += 4) {
    context.fillStyle = `rgba(40, 26, 12, ${0.05 + Math.random() * 0.07})`;
    context.fillRect(line, 0, 1, height);
  }
  age(context, width, height, 0.3);
}
