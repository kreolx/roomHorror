import { BoxGeometry, CylinderGeometry, Group, Mesh, MeshBasicMaterial, MeshStandardMaterial, PointLight } from "three";
import type { BufferGeometry, Material } from "three";
import { InteriorKit, age, hash, mergeStaticMeshes, pick } from "./InteriorKit";
import type { Painter, Position, Size } from "./InteriorKit";

const HALF = 2.5;
const HEIGHT = 2.6;
const WALL = 0.18;
const DOOR_WIDTH = 1.35;
const DOOR_HEIGHT = 2.35;
const WINDOW = { width: 1.5, bottom: 0.95, top: 2.2 };
/**
 * A room in a 1970s Soviet panel block. The furniture footprint matches the obstacles in gameplay/movement.ts and
 * server SectionGeometry; the details are only decoration.
 */
export class ApartmentInterior {
  private readonly kit = new InteriorKit();
  private readonly wallpapers: Material[];
  private readonly rugs: Material[];
  private readonly parquet = this.kit.painted(paintParquet, 0.75);
  private readonly wood = this.kit.painted(paintVeneer(0x5d4430), 0.38);
  private readonly oilcloth = this.kit.painted(paintOilcloth, 0.5);
  private readonly night = this.kit.own(new MeshBasicMaterial({ map: this.kit.texture(paintNight) }));
  private readonly whitewash = this.kit.matte(0x8b887c);
  private readonly paint = this.kit.matte(0x9c998a);
  private readonly darkWood = this.kit.matte(0x3d2e23, 0.7);
  private readonly plywood = this.kit.matte(0x7a5a35, 0.75);
  private readonly upholstery = this.kit.matte(0x5a5a48);
  private readonly metal = this.kit.own(new MeshStandardMaterial({ color: 0x77786f, roughness: 0.5, metalness: 0.6 }));
  private readonly glass = this.kit.own(new MeshStandardMaterial({ color: 0x59636a, roughness: 0.15, transparent: true, opacity: 0.35 }));
  private readonly tulle = this.kit.own(new MeshStandardMaterial({ color: 0x9b978a, roughness: 1, transparent: true, opacity: 0.55 }));
  private readonly curtain = this.kit.matte(0x57493c);
  private readonly shade = this.kit.own(new MeshStandardMaterial({ color: 0xd8b98a, emissive: 0xd98b3e, emissiveIntensity: 0.9 }));
  private readonly crystal = this.kit.own(new MeshStandardMaterial({ color: 0xb8c0bd, roughness: 0.1, metalness: 0.2 }));

  public constructor() {
    this.wallpapers = [
      paintWallpaper("#85826f", "#6c6957"),
      paintWallpaper("#768078", "#5f6a62"),
      paintWallpaper("#857a70", "#6b6058"),
    ].map((painter) => this.kit.painted(painter, 1));
    this.rugs = [paintRug("#5a2a26", "#8a7a5c", "#2a2728"), paintRug("#46382f", "#74473b", "#837a62")]
      .map((painter) => this.kit.painted(painter, 1));
  }

  /** Fills the group. The same section always looks the same. */
  public build(group: Group, sectionId: string): { lamps: PointLight[]; geometries: BufferGeometry[] } {
    const variant = hash(sectionId);
    this.addShell(group, pick(this.wallpapers, variant));
    this.addWindow(group);
    this.addKitchenTable(group);
    this.addWardrobe(group, [-1.75, 0, 2.13], 0);
    this.addWardrobe(group, [-2.13, 0, -1.7], Math.PI / 2);
    this.addSideboard(group);
    this.addSofa(group);

    const floorRug = this.rug(pick(this.rugs, variant >>> 4), [2.3, 0.02, 1.7]);
    floorRug.position.set(0, 0.012, 0.2);
    floorRug.rotation.y = (((variant >>> 8) % 9) - 4) * 0.02;
    group.add(floorRug);
    // A carpet on the wall above the sofa.
    const wallRug = this.rug(pick(this.rugs, (variant >>> 4) + 1), [1.15, 0.02, 1.5]);
    wallRug.rotation.z = Math.PI / 2; // The pattern turns from the ceiling into the room.
    wallRug.position.set(HALF - WALL / 2 - 0.015, 1.62, -1.6);
    group.add(wallRug);
    this.addChandelier(group);
    const geometries = mergeStaticMeshes(group);
    return { lamps: this.addLights(group), geometries };
  }

  public dispose(): void {
    this.kit.dispose();
  }

  private addShell(group: Group, wallpaper: Material): void {
    this.kit.box(group, [HALF * 2, 0.18, HALF * 2], [0, -0.09, 0], this.parquet, false);
    this.kit.box(group, [HALF * 2, 0.12, HALF * 2], [0, HEIGHT + 0.06, 0], this.whitewash, false);

    const side = HALF - DOOR_WIDTH / 2;
    const middle = DOOR_WIDTH / 2 + side / 2;
    const lintel = HEIGHT - DOOR_HEIGHT;
    for (const direction of [-1, 1]) {
      const x = direction * HALF;
      for (const end of [-1, 1]) {
        this.kit.box(group, [WALL, HEIGHT, side], [x, HEIGHT / 2, end * middle], wallpaper);
        this.kit.box(group, [0.03, 0.09, side], [x - direction * 0.105, 0.045, end * middle], this.darkWood);
      }
      this.kit.box(group, [WALL, lintel, DOOR_WIDTH], [x, DOOR_HEIGHT + lintel / 2, 0], wallpaper);
      this.kit.box(group, [side, HEIGHT, WALL], [direction * middle, HEIGHT / 2, HALF], wallpaper);
      this.kit.box(group, [side, 0.09, 0.03], [direction * middle, 0.045, HALF - 0.105], this.darkWood);

      const pier = HALF - WINDOW.width / 2;
      this.kit.box(group, [pier, HEIGHT, WALL], [direction * (WINDOW.width / 2 + pier / 2), HEIGHT / 2, -HALF], wallpaper);
    }
    this.kit.box(group, [DOOR_WIDTH, lintel, WALL], [0, DOOR_HEIGHT + lintel / 2, HALF], wallpaper);
    this.kit.box(group, [WINDOW.width, WINDOW.bottom, WALL], [0, WINDOW.bottom / 2, -HALF], wallpaper);
    this.kit.box(group, [WINDOW.width, HEIGHT - WINDOW.top, WALL], [0, (HEIGHT + WINDOW.top) / 2, -HALF], wallpaper);
  }

  private addWindow(group: Group): void {
    const height = WINDOW.top - WINDOW.bottom;
    const y = (WINDOW.top + WINDOW.bottom) / 2;
    const z = -HALF;
    const view = this.kit.box(group, [3.2, 2.4, 0.02], [0, y, z - 0.7], this.night, false);
    view.receiveShadow = false;
    this.kit.box(group, [WINDOW.width, height, 0.01], [0, y, z - 0.03], this.glass, false);
    for (const x of [-WINDOW.width / 2 + 0.03, 0.22, WINDOW.width / 2 - 0.03]) {
      this.kit.box(group, [0.06, height, 0.07], [x, y, z], this.paint);
    }
    for (const barY of [WINDOW.bottom + 0.03, WINDOW.top - 0.03]) {
      this.kit.box(group, [WINDOW.width, 0.06, 0.07], [0, barY, z], this.paint);
    }
    // The small ventilation pane of every Soviet window.
    this.kit.box(group, [WINDOW.width / 2 - 0.22, 0.05, 0.07], [0.48, WINDOW.top - 0.42, z], this.paint);
    this.kit.box(group, [WINDOW.width + 0.2, 0.05, 0.3], [0, WINDOW.bottom, z + 0.15], this.paint);

    this.kit.box(group, [2.3, 0.05, 0.05], [0, 2.42, z + 0.17], this.darkWood);
    for (const direction of [-1, 1]) {
      this.kit.box(group, [0.42, 1.42, 0.015], [direction * 0.5, 1.7, z + 0.13], this.tulle, false);
      for (let fold = 0; fold < 4; fold += 1) {
        const curtain = this.kit.box(group, [0.1, 1.75, 0.07], [direction * (0.8 + fold * 0.085), 1.53, z + 0.17], this.curtain);
        curtain.rotation.y = fold % 2 === 0 ? 0.35 : -0.35;
      }
    }
    for (let section = 0; section < 8; section += 1) {
      this.kit.box(group, [0.07, 0.5, 0.1], [-0.35 + section * 0.1, 0.42, z + 0.16], this.paint);
    }
  }

  private addKitchenTable(group: Group): void {
    this.kit.box(group, [1.0, 0.03, 0.72], [0, 0.735, -1.98], this.oilcloth);
    this.kit.box(group, [0.92, 0.09, 0.64], [0, 0.675, -1.98], this.plywood);
    for (const x of [-0.42, 0.42]) {
      for (const z of [-2.27, -1.69]) {
        this.kit.box(group, [0.05, 0.64, 0.05], [x, 0.32, z], this.darkWood);
      }
    }
    // A faceted glass and a saucer nobody has cleared away.
    this.kit.cylinder(group, 0.035, 0.11, [-0.22, 0.805, -1.9], this.crystal);
    this.kit.cylinder(group, 0.09, 0.012, [-0.05, 0.757, -2.08], this.paint);
    this.addChair(group, -0.8, Math.PI / 2 + 0.12);
    this.addChair(group, 0.8, -Math.PI / 2 - 0.3);
  }

  private addChair(group: Group, x: number, yaw: number): void {
    const chair = new Group();
    chair.position.set(x, 0, -1.95);
    chair.rotation.y = yaw;
    this.kit.box(chair, [0.38, 0.035, 0.38], [0, 0.45, 0], this.plywood);
    this.kit.box(chair, [0.36, 0.2, 0.025], [0, 0.82, -0.18], this.plywood);
    for (const legX of [-0.16, 0.16]) {
      this.kit.box(chair, [0.03, 0.92, 0.03], [legX, 0.46, -0.17], this.darkWood);
      this.kit.box(chair, [0.03, 0.44, 0.03], [legX, 0.22, 0.16], this.darkWood);
    }
    group.add(chair);
  }

  private addWardrobe(group: Group, position: Position, yaw: number): void {
    const wardrobe = new Group();
    wardrobe.position.set(...position);
    wardrobe.rotation.y = yaw === 0 ? Math.PI : yaw;
    this.kit.box(wardrobe, [1.18, 1.95, 0.5], [0, 1.03, 0], this.wood);
    this.kit.box(wardrobe, [1.1, 0.07, 0.44], [0, 0.035, 0], this.darkWood);
    this.kit.box(wardrobe, [1.22, 0.04, 0.54], [0, 2.02, 0], this.darkWood);
    // One door never closes completely.
    this.kit.box(wardrobe, [0.56, 1.84, 0.02], [-0.29, 1.03, 0.262], this.wood);
    const ajar = new Group();
    ajar.position.set(0.57, 1.03, 0.255);
    ajar.rotation.y = -0.13;
    this.kit.box(ajar, [0.56, 1.84, 0.02], [-0.28, 0, 0.01], this.wood);
    this.kit.box(ajar, [0.02, 0.12, 0.03], [-0.52, 0, 0.03], this.metal);
    wardrobe.add(ajar);
    this.kit.box(wardrobe, [0.02, 0.12, 0.03], [-0.05, 1.03, 0.285], this.metal);
    this.kit.box(wardrobe, [0.55, 0.22, 0.36], [0.15, 2.15, 0], this.curtain); // an old suitcase on top
    group.add(wardrobe);
  }

  private addSideboard(group: Group): void {
    const z = 2.18;
    this.kit.box(group, [1.1, 0.8, 0.42], [1.7, 0.47, z], this.wood);
    this.kit.box(group, [1.14, 0.03, 0.45], [1.7, 0.885, z], this.darkWood);
    for (const x of [1.2, 2.2]) {
      this.kit.box(group, [0.05, 0.1, 0.35], [x, 0.05, z], this.darkWood);
    }
    for (const x of [1.44, 1.96]) {
      this.kit.box(group, [0.48, 0.66, 0.015], [x, 0.48, z - 0.217], this.wood);
      this.kit.box(group, [0.1, 0.02, 0.03], [x, 0.7, z - 0.235], this.metal);
    }
    this.kit.cylinder(group, 0.05, 0.2, [1.3, 1.0, z + 0.05], this.crystal);
    this.kit.cylinder(group, 0.035, 0.09, [2.05, 0.945, z + 0.08], this.crystal);
    this.kit.cylinder(group, 0.035, 0.09, [2.15, 0.945, z + 0.02], this.crystal);
    // A wired radio, always plugged in.
    this.kit.box(group, [0.3, 0.19, 0.08], [1.7, 1.55, HALF - 0.14], this.paint);
    this.kit.box(group, [0.22, 0.12, 0.01], [1.68, 1.56, HALF - 0.185], this.darkWood);
  }

  private addSofa(group: Group): void {
    const z = -1.6;
    this.kit.box(group, [0.72, 0.26, 1.5], [2.04, 0.3, z], this.upholstery);
    this.kit.box(group, [0.16, 0.5, 1.5], [2.32, 0.65, z], this.upholstery);
    for (const end of [-1, 1]) {
      this.kit.box(group, [0.72, 0.5, 0.07], [2.04, 0.33, z + end * 0.74], this.darkWood);
    }
  }

  private addChandelier(group: Group): void {
    this.kit.cylinder(group, 0.07, 0.04, [0, HEIGHT - 0.02, 0], this.metal);
    this.kit.cylinder(group, 0.012, 0.32, [0, HEIGHT - 0.18, 0], this.metal);
    for (let index = 0; index < 3; index += 1) {
      const angle = (index * Math.PI * 2) / 3 + 0.4;
      const x = Math.cos(angle) * 0.2;
      const z = Math.sin(angle) * 0.2;
      const arm = this.kit.box(group, [0.2, 0.015, 0.015], [x / 2, HEIGHT - 0.33, z / 2], this.metal, false);
      arm.rotation.y = -angle;
      const shade = new Mesh(this.kit.geometry("shade", () => new CylinderGeometry(0.045, 0.085, 0.13, 10, 1, true)), this.shade);
      shade.position.set(x, HEIGHT - 0.38, z);
      group.add(shade);
    }
  }

  private addLights(group: Group): PointLight[] {
    const chandelier = new PointLight(0xe9d2ac, 7.5, 8, 1.7);
    chandelier.position.set(0, HEIGHT - 0.5, 0);
    chandelier.castShadow = true;
    chandelier.shadow.mapSize.set(512, 512);
    chandelier.shadow.camera.near = 0.15;
    chandelier.shadow.bias = -0.004;
    // Six pictures of the room per frame are too expensive for furniture that never moves: SectionManager asks
    // for new shadows only when something does.
    chandelier.shadow.autoUpdate = false;
    chandelier.shadow.needsUpdate = true;
    const street = new PointLight(0x8b9aa6, 1.6, 4, 1.6);
    street.position.set(0, 1.75, -HALF + 0.35);
    group.add(chandelier, street);
    return [chandelier];
  }

  private rug(material: Material, size: Size): Mesh {
    // The whole pattern once, instead of repeating tiles.
    const mesh = new Mesh(this.kit.geometry(`rug:${size.join()}`, () => new BoxGeometry(...size)), material);
    mesh.receiveShadow = true;
    return mesh;
  }

}

function paintWallpaper(base: string, pattern: string): Painter {
  return (context, size) => {
    context.fillStyle = base;
    context.fillRect(0, 0, size, size);
    context.fillStyle = pattern;
    const step = size / 4;
    for (let column = 0; column < 4; column += 1) {
      context.fillRect(column * step, 0, 2, size);
      for (let row = 0; row < 4; row += 1) {
        const x = (column + 0.5) * step;
        const y = (row + (column % 2 === 0 ? 0.25 : 0.75)) * step;
        for (let petal = 0; petal < 5; petal += 1) {
          const angle = (petal * Math.PI * 2) / 5;
          context.beginPath();
          context.ellipse(x + Math.cos(angle) * 8, y + Math.sin(angle) * 8, 7, 4, angle, 0, Math.PI * 2);
          context.fill();
        }
        context.fillRect(x - 1, y + 10, 2, 16);
      }
    }
    age(context, size, size, 0.22);
  };
}

function paintParquet(context: CanvasRenderingContext2D, size: number): void {
  // Straight blocks turned square by square, as in cheap flats.
  const cell = size / 4;
  for (let column = 0; column < 4; column += 1) {
    for (let row = 0; row < 4; row += 1) {
      for (let plank = 0; plank < 4; plank += 1) {
        const tone = 52 + Math.random() * 22;
        context.fillStyle = `rgb(${tone * 1.5}, ${tone * 1.2}, ${tone * 0.9})`;
        const offset = (plank * cell) / 4;
        if ((column + row) % 2 === 0) {
          context.fillRect(column * cell, row * cell + offset, cell - 1, cell / 4 - 1);
        } else {
          context.fillRect(column * cell + offset, row * cell, cell / 4 - 1, cell - 1);
        }
      }
    }
  }
  age(context, size, size, 0.35);
}

function paintVeneer(color: number): Painter {
  return (context, size) => {
    context.fillStyle = `#${color.toString(16).padStart(6, "0")}`;
    context.fillRect(0, 0, size, size);
    for (let x = 0; x < size; x += 2) {
      context.fillStyle = `rgba(${Math.random() < 0.5 ? "10, 4, 0" : "150, 90, 45"}, ${Math.random() * 0.22})`;
      context.fillRect(x, 0, 1 + Math.random() * 2, size);
    }
    age(context, size, size, 0.12);
  };
}

function paintOilcloth(context: CanvasRenderingContext2D, size: number): void {
  context.fillStyle = "#8f8a76";
  context.fillRect(0, 0, size, size);
  context.fillStyle = "rgba(94, 32, 26, 0.55)";
  for (let index = 0; index < 8; index += 2) {
    context.fillRect((index * size) / 8, 0, size / 8, size);
    context.fillRect(0, (index * size) / 8, size, size / 8);
  }
  age(context, size, size, 0.4);
}

function paintRug(base: string, ornament: string, border: string): Painter {
  return (context, size) => {
    context.fillStyle = border;
    context.fillRect(0, 0, size, size);
    context.fillStyle = ornament;
    context.fillRect(12, 12, size - 24, size - 24);
    context.fillStyle = base;
    context.fillRect(18, 18, size - 36, size - 36);
    const diamond = (x: number, y: number, radius: number, color: string): void => {
      context.fillStyle = color;
      context.beginPath();
      context.moveTo(x, y - radius);
      context.lineTo(x + radius, y);
      context.lineTo(x, y + radius);
      context.lineTo(x - radius, y);
      context.fill();
    };
    for (const [radius, color] of [[86, ornament], [78, border], [58, ornament], [50, base], [24, ornament], [12, border]] as const) {
      diamond(size / 2, size / 2, radius, color);
    }
    for (let index = 0; index < 8; index += 1) {
      const along = 32 + index * 27.4;
      for (const across of [32, size - 32]) {
        diamond(along, across, 9, ornament);
        diamond(across, along, 9, ornament);
      }
    }
    age(context, size, size, 0.45);
  };
}

function paintNight(context: CanvasRenderingContext2D, size: number): void {
  const sky = context.createLinearGradient(0, 0, 0, size);
  sky.addColorStop(0, "#0b0f14");
  sky.addColorStop(1, "#1b2023");
  context.fillStyle = sky;
  context.fillRect(0, 0, size, size);
  // The same block across the yard, almost all of it dark.
  context.fillStyle = "#0d0f10";
  context.fillRect(0, size * 0.34, size, size * 0.66);
  for (let column = 0; column < 11; column += 1) {
    for (let row = 0; row < 6; row += 1) {
      const isLit = (column === 3 && row === 1) || (column === 8 && row === 3);
      context.fillStyle = isLit ? "#7d5a26" : "#15191b";
      context.fillRect(8 + column * 23, size * 0.39 + row * 25, 13, 14);
    }
  }
}
