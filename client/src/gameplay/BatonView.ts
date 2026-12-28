import { BoxGeometry, CylinderGeometry, Group, Mesh, MeshBasicMaterial, MeshStandardMaterial } from "three";
import type { Camera } from "three";

const STRIKE_SECONDS = 0.42;

/** The stun baton in the player's own hand. It appears only for a strike, so it never blocks the view. */
export class BatonView {
  private readonly root = new Group();
  private readonly sparks = new Group();
  private readonly handle = new CylinderGeometry(0.017, 0.02, 0.17, 8);
  private readonly rod = new CylinderGeometry(0.014, 0.014, 0.34, 8);
  private readonly prong = new BoxGeometry(0.004, 0.035, 0.004);
  private readonly bolt = new BoxGeometry(0.003, 0.03, 0.003);
  private readonly rubber = new MeshStandardMaterial({ color: 0x3b3b41, roughness: 0.8 });
  private readonly steel = new MeshStandardMaterial({ color: 0x9a9c98, roughness: 0.35, metalness: 0.6 });
  private readonly electric = new MeshBasicMaterial({ color: 0xa9dcff, fog: false });
  private elapsed = STRIKE_SECONDS;
  private isHit = false;

  public constructor(camera: Camera) {
    const handle = new Mesh(this.handle, this.rubber);
    const rod = new Mesh(this.rod, this.rubber);
    rod.position.y = 0.25;
    this.root.add(handle, rod);
    for (const side of [-1, 1]) {
      const prong = new Mesh(this.prong, this.steel);
      prong.position.set(side * 0.01, 0.435, 0);
      this.root.add(prong);
    }
    for (let index = 0; index < 5; index += 1) {
      this.sparks.add(new Mesh(this.bolt, this.electric));
    }
    this.sparks.position.y = 0.45;
    this.root.add(this.sparks);
    camera.add(this.root);
    this.place(0.5);
  }

  public strike(isHit: boolean): void {
    this.elapsed = 0;
    this.isHit = isHit;
  }

  public update(deltaSeconds: number): void {
    this.elapsed += deltaSeconds;
    this.root.visible = this.elapsed < STRIKE_SECONDS;
    if (!this.root.visible) {
      return;
    }
    const progress = this.elapsed / STRIKE_SECONDS;
    this.place(Math.sin(progress * Math.PI));
    this.sparks.visible = progress > 0.3 && progress < (this.isHit ? 0.95 : 0.5);
    for (const bolt of this.sparks.children) {
      bolt.position.set((Math.random() - 0.5) * 0.04, Math.random() * 0.03, (Math.random() - 0.5) * 0.04);
      bolt.rotation.set(Math.random() * 3, 0, Math.random() * 3);
      bolt.scale.setScalar(this.isHit ? 1.6 : 1);
    }
  }

  public dispose(): void {
    this.root.removeFromParent();
    for (const resource of [this.handle, this.rod, this.prong, this.bolt, this.rubber, this.steel, this.electric]) {
      resource.dispose();
    }
  }

  /** From 0 at the hip to 1 stretched out forwards. */
  private place(reach: number): void {
    this.root.position.set(-0.24 + reach * 0.12, -0.32 + reach * 0.14, -0.3 - reach * 0.18);
    this.root.rotation.set(-0.35 - reach * 0.95, 0, -0.35 + reach * 0.25);
  }
}
