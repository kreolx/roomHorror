import { BoxGeometry, Group, Mesh, MeshBasicMaterial, MeshStandardMaterial, SphereGeometry } from "three";
import type { BufferGeometry, Material } from "three";
import type { EntityState } from "../world/types";

const geometry = {
  box: new BoxGeometry(1, 1, 1),
  head: new SphereGeometry(0.5, 7, 5),
};
const materials = {
  skin: new MeshStandardMaterial({ color: 0x8d8a80, roughness: 1, flatShading: true }),
  body: new MeshStandardMaterial({ color: 0x16130f, roughness: 1, flatShading: true }),
  mouth: new MeshBasicMaterial({ color: 0x050101 }),
  eyes: new MeshBasicMaterial({ color: 0xd9d2b0 }),
  angryEyes: new MeshBasicMaterial({ color: 0xff2a12 }),
};

/** A tall low-poly figure with arms that are too long. It faces -Z, like the camera. */
export class MonsterBody {
  public readonly root = new Group();
  private readonly torso = new Group();
  private readonly head = new Group();
  private readonly arms: Group[] = [];
  private readonly elbows: Group[] = [];
  private readonly legs: Group[] = [];
  private readonly eyes: Mesh[] = [];
  private readonly mouth: Mesh;
  private stride = 0;
  private time = Math.random() * 10;

  public constructor() {
    this.torso.position.y = 1.05;
    this.torso.rotation.x = -0.22;
    this.root.add(this.torso);
    add(this.torso, geometry.box, materials.body, [0.34, 0.75, 0.2], [0, 0.38, 0]);
    add(this.torso, geometry.box, materials.body, [0.5, 0.14, 0.2], [0, 0.72, 0]);

    this.head.position.set(0, 0.95, -0.06);
    this.torso.add(this.head);
    add(this.head, geometry.head, materials.skin, [0.25, 0.4, 0.27], [0, 0, 0]);
    this.mouth = add(this.head, geometry.head, materials.mouth, [0.085, 0.03, 0.06], [0, -0.09, -0.11]);
    for (const side of [-1, 1]) {
      this.eyes.push(add(this.head, geometry.head, materials.eyes, [0.04, 0.03, 0.03], [side * 0.055, 0.04, -0.125]));

      const arm = new Group();
      arm.position.set(side * 0.27, 0.72, 0);
      add(arm, geometry.box, materials.body, [0.08, 0.6, 0.08], [0, -0.3, 0]);
      const elbow = new Group();
      elbow.position.y = -0.58;
      add(elbow, geometry.box, materials.skin, [0.06, 0.55, 0.06], [0, -0.27, -0.02]);
      add(elbow, geometry.box, materials.skin, [0.1, 0.2, 0.03], [0, -0.62, -0.04]);
      arm.add(elbow);
      this.elbows.push(elbow);
      this.torso.add(arm);
      this.arms.push(arm);

      const leg = new Group();
      leg.position.set(side * 0.11, 1.08, 0);
      add(leg, geometry.box, materials.body, [0.1, 1.08, 0.12], [0, -0.54, 0]);
      this.root.add(leg);
      this.legs.push(leg);
    }
  }

  public update(deltaSeconds: number, speed: number, state: EntityState): void {
    this.time += deltaSeconds;
    this.stride += speed * deltaSeconds * 2.6;
    const swing = Math.sin(this.stride) * Math.min(0.75, speed * 0.2);
    this.legs.forEach((leg, index) => {
      leg.rotation.x = index === 0 ? swing : -swing;
    });

    const isChasing = state === "Chasing";
    const isBlinded = state === "Blinded";
    this.arms.forEach((arm, index) => {
      const side = index === 0 ? -1 : 1;
      let raise = index === 0 ? -swing * 0.7 : swing * 0.7;
      if (isChasing) {
        raise = 1.35 + Math.sin(this.time * 9 + index * 2) * 0.12;
      } else if (isBlinded) {
        raise = 1.05;
      }
      arm.rotation.x += (raise - arm.rotation.x) * Math.min(1, deltaSeconds * 10);
      // In the light it hides its face behind the forearms.
      const elbow = this.elbows[index];
      if (elbow !== undefined) {
        elbow.rotation.x += ((isBlinded ? 1.95 : 0) - elbow.rotation.x) * Math.min(1, deltaSeconds * 14);
      }
      const spread = isBlinded ? -side * 0.3 : side * 0.06;
      arm.rotation.z += (spread - arm.rotation.z) * Math.min(1, deltaSeconds * 14);
    });

    // Frozen in the light it shrinks back and only trembles.
    this.torso.rotation.x += ((isBlinded ? 0.14 : -0.22) - this.torso.rotation.x) * Math.min(1, deltaSeconds * 14);
    this.torso.position.x = isBlinded ? Math.sin(this.time * 61) * 0.008 : 0;

    // A rare twitch is more unpleasant than a constant one.
    const twitch = Math.sin(this.time * 1.7) > 0.93 || isBlinded ? Math.sin(this.time * 47) * (isBlinded ? 0.05 : 0.16) : 0;
    this.head.rotation.z = (isBlinded ? 0 : 0.22 * Math.sin(this.time * 0.6)) + twitch;
    this.mouth.scale.y = isChasing || isBlinded ? 0.15 : 0.03;
    for (const eye of this.eyes) {
      eye.visible = !isBlinded;
      eye.material = isChasing ? materials.angryEyes : materials.eyes;
    }
  }
}

function add(
  parent: Group,
  shape: BufferGeometry,
  material: Material,
  size: readonly [number, number, number],
  position: readonly [number, number, number],
): Mesh {
  const mesh = new Mesh(shape, material);
  mesh.scale.set(...size);
  mesh.position.set(...position);
  mesh.castShadow = true;
  parent.add(mesh);
  return mesh;
}
