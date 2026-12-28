import { Group, MeshBasicMaterial, MeshStandardMaterial, PointLight, TorusGeometry } from "three";
import type { BufferGeometry, Material } from "three";
import { HumanBody } from "../gameplay/HumanBody";
import { ElevatorDoorSkins } from "./ElevatorDoors";
import type { ElevatorDoors } from "./ElevatorDoors";
import { InteriorKit, age, hash, mergeStaticMeshes, pick } from "./InteriorKit";
import type { Painter } from "./InteriorKit";

const LENGTH = 34;
const HALF_WIDTH = 2;
const HEIGHT = 2.75;
const WALL = 0.18;
/** Inner surface of a side wall. */
const FACE = HALF_WIDTH - WALL / 2;
const PAINT_HEIGHT = 1.45;
const DOOR_WIDTH = 1.35;
const DOOR_HEIGHT = 2.35;
const DOORS_PER_SIDE = 10;
const DOOR_SPACING = 3;
/** The hatch of the trader in the right wall by the elevator (Trader.Position on the server). */
const HATCH = { start: -16.2, end: -14.8, bottom: 0.95, top: 2.05, depth: 1.1 };
const LAMPS = [12, 4, -4, -12] as const;
/** The last sentences are for those who read walls. */
const SCRIBBLES = ["Витя + Оля", "Здесь был Коля", "Спартак", "Не открывай, если стучат", "Оно видит свет", "Там был другой этаж"];

export interface CorridorParts {
  readonly lamps: PointLight[];
  readonly geometries: BufferGeometry[];
  readonly elevatorDoors: ElevatorDoors;
}

/**
 * The landing of a Soviet panel block: oil paint up to the shoulder, whitewash above it, a tiled floor and an old
 * elevator. Everything stays within 0.3 m of the walls, where players cannot walk, so it needs no collision.
 */
export class CorridorInterior {
  private readonly kit = new InteriorKit();
  private readonly paints = [
    this.kit.painted(paintOilPaint("#41564c", "#8d8b7c"), 0.55),
    this.kit.painted(paintOilPaint("#3d4f5c", "#8f8c7e"), 0.55),
    this.kit.painted(paintOilPaint("#5a4a3c", "#938d7c"), 0.55),
  ];
  private readonly whitewash = this.kit.painted(paintWhitewash, 1);
  private readonly tiles = this.kit.painted(paintFloorTiles, 0.7);
  private readonly laminate = this.kit.painted(paintLaminate, 0.45);
  private readonly stripe = this.kit.matte(0x27302b);
  private readonly frame = this.kit.matte(0x3a2f27, 0.7);
  private readonly pipe = this.kit.matte(0x6d7068, 0.7);
  private readonly cabinet = this.kit.matte(0x747b74, 0.7);
  private readonly mailbox = this.kit.matte(0x34495a, 0.6);
  private readonly dark = this.kit.matte(0x0c0c0b);
  private readonly paper = this.kit.matte(0xa39c86);
  private readonly rubber = this.kit.matte(0x1b1a18);
  private readonly woodwork = this.kit.matte(0x5f4a34, 0.8);
  private readonly mat = this.kit.matte(0x3c352c);
  private readonly steel = this.kit.own(new MeshStandardMaterial({ color: 0x6f716b, roughness: 0.45, metalness: 0.6 }));
  private readonly redLamp = this.kit.own(new MeshBasicMaterial({ color: 0x9c2416 }));
  private readonly bulb = this.kit.own(new MeshBasicMaterial({ color: 0xffe9b5 }));
  private readonly deadBulb = this.kit.matte(0x4b4a42, 0.3);
  private readonly exitSign = this.kit.own(new MeshBasicMaterial({ map: this.kit.texture(paintExitSign, 256, 80) }));
  private readonly elevatorDoors = new ElevatorDoorSkins(this.kit, this.laminate, this.steel, this.rubber);
  private readonly traderSign = this.kit.decal(paintTraderSign, 512, 128);
  /** The kiosk glows by itself: one more lamp would rebuild the shaders of every corridor. */
  private readonly kioskWood = glowing(this.kit.painted(paintLaminate, 0.6), 0x5a3d1c);
  private readonly kioskWall = glowing(this.kit.painted(paintWhitewash, 1), 0x3a2c16);
  private readonly glass = this.kit.own(new MeshStandardMaterial({ color: 0x5d7f86, roughness: 0.15 }));
  private readonly scribbles = SCRIBBLES.map((text) => this.kit.decal(paintScribble(text), 512, 96));
  /** Scratched through the dark laminate down to the pale board. */
  private readonly cabinScratch = this.kit.decal(paintScribble(SCRIBBLES[5]!, "rgba(214, 186, 142, 0.9)"), 512, 96);
  private readonly digits = Array.from({ length: 10 }, (_, digit) => this.kit.decal(paintDigit(digit), 64, 96, 0xa8362a));
  private readonly floorWord = this.kit.decal(paintFloorWord, 256, 96, 0xa8362a);

  /** Fills the group. The floor is only decoration here: it is painted on the wall by the elevator. */
  public build(group: Group, sectionId: string, floor: number | null, hasStreetExit: boolean, hasTrader: boolean): CorridorParts {
    const variant = hash(sectionId);
    this.addShell(group, pick(this.paints, variant), hasTrader);
    if (hasTrader) {
      this.addHatch(group);
    }
    this.addPipes(group);
    this.addElevator(group, floor);
    this.addFarEnd(group, hasStreetExit);
    this.addClutter(group, variant);
    // The last lamp, by the elevator, always works: the floor number has to be readable.
    const brokenLamp = (variant >>> 5) % (LAMPS.length - 1);
    LAMPS.forEach((z, index) => this.addLampBody(group, z, index !== brokenLamp));

    const geometries = mergeStaticMeshes(group);
    if (hasTrader) {
      const trader = new HumanBody("trader");
      trader.root.position.set(HALF_WIDTH + 0.72, 0, (HATCH.start + HATCH.end) / 2);
      trader.root.rotation.y = Math.PI / 2;
      trader.update(1, 0, 0);
      group.add(trader.root);
      geometries.push(...trader.geometries);
    }
    const lamps = LAMPS.map((z, index) => {
      const lamp = new PointLight(0xe6d3a0, index === brokenLamp ? 0.5 : 7.5, 11, 1.8);
      lamp.position.set(0, HEIGHT - 0.32, z);
      return lamp;
    });
    const cabinLamp = new PointLight(0xc9d0b4, 6, 6, 1.7);
    cabinLamp.position.set(0, 2.4, -18);
    lamps.push(cabinLamp);
    if (hasStreetExit) {
      const signLight = new PointLight(0x4fc97c, 2.6, 5, 1.6);
      signLight.position.set(0, 2.3, LENGTH / 2 - 0.9);
      lamps.push(signLight);
    }
    const elevatorDoors = this.elevatorDoors.create(-LENGTH / 2);
    group.add(...lamps, elevatorDoors.root);
    return { lamps, geometries, elevatorDoors };
  }

  public dispose(): void {
    this.elevatorDoors.dispose();
    this.kit.dispose();
  }

  private addShell(group: Group, paint: Material, hasTrader: boolean): void {
    this.kit.box(group, [HALF_WIDTH * 2, 0.18, LENGTH], [0, -0.09, 0], this.tiles, false);
    this.kit.box(group, [HALF_WIDTH * 2, 0.12, LENGTH], [0, HEIGHT + 0.06, 0], this.whitewash, false);
    for (const side of [-1, 1]) {
      let start = -LENGTH / 2;
      for (let index = 0; index < DOORS_PER_SIDE; index += 1) {
        const door = doorZ(index);
        const end = door - DOOR_WIDTH / 2;
        if (hasTrader && side === 1 && index === 0) {
          this.addWallPart(group, paint, side, start, HATCH.start);
          this.addWallPart(group, paint, side, HATCH.end, end);
        } else {
          this.addWallPart(group, paint, side, start, end);
        }
        this.addDoorSurround(group, side, door);
        start = door + DOOR_WIDTH / 2;
      }
      this.addWallPart(group, paint, side, start, LENGTH / 2);
    }
  }

  private addWallPart(group: Group, paint: Material, side: number, start: number, end: number): void {
    const x = side * HALF_WIDTH;
    const length = end - start;
    const z = (start + end) / 2;
    const upper = HEIGHT - PAINT_HEIGHT;
    this.kit.box(group, [WALL, PAINT_HEIGHT, length], [x, PAINT_HEIGHT / 2, z], paint, false);
    this.kit.box(group, [WALL, upper, length], [x, PAINT_HEIGHT + upper / 2, z], this.whitewash, false);
    this.kit.box(group, [0.01, 0.035, length], [side * (FACE - 0.003), PAINT_HEIGHT, z], this.stripe, false);
    this.kit.box(group, [0.02, 0.12, length], [side * (FACE - 0.008), 0.06, z], this.stripe, false);
  }

  /** A kitchen turned into a kiosk: a window in the wall with a counter, a lamp and shelves of goods behind it. */
  private addHatch(group: Group): void {
    const { start, end, bottom, top, depth } = HATCH;
    const width = end - start;
    const z = (start + end) / 2;
    const back = HALF_WIDTH + depth;
    const inside = HALF_WIDTH + depth / 2;
    this.kit.box(group, [WALL, bottom, width], [HALF_WIDTH, bottom / 2, z], this.paints[0]!, false);
    this.kit.box(group, [WALL, HEIGHT - top, width], [HALF_WIDTH, (HEIGHT + top) / 2, z], this.whitewash, false);
    this.kit.box(group, [0.34, 0.05, width + 0.1], [HALF_WIDTH - 0.06, bottom + 0.02, z], this.woodwork, false);
    this.kit.box(group, [0.05, 0.07, width + 0.14], [FACE - 0.02, top, z], this.frame, false);
    for (const edge of [start, end]) {
      this.kit.box(group, [0.05, top - bottom, 0.07], [FACE - 0.02, (top + bottom) / 2, edge], this.frame, false);
      this.kit.box(group, [depth, HEIGHT, 0.06], [inside, HEIGHT / 2, edge], this.kioskWall, false);
    }
    this.kit.box(group, [0.06, HEIGHT, width], [back, HEIGHT / 2, z], this.kioskWood, false);
    this.kit.box(group, [depth, 0.06, width], [inside, HEIGHT - 0.3, z], this.kioskWall, false);
    this.kit.cylinder(group, 0.05, 0.1, [HALF_WIDTH + 0.35, top + 0.28, z + 0.25], this.bulb);
    for (const [shelf, y] of [1.25, 1.6, 1.95].entries()) {
      this.kit.box(group, [0.22, 0.025, width - 0.08], [back - 0.14, y, z], this.woodwork, false);
      for (let index = 0; index < 9; index += 1) {
        const place = [back - 0.14, y, start + 0.16 + index * 0.135] as const;
        if (shelf === 0) {
          this.kit.cylinder(group, 0.035, 0.2, [place[0], y + 0.11, place[2]], this.glass);
          this.kit.cylinder(group, 0.014, 0.06, [place[0], y + 0.24, place[2]], this.glass);
        } else if (shelf === 1) {
          this.kit.box(group, [0.05, 0.09, 0.05], [place[0], y + 0.06, place[2]], index % 3 === 0 ? this.mailbox : this.redLamp, false);
        } else {
          this.kit.cylinder(group, 0.035, 0.12, [place[0], y + 0.07, place[2]], this.cabinet);
        }
      }
    }
    // Samples on the counter.
    this.kit.box(group, [0.06, 0.1, 0.06], [HALF_WIDTH - 0.08, bottom + 0.095, start + 0.2], this.redLamp, false);
    this.kit.cylinder(group, 0.035, 0.2, [HALF_WIDTH - 0.08, bottom + 0.145, start + 0.36], this.glass);
    this.kit.cylinder(group, 0.035, 0.12, [HALF_WIDTH - 0.08, bottom + 0.105, start + 0.52], this.cabinet);
    this.kit.plane(group, 1.3, 0.32, [FACE - 0.006, top + 0.27, z], this.traderSign).rotation.y = -Math.PI / 2;
  }

  private addDoorSurround(group: Group, side: number, z: number): void {
    const lintel = HEIGHT - DOOR_HEIGHT;
    const x = side * (FACE - 0.015);
    this.kit.box(group, [WALL, lintel, DOOR_WIDTH], [side * HALF_WIDTH, DOOR_HEIGHT + lintel / 2, z], this.whitewash, false);
    for (const end of [-1, 1]) {
      this.kit.box(group, [0.04, DOOR_HEIGHT + 0.08, 0.1], [x, (DOOR_HEIGHT + 0.08) / 2, z + end * (DOOR_WIDTH / 2 + 0.04)], this.frame, false);
    }
    this.kit.box(group, [0.04, 0.1, DOOR_WIDTH + 0.18], [x, DOOR_HEIGHT + 0.04, z], this.frame, false);
    this.kit.box(group, [0.42, 0.015, 0.75], [side * 1.62, 0.008, z], this.mat, false);
    // A bell button at a height which suits nobody.
    this.kit.box(group, [0.025, 0.09, 0.055], [side * (FACE - 0.012), 1.5, z - side * (DOOR_WIDTH / 2 + 0.2)], this.dark, false);
  }

  private addPipes(group: Group): void {
    for (const [x, y, radius] of [[-FACE + 0.08, HEIGHT - 0.1, 0.045], [-FACE + 0.08, HEIGHT - 0.22, 0.03], [FACE - 0.07, HEIGHT - 0.09, 0.035]] as const) {
      this.kit.cylinder(group, radius, LENGTH, [x, y, 0], this.pipe).rotation.x = Math.PI / 2;
    }
    for (let z = -15; z <= 15; z += 5) {
      this.kit.box(group, [0.16, 0.02, 0.04], [-FACE + 0.08, HEIGHT - 0.04, z], this.steel, false);
    }
  }

  private addLampBody(group: Group, z: number, isLit: boolean): void {
    this.kit.cylinder(group, 0.11, 0.05, [0, HEIGHT - 0.025, z], this.steel);
    this.kit.cylinder(group, 0.055, 0.13, [0, HEIGHT - 0.11, z], isLit ? this.bulb : this.deadBulb);
    for (const angle of [0, Math.PI / 2]) {
      const hoop = this.kit.place(
        group,
        this.kit.geometry("lamp-hoop", () => new TorusGeometry(0.1, 0.006, 4, 14)),
        [0, HEIGHT - 0.1, z],
        this.steel,
        false,
      );
      hoop.rotation.y = angle;
    }
  }

  private addElevator(group: Group, floor: number | null): void {
    const z = -LENGTH / 2;
    const opening = 1.76;
    const pier = HALF_WIDTH - opening / 2;
    for (const side of [-1, 1]) {
      const x = side * (opening / 2 + pier / 2);
      this.kit.box(group, [pier, HEIGHT, WALL], [x, HEIGHT / 2, z], this.cabinet);
      this.kit.box(group, [0.07, 2.25, 0.26], [side * (opening / 2 + 0.03), 1.125, z], this.frame);
      // The old sliding grille, pushed aside.
      for (let bar = 0; bar < 5; bar += 1) {
        this.kit.box(group, [0.015, 2.15, 0.02], [side * (opening / 2 - 0.02 - bar * 0.035), 1.08, z - 0.12], this.steel);
      }
    }
    this.kit.box(group, [opening, HEIGHT - 2.25, WALL], [0, (HEIGHT + 2.25) / 2, z], this.cabinet);
    this.kit.box(group, [opening + 0.2, 0.08, 0.26], [0, 2.25, z], this.frame);
    this.kit.box(group, [0.24, 0.1, 0.03], [0, 2.45, z + 0.1], this.dark);
    this.kit.box(group, [0.05, 0.05, 0.02], [0, 2.45, z + 0.12], this.redLamp);
    this.kit.box(group, [0.12, 0.2, 0.04], [1.25, 1.2, z + 0.1], this.steel);
    this.kit.cylinder(group, 0.025, 0.03, [1.25, 1.2, z + 0.13], this.redLamp).rotation.x = Math.PI / 2;
    if (floor !== null) {
      [...String(floor)].forEach((digit, index) => {
        this.kit.plane(group, 0.26, 0.4, [-1.72 + index * 0.24, 1.98, z + 0.095], pick(this.digits, Number(digit)));
      });
      this.kit.plane(group, 0.55, 0.2, [-1.42, 1.66, z + 0.095], this.floorWord);
    }

    const center = z - 1.25;
    this.kit.box(group, [3, 0.18, 2.5], [0, -0.095, center], this.rubber, false);
    this.kit.box(group, [3, 0.1, 2.5], [0, 2.6, center], this.cabinet, false);
    for (const side of [-1, 1]) {
      this.kit.box(group, [0.1, 2.6, 2.5], [side * 1.48, 1.3, center], this.laminate);
      this.kit.box(group, [0.04, 0.06, 2.2], [side * 1.41, 0.95, center], this.steel);
    }
    this.kit.box(group, [3, 2.6, 0.1], [0, 1.3, z - 2.5], this.laminate);
    this.kit.cylinder(group, 0.12, 0.04, [0, 2.53, -18.2], this.bulb);
    // The button panel, and below it the open socket that waits for a fuse.
    this.kit.box(group, [0.03, 0.55, 0.22], [1.41, 1.45, -17.75], this.steel);
    for (let button = 0; button < 10; button += 1) {
      const position = [1.39, 1.65 - Math.floor(button / 2) * 0.08, -17.79 + (button % 2) * 0.08] as const;
      this.kit.cylinder(group, 0.024, 0.02, position, button === 0 ? this.redLamp : this.dark).rotation.z = Math.PI / 2;
    }
    this.kit.box(group, [0.08, 0.3, 0.24], [1.4, 0.72, -18.3], this.cabinet);
    this.kit.box(group, [0.02, 0.22, 0.16], [1.352, 0.72, -18.3], this.dark);
    for (const y of [0.64, 0.8]) {
      this.kit.box(group, [0.05, 0.02, 0.07], [1.34, y, -18.3], this.steel);
    }
    this.kit.plane(group, 0.95, 0.18, [-0.4, 1.75, z - 2.44], this.cabinScratch);
  }

  private addFarEnd(group: Group, hasStreetExit: boolean): void {
    const z = LENGTH / 2;
    const wall = this.paints[0] ?? this.whitewash;
    this.kit.box(group, [HALF_WIDTH * 2, PAINT_HEIGHT, WALL], [0, PAINT_HEIGHT / 2, z], wall);
    this.kit.box(group, [HALF_WIDTH * 2, HEIGHT - PAINT_HEIGHT, WALL], [0, (HEIGHT + PAINT_HEIGHT) / 2, z], this.whitewash);
    const face = z - WALL / 2;
    if (!hasStreetExit) {
      this.addRadiator(group, [0, 0, face - 0.09], 0, 14);
      return;
    }
    // The heavy double door of the entrance.
    this.kit.box(group, [1.9, 2.3, 0.05], [0, 1.15, face - 0.02], this.frame);
    for (const side of [-1, 1]) {
      this.kit.box(group, [0.82, 2.15, 0.05], [side * 0.43, 1.1, face - 0.06], this.woodwork);
      this.kit.box(group, [0.6, 0.7, 0.02], [side * 0.43, 0.5, face - 0.09], this.frame);
      this.kit.box(group, [0.55, 0.75, 0.02], [side * 0.43, 1.55, face - 0.09], this.dark);
      this.kit.box(group, [0.03, 0.35, 0.05], [side * 0.08, 1.1, face - 0.11], this.steel);
    }
    const sign = this.kit.plane(group, 0.8, 0.25, [0, 2.5, face - 0.06], this.exitSign);
    sign.rotation.y = Math.PI;
    this.kit.box(group, [0.86, 0.3, 0.04], [0, 2.5, face - 0.03], this.dark);
  }

  /** Puts one thing on every wall section between two doors. */
  private addClutter(group: Group, variant: number): void {
    let choice = variant;
    for (const side of [-1, 1]) {
      for (let index = 0; index < DOORS_PER_SIDE - 1; index += 1) {
        choice = Math.imul(choice ^ (choice >>> 13), 1540483477) >>> 0;
        const part = new Group();
        // Inside the part, +Z points from the wall into the corridor.
        part.position.set(side * FACE, 0, doorZ(index) + DOOR_SPACING / 2);
        part.rotation.y = -side * Math.PI / 2;
        group.add(part);
        // The server puts boxes on the floor here (CrateService), so only flat things may hang above them.
        const isBoxPlace = index % 3 === 1;
        switch (isBoxPlace ? pick([0, 1, 4, 7], choice >>> 3) : index === 0 && side === 1 ? 0 : choice % 9) {
          case 0:
            this.addMailboxes(part);
            break;
          case 1:
          case 2:
            this.addMeterCabinet(part);
            break;
          case 3:
            this.addRadiator(part, [0, 0, 0.09], 0, 9);
            break;
          case 4:
            this.addNotices(part);
            break;
          case 5:
            this.addBicycle(part);
            break;
          case 6:
            this.addSled(part);
            break;
          case 7:
            this.kit.plane(part, 1.15, 0.22, [0, 1.25 + ((choice >>> 6) % 5) * 0.09, 0.006], pick(this.scribbles, choice >>> 9))
              .rotation.z = (((choice >>> 4) % 7) - 3) * 0.02;
            break;
          default:
            this.addRiser(part);
        }
      }
    }
  }

  private addMailboxes(part: Group): void {
    this.kit.box(part, [1.24, 0.86, 0.13], [0, 1.35, 0.065], this.dark, false);
    for (let column = 0; column < 5; column += 1) {
      for (let row = 0; row < 4; row += 1) {
        const x = -0.48 + column * 0.24;
        const y = 1.03 + row * 0.21;
        // One box has lost its door.
        if (column !== 3 || row !== 1) {
          this.kit.box(part, [0.225, 0.195, 0.02], [x, y, 0.135], this.mailbox, false);
          this.kit.box(part, [0.13, 0.018, 0.006], [x, y + 0.05, 0.147], this.dark, false);
        }
      }
    }
    this.kit.box(part, [0.16, 0.12, 0.004], [0.24, 0.02, 0.2], this.paper, false).rotation.x = -Math.PI / 2;
  }

  private addMeterCabinet(part: Group): void {
    this.kit.box(part, [0.95, 1.2, 0.12], [0, 1.45, 0.06], this.cabinet, false);
    for (const x of [-0.235, 0.235]) {
      this.kit.box(part, [0.45, 1.12, 0.015], [x, 1.45, 0.127], this.steel, false);
      this.kit.box(part, [0.2, 0.14, 0.01], [x, 1.78, 0.137], this.dark, false);
      this.kit.box(part, [0.13, 0.05, 0.005], [x, 1.78, 0.144], this.paper, false);
    }
    this.kit.cylinder(part, 0.025, 0.72, [0.3, 2.4, 0.03], this.pipe);
  }

  private addRadiator(parent: Group, [x, , z]: readonly [number, number, number], yaw: number, sections: number): void {
    const radiator = new Group();
    radiator.position.set(x, 0, z);
    radiator.rotation.y = yaw;
    parent.add(radiator);
    for (let index = 0; index < sections; index += 1) {
      this.kit.box(radiator, [0.065, 0.58, 0.13], [(index - (sections - 1) / 2) * 0.085, 0.46, 0], this.pipe, false);
    }
    for (const y of [0.24, 0.68]) {
      this.kit.box(radiator, [sections * 0.085, 0.05, 0.05], [0, y, 0], this.pipe, false);
    }
  }

  private addNotices(part: Group): void {
    this.kit.box(part, [1.0, 0.7, 0.03], [0, 1.55, 0.015], this.woodwork, false);
    for (const [x, y, angle] of [[-0.3, 1.62, 0.04], [0.02, 1.52, -0.07], [0.31, 1.64, 0.02], [0.28, 1.36, 0.16]] as const) {
      this.kit.box(part, [0.21, 0.29, 0.004], [x, y, 0.034], this.paper, false).rotation.z = angle;
      for (let line = 0; line < 5; line += 1) {
        this.kit.box(part, [0.14, 0.008, 0.002], [x, y + 0.08 - line * 0.035, 0.038], this.stripe, false).rotation.z = angle;
      }
    }
  }

  private addBicycle(part: Group): void {
    const wheel = this.kit.geometry("bicycle-wheel", () => new TorusGeometry(0.29, 0.018, 5, 22));
    for (const x of [-0.46, 0.46]) {
      this.kit.place(part, wheel, [x, 1.35, 0.1], this.rubber, false);
      for (const angle of [0, Math.PI / 3, (Math.PI * 2) / 3]) {
        this.kit.box(part, [0.56, 0.005, 0.005], [x, 1.35, 0.1], this.steel, false).rotation.z = angle;
      }
    }
    for (const [x, y, length, angle] of [[0.16, 1.6, 0.5, 0], [0.12, 1.42, 0.56, 0.72], [-0.2, 1.5, 0.52, 1.25], [0.42, 1.5, 0.42, -1.3], [-0.28, 1.31, 0.36, -0.2]] as const) {
      this.kit.box(part, [length, 0.03, 0.03], [x, y, 0.1], this.mailbox, false).rotation.z = angle;
    }
    this.kit.box(part, [0.22, 0.05, 0.09], [-0.13, 1.79, 0.1], this.rubber, false);
    this.kit.box(part, [0.03, 0.03, 0.24], [0.37, 1.75, 0.14], this.steel, false);
  }

  private addSled(part: Group): void {
    const sled = new Group();
    sled.position.set(0.1, 0, 0.14);
    sled.rotation.set(-0.1, 0, 0.05);
    part.add(sled);
    for (const x of [-0.15, 0, 0.15]) {
      this.kit.box(sled, [0.09, 0.85, 0.02], [x, 0.5, 0.04], this.woodwork, false);
    }
    for (const x of [-0.17, 0.17]) {
      this.kit.box(sled, [0.02, 1.0, 0.02], [x, 0.52, -0.08], this.steel, false);
      this.kit.box(sled, [0.02, 0.02, 0.12], [x, 0.25, -0.02], this.steel, false);
      this.kit.box(sled, [0.02, 0.02, 0.12], [x, 0.75, -0.02], this.steel, false);
    }
  }

  private addRiser(part: Group): void {
    this.kit.cylinder(part, 0.055, HEIGHT, [-0.15, HEIGHT / 2, 0.08], this.pipe);
    this.kit.cylinder(part, 0.035, HEIGHT, [0.05, HEIGHT / 2, 0.06], this.pipe);
    this.kit.cylinder(part, 0.07, 0.08, [-0.15, 1.1, 0.08], this.steel);
    this.kit.cylinder(part, 0.05, 0.02, [0.05, 0.9, 0.12], this.redLamp).rotation.x = Math.PI / 2;
  }
}

function glowing(material: MeshStandardMaterial, color: number): MeshStandardMaterial {
  material.emissive.setHex(color);
  return material;
}

function doorZ(index: number): number {
  return (index - (DOORS_PER_SIDE - 1) / 2) * DOOR_SPACING;
}

function paintOilPaint(paint: string, plaster: string): Painter {
  return (context, width, height) => {
    context.fillStyle = paint;
    context.fillRect(0, 0, width, height);
    // Peeled spots show the plaster below, with a dark lower edge where the old paint sticks out.
    for (let spot = 0; spot < 7; spot += 1) {
      const x = 34 + Math.random() * (width - 68);
      const y = 34 + Math.random() * (height - 68);
      const size = 3 + Math.random() ** 3 * 24;
      const phase = Math.random() * 6;
      for (const [color, offset] of [["rgba(10, 12, 10, 0.6)", 2], [plaster, 0]] as const) {
        context.fillStyle = color;
        context.beginPath();
        for (let point = 0; point < 28; point += 1) {
          const angle = (point * Math.PI * 2) / 28;
          const radius = size * (1 + 0.3 * Math.sin(angle * 2 + phase) + 0.14 * Math.sin(angle * 5 + phase * 3));
          context.lineTo(x + Math.cos(angle) * radius, y + offset + Math.sin(angle) * radius);
        }
        context.fill();
      }
    }
    for (let drip = 0; drip < 14; drip += 1) {
      context.fillStyle = `rgba(0, 0, 0, ${0.05 + Math.random() * 0.1})`;
      context.fillRect(Math.random() * width, 0, 1 + Math.random() * 5, height);
    }
    age(context, width, height, 0.4);
  };
}

function paintWhitewash(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.fillStyle = "#837f70";
  context.fillRect(0, 0, width, height);
  for (let stain = 0; stain < 7; stain += 1) {
    const x = Math.random() * width;
    const y = Math.random() * height;
    const radius = 20 + Math.random() * 50;
    const gradient = context.createRadialGradient(x, y, 0, x, y, radius);
    gradient.addColorStop(0, "rgba(58, 46, 26, 0.35)");
    gradient.addColorStop(1, "rgba(58, 46, 26, 0)");
    context.fillStyle = gradient;
    context.fillRect(0, 0, width, height);
  }
  context.strokeStyle = "rgba(20, 18, 12, 0.45)";
  context.beginPath();
  let x = width * 0.3;
  context.moveTo(x, 0);
  for (let y = 0; y <= height; y += 16) {
    x += (Math.random() - 0.5) * 18;
    context.lineTo(x, y);
  }
  context.stroke();
  age(context, width, height, 0.25);
}

function paintFloorTiles(context: CanvasRenderingContext2D, width: number): void {
  const cell = width / 8;
  for (let column = 0; column < 8; column += 1) {
    for (let row = 0; row < 8; row += 1) {
      const shade = 0.8 + Math.random() * 0.35;
      const [red, green, blue] = (column + row) % 2 === 0 ? [82, 67, 58] : [101, 97, 85];
      context.fillStyle = `rgb(${red * shade}, ${green * shade}, ${blue * shade})`;
      context.fillRect(column * cell, row * cell, cell - 1.5, cell - 1.5);
    }
  }
  // Two tiles are gone and only the cement is left.
  context.fillStyle = "#35332d";
  context.fillRect(2 * cell, 5 * cell, cell, cell);
  context.fillRect(6 * cell, cell, cell, cell);
  age(context, width, width, 0.5);
}

function paintLaminate(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.fillStyle = "#5a4630";
  context.fillRect(0, 0, width, height);
  for (let y = 0; y < height; y += 3) {
    context.fillStyle = `rgba(20, 10, 4, ${Math.random() * 0.25})`;
    context.fillRect(0, y, width, 1 + Math.random() * 2);
  }
  context.strokeStyle = "rgba(190, 175, 140, 0.3)";
  for (let scratch = 0; scratch < 9; scratch += 1) {
    const x = Math.random() * width;
    const y = Math.random() * height;
    context.beginPath();
    context.moveTo(x, y);
    context.lineTo(x + (Math.random() - 0.5) * 70, y + 20 + Math.random() * 50);
    context.stroke();
  }
  age(context, width, height, 0.3);
}

function paintScribble(text: string, ink = "rgba(14, 14, 16, 0.82)"): Painter {
  return (context, width, height) => {
    context.font = `italic 700 ${Math.min(58, (width * 1.7) / text.length)}px "Segoe Print", "Comic Sans MS", cursive`;
    context.textAlign = "center";
    context.textBaseline = "middle";
    context.fillStyle = ink;
    context.fillText(text, width / 2, height / 2, width - 12);
  };
}

function paintDigit(digit: number): Painter {
  return (context, width, height) => {
    context.font = '700 92px "Arial Narrow", Arial, sans-serif';
    context.textAlign = "center";
    context.textBaseline = "middle";
    context.fillStyle = "#ffffff";
    context.fillText(String(digit), width / 2, height / 2 + 6, width);
  };
}

function paintFloorWord(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.font = '700 78px "Arial Narrow", Arial, sans-serif';
  context.textAlign = "center";
  context.textBaseline = "middle";
  context.fillStyle = "#ffffff";
  context.fillText("этаж", width / 2, height / 2, width);
}

function paintTraderSign(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.font = `700 ${height * 0.62}px "Arial Narrow", Arial, sans-serif`;
  context.textAlign = "center";
  context.textBaseline = "middle";
  context.fillStyle = "rgba(150, 34, 22, 0.92)";
  context.fillText("ХОЗТОВАРЫ", width / 2, height / 2, width - 16);
}

function paintExitSign(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.fillStyle = "#0d4a26";
  context.fillRect(0, 0, width, height);
  context.font = "700 54px Arial, sans-serif";
  context.textAlign = "center";
  context.textBaseline = "middle";
  context.fillStyle = "#9dffbe";
  context.fillText("ВЫХОД", width / 2, height / 2 + 3);
}
