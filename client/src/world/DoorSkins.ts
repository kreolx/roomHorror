import { Group, MeshStandardMaterial } from "three";
import type { BufferGeometry } from "three";
import { InteriorKit, age, mergeStaticMeshes, pick } from "./InteriorKit";
import type { Painter } from "./InteriorKit";

export const DOOR_LEAF = { width: 1.27, height: 2.31, thickness: 0.07 };

/**
 * Looks of door leaves. A leaf starts at its hinge and extends along +Z; +X is the side the player sees.
 * Every look is built and merged once and then cloned, so doors share geometry and materials.
 */
export class DoorSkins {
  private readonly kit = new InteriorKit();
  private readonly mergedGeometries: BufferGeometry[] = [];
  private readonly brass = this.kit.own(new MeshStandardMaterial({ color: 0x8a7443, roughness: 0.4, metalness: 0.65 }));
  private readonly plate = this.kit.matte(0x2c3a52, 0.4);
  private readonly dark = this.kit.matte(0x090908);
  private readonly digits = Array.from({ length: 10 }, (_, digit) => this.kit.decal(paintPlateDigit(digit), 48, 64, 0xc9c0a0));
  private readonly padded = ["#50321f", "#383532", "#542b29", "#3a4534", "#5a4730"].map((color) => this.createPadded(color));
  private readonly room = this.createRoomDoor();

  /** The entrance of a flat: padded leatherette, a peephole and a number. */
  public createEntrance(flatNumber: number, variant: number): Group {
    const leaf = pick(this.padded, variant).clone();
    const text = String(flatNumber);
    [...text].forEach((digit, index) => {
      const offset = (index - (text.length - 1) / 2) * 0.05;
      const plane = this.kit.plane(
        leaf,
        0.05,
        0.075,
        [DOOR_LEAF.thickness / 2 + 0.034, 1.78, DOOR_LEAF.width / 2 - offset],
        pick(this.digits, Number(digit)),
      );
      plane.rotation.y = Math.PI / 2;
    });
    return leaf;
  }

  /** A door as it looks from inside a flat: many layers of white paint. */
  public createRoomSide(): Group {
    return this.room.clone();
  }

  public dispose(): void {
    for (const geometry of this.mergedGeometries) {
      geometry.dispose();
    }
    this.kit.dispose();
  }

  private createPadded(color: string): Group {
    const { width, height, thickness } = DOOR_LEAF;
    const leaf = new Group();
    this.kit.box(leaf, [thickness, height, width], [0, height / 2, width / 2], this.dark);
    // Its own texture coordinates cover the whole door with a single picture.
    const quilt = this.kit.plane(
      leaf, width - 0.04, height - 0.05, [thickness / 2 + 0.006, height / 2, width / 2],
      this.kit.painted(paintQuilt(color), 0.5),
    );
    quilt.rotation.y = Math.PI / 2;
    this.kit.box(leaf, [0.012, 0.1, 0.22], [thickness / 2 + 0.024, 1.78, width / 2], this.plate, false);
    this.kit.cylinder(leaf, 0.016, 0.03, [thickness / 2 + 0.015, 1.55, width / 2], this.brass).rotation.z = Math.PI / 2;
    this.addHandle(leaf);
    return this.merge(leaf);
  }

  private createRoomDoor(): Group {
    const { width, height, thickness } = DOOR_LEAF;
    const paint = this.kit.painted(paintOldWhite, 0.6);
    const leaf = new Group();
    this.kit.box(leaf, [thickness, height, width], [0, height / 2, width / 2], paint);
    for (const [y, panelHeight] of [[0.55, 0.75], [1.6, 1.05]] as const) {
      for (const side of [-1, 1]) {
        this.kit.box(leaf, [0.02, panelHeight, 0.03], [thickness / 2, y, width / 2 + side * 0.44], paint, false);
        this.kit.box(leaf, [0.02, 0.03, 0.88], [thickness / 2, y + (side * panelHeight) / 2, width / 2], paint, false);
      }
    }
    this.addHandle(leaf);
    return this.merge(leaf);
  }

  private addHandle(leaf: Group): void {
    const x = DOOR_LEAF.thickness / 2;
    const z = DOOR_LEAF.width - 0.11;
    this.kit.box(leaf, [0.012, 0.2, 0.05], [x + 0.012, 1.05, z], this.brass, false);
    this.kit.box(leaf, [0.05, 0.02, 0.02], [x + 0.035, 1.09, z], this.brass, false);
    this.kit.box(leaf, [0.02, 0.022, 0.13], [x + 0.06, 1.09, z - 0.05], this.brass, false);
    this.kit.box(leaf, [0.004, 0.03, 0.012], [x + 0.02, 1.0, z], this.dark, false);
  }

  private merge(leaf: Group): Group {
    this.mergedGeometries.push(...mergeStaticMeshes(leaf));
    return leaf;
  }
}

function paintQuilt(color: string): Painter {
  return (context, width, height) => {
    context.fillStyle = color;
    context.fillRect(0, 0, width, height);
    const columns = 5;
    const rows = 9;
    const stepX = width / columns;
    const stepY = height / rows;
    context.lineWidth = 2;
    for (let row = -1; row <= rows; row += 1) {
      for (let column = -1; column <= columns; column += 1) {
        const x = (column + 0.5) * stepX;
        const y = (row + 0.5) * stepY;
        const light = context.createRadialGradient(x, y, 1, x, y, stepX * 0.5);
        light.addColorStop(0, "rgba(200, 180, 150, 0.16)");
        light.addColorStop(1, "rgba(0, 0, 0, 0)");
        context.fillStyle = light;
        context.fillRect(x - stepX / 2, y - stepY / 2, stepX, stepY);
        context.strokeStyle = "rgba(0, 0, 0, 0.55)";
        context.beginPath();
        context.moveTo(x, y - stepY / 2);
        context.lineTo(x + stepX / 2, y);
        context.lineTo(x, y + stepY / 2);
        context.lineTo(x - stepX / 2, y);
        context.closePath();
        context.stroke();
      }
    }
    context.fillStyle = "#a08a55";
    for (let row = 0; row <= rows; row += 1) {
      for (let column = 0; column <= columns; column += 1) {
        for (const shift of [0, 0.5]) {
          context.beginPath();
          context.arc((column + shift) * stepX, (row + 0.5 - shift) * stepY, 2, 0, Math.PI * 2);
          context.fill();
        }
      }
    }
    age(context, width, height, 0.3);
  };
}

function paintOldWhite(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.fillStyle = "#8b887a";
  context.fillRect(0, 0, width, height);
  for (let stroke = 0; stroke < 60; stroke += 1) {
    context.fillStyle = `rgba(${Math.random() < 0.5 ? "50, 45, 34" : "170, 166, 150"}, ${Math.random() * 0.12})`;
    context.fillRect(Math.random() * width, 0, 1 + Math.random() * 4, height);
  }
  age(context, width, height, 0.35);
}

function paintPlateDigit(digit: number): Painter {
  return (context, width, height) => {
    context.font = "700 58px Arial, sans-serif";
    context.textAlign = "center";
    context.textBaseline = "middle";
    context.fillStyle = "#ffffff";
    context.fillText(String(digit), width / 2, height / 2 + 4, width);
  };
}
