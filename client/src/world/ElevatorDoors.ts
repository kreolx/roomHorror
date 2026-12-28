import { Group, MathUtils, Mesh, MeshBasicMaterial, PlaneGeometry } from "three";
import type { Material } from "three";
import type { InteriorKit } from "./InteriorKit";
import type { ElevatorDirection } from "./types";

/** Half of the elevator opening; every panel covers one half and overlaps the frame a little. */
const PANEL_WIDTH = 0.92;
const PANEL_HEIGHT = 2.2;
/** An open panel is completely inside the wall next to the opening. */
const TRAVEL = 0.92;
const CLOSING_SECONDS = 0.9;
const WINDOW = { width: 0.13, height: 0.75, y: 1.5 };
/** Pictures of the shaft per second: about one floor in the time of a ride. */
const SHAFT_SPEED = 0.62;

/** Materials of the doors, shared by the elevators of all corridors. */
export class ElevatorDoorSkins {
  private readonly shaft: MeshBasicMaterial;
  private readonly shaftWindow = new PlaneGeometry(WINDOW.width, WINDOW.height);

  public constructor(
    private readonly kit: InteriorKit,
    private readonly panel: Material,
    private readonly trim: Material,
    private readonly rubber: Material,
  ) {
    this.shaft = kit.own(new MeshBasicMaterial({ map: kit.texture(paintShaft, 32, 256) }));
  }

  public create(z: number): ElevatorDoors {
    return new ElevatorDoors(z, this.createPanel(-1), this.createPanel(1), this.shaft);
  }

  public dispose(): void {
    this.shaftWindow.dispose();
  }

  /** The origin is the edge at which the two panels meet. */
  private createPanel(side: -1 | 1): Group {
    const panel = new Group();
    this.kit.box(panel, [PANEL_WIDTH, PANEL_HEIGHT, 0.05], [side * PANEL_WIDTH / 2, PANEL_HEIGHT / 2 + 0.005, 0], this.panel);
    this.kit.box(panel, [0.02, PANEL_HEIGHT, 0.07], [side * 0.01, PANEL_HEIGHT / 2 + 0.005, 0], this.rubber, false);
    for (const face of [-1, 1]) {
      this.kit.box(panel, [PANEL_WIDTH, 0.18, 0.008], [side * PANEL_WIDTH / 2, 0.1, face * 0.028], this.trim, false);
      this.kit.box(panel, [WINDOW.width + 0.05, WINDOW.height + 0.05, 0.008], [side * 0.3, WINDOW.y, face * 0.028], this.trim, false);
      const glass = new Mesh(this.shaftWindow, this.shaft);
      glass.position.set(side * 0.3, WINDOW.y, face * 0.034);
      glass.rotation.y = face < 0 ? Math.PI : 0;
      panel.add(glass);
    }
    return panel;
  }
}

/** Two sliding panels. The server decides when they are closed; this is only how it looks. */
export class ElevatorDoors {
  public readonly root = new Group();
  private openness = 1;
  private isClosed = false;
  private direction: ElevatorDirection | null = null;

  public constructor(
    z: number,
    private readonly left: Group,
    private readonly right: Group,
    private readonly shaft: MeshBasicMaterial,
  ) {
    this.root.position.z = z;
    this.root.add(left, right);
    this.place();
  }

  public get isMoving(): boolean {
    return this.openness !== (this.isClosed ? 0 : 1);
  }

  public setRide(direction: ElevatorDirection | null, isClosed: boolean, isInstant: boolean): void {
    this.isClosed = isClosed;
    this.direction = direction;
    if (isInstant) {
      this.openness = isClosed ? 0 : 1;
      this.place();
    }
  }

  public update(deltaSeconds: number): void {
    if (this.isMoving) {
      const step = deltaSeconds / CLOSING_SECONDS;
      this.openness = MathUtils.clamp(this.openness + (this.isClosed ? -step : step), 0, 1);
      this.place();
    }
  }

  /** Lets the lights of the shaft run past the windows; the cabin itself does not move. */
  public runShaft(deltaSeconds: number): void {
    if (this.shaft.map !== null && this.openness === 0 && this.direction !== null) {
      // Going down, everything outside goes up.
      const shift = deltaSeconds * SHAFT_SPEED * (this.direction === "down" ? -1 : 1);
      this.shaft.map.offset.y = MathUtils.euclideanModulo(this.shaft.map.offset.y + shift, 1);
    }
  }

  private place(): void {
    const offset = MathUtils.smoothstep(this.openness, 0, 1) * TRAVEL;
    this.left.position.x = -offset;
    this.right.position.x = offset;
  }
}

/** A dark shaft with one dim lamp and the edge of a floor slab. */
function paintShaft(context: CanvasRenderingContext2D, width: number, height: number): void {
  context.fillStyle = "#070807";
  context.fillRect(0, 0, width, height);
  const lamp = context.createLinearGradient(0, height * 0.12, 0, height * 0.42);
  lamp.addColorStop(0, "rgba(214, 190, 120, 0)");
  lamp.addColorStop(0.5, "rgba(214, 190, 120, 0.85)");
  lamp.addColorStop(1, "rgba(214, 190, 120, 0)");
  context.fillStyle = lamp;
  context.fillRect(0, height * 0.12, width, height * 0.3);
  context.fillStyle = "#24261f";
  context.fillRect(0, height * 0.62, width, height * 0.1);
}
