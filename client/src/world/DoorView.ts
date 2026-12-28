import { Group, MathUtils, Mesh, MeshBasicMaterial, PlaneGeometry, Quaternion } from "three";
import type { Material } from "three";
import { DOOR_LEAF } from "./DoorSkins";
import type { DoorEndpointInfo } from "../network/messages";
import type { DoorEndpointView, DoorState, QuaternionPayload, Vector3Payload } from "./types";

/** The hole in the wall, a little larger than the leaf. */
export const DOOR_OPENING = { width: 1.35, height: 2.35 };
/** The picture of the next section hangs at the far edge of the wall, out of reach of the near clipping plane. */
export const PASSAGE_DEPTH = 0.09;
const MIN_VISIBLE_ANGLE = 0.01;

const passageGeometry = new PlaneGeometry(DOOR_OPENING.width, DOOR_OPENING.height);
/** What an open door shows while the section behind it is unknown. */
export const PASSAGE_DARKNESS = new MeshBasicMaterial({ color: 0x050606, fog: false });

/** Server-endpoint-aligned door presentation. Local +X is the inward normal, local +Z the leaf axis. */
export class DoorView implements DoorEndpointView {
  public readonly root = new Group();
  public readonly id: string;
  public readonly localPosition: Vector3Payload;
  public readonly localRotation: QuaternionPayload;

  public readonly passage = new Mesh<PlaneGeometry, Material>(passageGeometry, PASSAGE_DARKNESS);
  private readonly leafPivot = new Group();
  private lastLinkId: string | null = null;
  private currentAngle = 0;
  private targetAngle = 0;
  private currentState: DoorState = "Closed";

  public constructor(endpoint: DoorEndpointInfo, public readonly sectionId: string, leaf: Group) {
    this.id = endpoint.endpointId;
    this.localPosition = endpoint.localPosition;
    this.localRotation = endpoint.localRotation;
    const { x, y, z } = endpoint.localPosition;
    const { x: qx, y: qy, z: qz, w: qw } = endpoint.localRotation;
    this.root.name = `door:${this.id}`;
    this.root.position.set(x, y, z);
    this.root.quaternion.copy(new Quaternion(qx, qy, qz, qw).normalize());
    this.leafPivot.position.z = -DOOR_LEAF.width / 2;
    this.leafPivot.add(leaf);
    this.passage.position.set(-PASSAGE_DEPTH, DOOR_OPENING.height / 2, 0);
    this.passage.rotation.y = Math.PI / 2;
    this.passage.visible = false;
    this.root.add(this.leafPivot, this.passage);
  }

  public get state(): DoorState {
    return this.currentState;
  }

  public get linkId(): string | null {
    return this.lastLinkId;
  }

  public get isAjar(): boolean {
    return this.currentAngle > MIN_VISIBLE_ANGLE;
  }

  public get isMoving(): boolean {
    return Math.abs(this.targetAngle - this.currentAngle) > 0.001;
  }

  /** Removes everything from the doorway while it is being looked through from behind. */
  public setPassable(isPassable: boolean): void {
    this.leafPivot.visible = !isPassable;
    this.passage.visible = !isPassable && this.isAjar;
  }

  public setState(state: DoorState, linkId: string | null): void {
    this.currentState = state;
    // A closed door forgets its link before the leaf has visibly shut, so the last one is kept for the picture.
    this.lastLinkId = linkId ?? this.lastLinkId;
    // A blocked door stays open and passable until the obstruction is gone.
    this.targetAngle = state === "Closed" || state === "Closing" ? 0 : Math.PI / 2;
  }

  public update(deltaSeconds: number): void {
    this.currentAngle = MathUtils.damp(this.currentAngle, this.targetAngle, 9, deltaSeconds);
    this.leafPivot.rotation.y = this.currentAngle;
    this.passage.visible = this.isAjar;
  }
}
