import {
  AdditiveBlending,
  BoxGeometry,
  BufferAttribute,
  Color,
  ConeGeometry,
  CylinderGeometry,
  DoubleSide,
  Group,
  MathUtils,
  Mesh,
  MeshBasicMaterial,
  MeshStandardMaterial,
  SphereGeometry,
} from "three";
import type { BufferGeometry } from "three";
import { mergeGeometries } from "three/examples/jsm/utils/BufferGeometryUtils.js";
import { hash, pick } from "../world/InteriorKit";

type Vector = readonly [x: number, y: number, z: number];
type Shape = "box" | "ball" | "tube";
type Part = readonly [shape: Shape, color: number, size: Vector, position: Vector, tilt?: number];

const HIP_HEIGHT = 0.9;
const THIGH = 0.42;
const SHOULDER_HEIGHT = 0.5;
const UPPER_ARM = 0.29;
const FOREARM = 0.27;
const BEAM_LENGTH = 3.6;
const RUNNING_SPEED = 4;
const STRIKE_SECONDS = 0.4;
/** Radians of the walking cycle per metre. */
const STRIDE = 3.6;

const shapes: Record<Shape, BufferGeometry> = {
  box: new BoxGeometry(1, 1, 1),
  ball: new SphereGeometry(0.5, 8, 6),
  tube: new CylinderGeometry(0.5, 0.5, 1, 8),
};
/** Colours are stored in the vertices, so all people share one material and every limb is a single draw call. */
const cloth = new MeshStandardMaterial({ vertexColors: true, roughness: 0.95, flatShading: true });
const lens = new MeshBasicMaterial({ color: 0xfff3cf });
const lensGeometry = new CylinderGeometry(0.03, 0.03, 0.012, 10);
const beam = new MeshBasicMaterial({
  vertexColors: true, transparent: true, opacity: 0.07, blending: AdditiveBlending, depthWrite: false, side: DoubleSide, fog: false,
});
const beamGeometry = createBeam();

const SKIN = [0xb98d70, 0xa87c60, 0xc79c80] as const;
const HAIR = [0x2a1f18, 0x4a3524, 0x6b6258, 0x15110f] as const;
const TROUSERS = [0x2b2d33, 0x39332b, 0x2a3328, 0x403a36] as const;
const BOOTS = 0x15120f;
const COATS = [
  { main: 0x565b3f, trim: 0x3d412c, kind: "quilted" }, // a padded work jacket
  { main: 0x4a3b33, trim: 0x2b211c, kind: "coat" }, // a long drab overcoat
  { main: 0x2f4a72, trim: 0xb9b6a8, kind: "tracksuit" }, // the blue tracksuit with white stripes
  { main: 0x6d3530, trim: 0x44201d, kind: "sweater" },
] as const;
const HATS = ["ushanka", "cap", "beanie", "none"] as const;

/** Somebody from the next flat: a low-poly person in 1970s clothes. Faces -Z, like the camera. */
export class HumanBody {
  public readonly root = new Group();
  public readonly geometries: BufferGeometry[] = [];
  private readonly body = new Group();
  private readonly torso = new Group();
  private readonly head = new Group();
  private readonly thighs: Group[] = [];
  private readonly shins: Group[] = [];
  private readonly shoulders: Group[] = [];
  private readonly elbows: Group[] = [];
  private readonly light = new Group();
  private stride = 0;
  private gait = 0;
  private time = Math.random() * 10;
  private fall = 0;
  private isCaught = false;
  private strikeRemaining = 0;

  /** The same person always wears the same clothes. */
  public constructor(personId: string) {
    const look = hash(personId);
    const skin = pick(SKIN, look);
    const hair = pick(HAIR, look >>> 3);
    const trousers = pick(TROUSERS, look >>> 6);
    const coat = pick(COATS, look >>> 9);
    const hat = pick(HATS, look >>> 12);

    this.root.add(this.body);
    this.body.position.y = HIP_HEIGHT;
    this.body.add(this.torso);
    this.addMesh(this.torso, torsoParts(coat, trousers));
    this.torso.add(this.head);
    this.head.position.set(0, SHOULDER_HEIGHT + 0.12, -0.01);
    this.addMesh(this.head, headParts(skin, hair, hat, coat.trim));

    for (const side of [-1, 1]) {
      const thigh = joint(this.body, [side * 0.1, 0, 0]);
      this.addMesh(thigh, [["box", trousers, [0.16, THIGH + 0.04, 0.18], [0, -THIGH / 2, 0]]]);
      const shin = joint(thigh, [0, -THIGH, 0]);
      this.addMesh(shin, [
        ["box", trousers, [0.14, 0.3, 0.15], [0, -0.13, 0]],
        ["box", BOOTS, [0.145, 0.2, 0.16], [0, -0.34, 0]],
        ["box", BOOTS, [0.14, 0.09, 0.28], [0, HIP_HEIGHT * -1 + THIGH + 0.045, -0.05]],
      ]);
      this.thighs.push(thigh);
      this.shins.push(shin);

      const shoulder = joint(this.torso, [side * 0.25, SHOULDER_HEIGHT - 0.03, 0]);
      const stripe: Part[] = coat.kind === "tracksuit" ? [["box", coat.trim, [0.012, 0.3, 0.04], [side * 0.062, -0.14, 0]]] : [];
      this.addMesh(shoulder, [["box", coat.main, [0.12, UPPER_ARM + 0.06, 0.14], [0, -UPPER_ARM / 2 + 0.01, 0]], ...stripe]);
      const elbow = joint(shoulder, [0, -UPPER_ARM, 0]);
      this.addMesh(elbow, [
        ["box", coat.main, [0.11, FOREARM, 0.12], [0, -FOREARM / 2, 0]],
        ["box", coat.trim, [0.118, 0.04, 0.128], [0, -FOREARM + 0.02, 0]],
        ["box", skin, [0.08, 0.1, 0.09], [0, -FOREARM - 0.045, 0]],
        // The right hand holds the flashlight along the forearm.
        ...(side === 1 ? [["tube", 0x5c605c, [0.045, 0.2, 0.045], [0, -FOREARM - 0.1, -0.04]]] satisfies Part[]
          // The left one holds the stun baton.
          : [["tube", 0x1c1c1f, [0.04, 0.4, 0.04], [0, -FOREARM - 0.2, -0.04]], ["box", 0x9a9c98, [0.034, 0.03, 0.01], [0, -FOREARM - 0.41, -0.04]]] satisfies Part[]),
      ]);
      this.shoulders.push(shoulder);
      this.elbows.push(elbow);
    }

    this.light.position.set(0, -FOREARM - 0.205, -0.04);
    this.light.add(new Mesh(lensGeometry, lens), new Mesh(beamGeometry, beam));
    this.light.visible = false;
    this.elbows[1]?.add(this.light);
  }

  public setFlashlight(isOn: boolean): void {
    this.light.visible = isOn;
  }

  /** Swings the stun baton. */
  public strike(): void {
    this.strikeRemaining = STRIKE_SECONDS;
  }

  /** A caught person falls and stays down until choosing what comes next. */
  public setCaught(): void {
    this.isCaught = true;
  }

  public update(deltaSeconds: number, speed: number, pitch: number): void {
    const settle = 1 - Math.exp(-deltaSeconds * 10);
    this.time += deltaSeconds;
    this.strikeRemaining = Math.max(0, this.strikeRemaining - deltaSeconds);
    this.stride += speed * deltaSeconds * STRIDE;
    this.gait += (Math.min(0.72, speed * 0.19) - this.gait) * settle;
    this.fall += (Number(this.isCaught) - this.fall) * (1 - Math.exp(-deltaSeconds * 5));

    const isRunning = speed > RUNNING_SPEED;
    this.thighs.forEach((thigh, index) => {
      const phase = this.stride + index * Math.PI;
      const shin = this.shins[index];
      thigh.rotation.x = Math.sin(phase) * this.gait;
      if (shin !== undefined) {
        // The knee bends while the leg moves forward.
        shin.rotation.x = -Math.max(0, Math.cos(phase)) * this.gait * 1.5 - this.gait * 0.12;
      }
    });
    // The lowest point of a step is when both feet are on the ground.
    this.body.position.y = HIP_HEIGHT - 0.07 * this.gait * Math.abs(Math.sin(this.stride));

    const breath = Math.sin(this.time * 1.9) * 0.012;
    this.torso.rotation.x += ((isRunning ? -0.2 : -0.03) + breath - this.torso.rotation.x) * settle;
    this.torso.rotation.y = Math.sin(this.stride) * this.gait * 0.14;
    this.head.rotation.x = MathUtils.clamp(pitch, -0.7, 0.7) - this.torso.rotation.x;
    this.head.rotation.y = -this.torso.rotation.y + Math.sin(this.time * 0.7) * 0.05;

    this.shoulders.forEach((shoulder, index) => {
      const elbow = this.elbows[index];
      if (elbow === undefined) {
        return;
      }
      const isAiming = index === 1 && this.light.visible && !this.isCaught;
      const swing = Math.sin(this.stride + (index === 0 ? Math.PI : 0)) * this.gait * 0.8;
      const isStriking = index === 0 && this.strikeRemaining > 0;
      const shoulderTarget = isStriking ? 1.5 : isAiming ? 0.35 + pitch * 0.4 : swing;
      // Whatever the shoulder and the torso do, the flashlight points where the person looks.
      const elbowTarget = isAiming
        ? Math.PI / 2 + pitch - shoulderTarget - this.torso.rotation.x
        : isStriking ? 0.1 : 0.15 + this.gait * (isRunning ? 1.6 : 0.5);
      shoulder.rotation.x += (shoulderTarget - shoulder.rotation.x) * settle;
      shoulder.rotation.z = (index === 0 ? -1 : 1) * (0.07 + this.fall * 0.9);
      elbow.rotation.x += (elbowTarget - elbow.rotation.x) * settle;
    });

    this.body.rotation.x = this.fall * Math.PI / 2;
    this.body.position.y += this.fall * (0.15 - HIP_HEIGHT);
  }

  public dispose(): void {
    for (const geometry of this.geometries) {
      geometry.dispose();
    }
  }

  private addMesh(parent: Group, parts: readonly Part[]): void {
    const geometry = merge(parts);
    this.geometries.push(geometry);
    const mesh = new Mesh(geometry, cloth);
    mesh.castShadow = true;
    parent.add(mesh);
  }
}

function torsoParts(coat: (typeof COATS)[number], trousers: number): Part[] {
  const { main, trim, kind } = coat;
  const parts: Part[] = [
    ["box", trousers, [0.34, 0.16, 0.21], [0, 0.03, 0]],
    ["box", main, [0.36, 0.3, 0.23], [0, 0.2, 0]],
    ["box", main, [0.42, 0.24, 0.25], [0, 0.41, 0]],
    ["box", main, [0.3, 0.06, 0.2], [0, 0.55, 0]],
    ["box", trim, [0.17, 0.07, 0.18], [0, 0.58, 0]],
  ];
  if (kind === "quilted") {
    for (const y of [0.14, 0.23, 0.32, 0.41, 0.49]) {
      parts.push(["box", trim, [y < 0.3 ? 0.366 : 0.426, 0.012, y < 0.3 ? 0.236 : 0.256], [0, y, 0]]);
    }
  }
  if (kind === "coat") {
    parts.push(["box", main, [0.4, 0.24, 0.34], [0, -0.01, 0]], ["box", trim, [0.41, 0.05, 0.35], [0, 0.13, 0]]);
  }
  if (kind === "tracksuit") {
    parts.push(["box", trim, [0.43, 0.03, 0.256], [0, 0.44, 0]]);
  }
  if (kind !== "sweater") {
    parts.push(["box", trim, [0.018, 0.42, 0.01], [0, 0.32, -0.128]]);
    for (const x of [-0.1, 0.1]) {
      parts.push(["box", trim, [0.1, 0.014, 0.01], [x, 0.2, -0.119]]);
    }
  }
  return parts;
}

function headParts(skin: number, hair: number, hat: (typeof HATS)[number], trim: number): Part[] {
  const parts: Part[] = [
    ["tube", skin, [0.1, 0.12, 0.1], [0, 0, 0]],
    ["ball", skin, [0.2, 0.26, 0.23], [0, 0.15, 0]],
    ["box", skin, [0.13, 0.06, 0.12], [0, 0.065, -0.035]],
    ["box", skin, [0.032, 0.055, 0.045], [0, 0.135, -0.118]],
    ["box", 0x5a3830, [0.06, 0.012, 0.012], [0, 0.082, -0.098]],
  ];
  for (const side of [-1, 1]) {
    parts.push(
      ["box", 0xd8d4c8, [0.034, 0.018, 0.012], [side * 0.043, 0.17, -0.106]],
      ["box", 0x14100e, [0.014, 0.018, 0.014], [side * 0.043, 0.17, -0.108]],
      ["box", hair, [0.046, 0.011, 0.014], [side * 0.043, 0.193, -0.106], side * -0.2],
      ["box", skin, [0.02, 0.05, 0.035], [side * 0.102, 0.15, 0]],
    );
  }
  parts.push(["ball", hair, [0.215, 0.2, 0.225], [0, 0.195, 0.018]]);
  switch (hat) {
    case "ushanka":
      parts.push(["box", trim, [0.2, 0.09, 0.22], [0, 0.29, 0.005]], ["box", hair, [0.225, 0.07, 0.04], [0, 0.25, -0.105]]);
      for (const side of [-1, 1]) {
        parts.push(["box", hair, [0.035, 0.15, 0.1], [side * 0.115, 0.17, 0.01]]);
      }
      break;
    case "cap":
      parts.push(["tube", trim, [0.25, 0.05, 0.27], [0, 0.275, 0]], ["box", trim, [0.17, 0.014, 0.09], [0, 0.252, -0.15]]);
      break;
    case "beanie":
      parts.push(["ball", trim, [0.225, 0.17, 0.24], [0, 0.25, 0.005]], ["box", trim, [0.215, 0.035, 0.228], [0, 0.235, 0]]);
      break;
    default:
      break;
  }
  return parts;
}

function joint(parent: Group, position: Vector): Group {
  const group = new Group();
  group.position.set(...position);
  parent.add(group);
  return group;
}

function merge(parts: readonly Part[]): BufferGeometry {
  const pieces = parts.map(([shape, color, size, position, tilt = 0]) => {
    const piece = shapes[shape].clone().scale(...size).rotateZ(tilt).translate(...position);
    const { r, g, b } = new Color(color);
    const count = piece.getAttribute("position").count;
    const colors = new Float32Array(count * 3);
    for (let index = 0; index < count; index += 1) {
      colors.set([r, g, b], index * 3);
    }
    return piece.setAttribute("color", new BufferAttribute(colors, 3));
  });
  const merged = mergeGeometries(pieces);
  for (const piece of pieces) {
    piece.dispose();
  }
  return merged;
}

/** Dust in the light: a cone from the flashlight along -Y, which fades out with distance. It lights nothing. */
function createBeam(): BufferGeometry {
  const geometry = new ConeGeometry(0.8, BEAM_LENGTH, 20, 6, true).translate(0, -BEAM_LENGTH / 2, 0);
  const position = geometry.getAttribute("position");
  const colors = new Float32Array(position.count * 3);
  for (let index = 0; index < position.count; index += 1) {
    const strength = (1 + position.getY(index) / BEAM_LENGTH) ** 2;
    colors.set([strength, strength * 0.92, strength * 0.74], index * 3);
  }
  return geometry.setAttribute("color", new BufferAttribute(colors, 3));
}
