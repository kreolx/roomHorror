import { Group, MathUtils, Quaternion } from "three";
import { DOOR_LEAF } from "./DoorSkins";
import type { DoorEndpointInfo } from "../network/messages";
import type { DoorEndpointView, DoorState, QuaternionPayload, Vector3Payload } from "./types";

/** Server-endpoint-aligned door presentation. Local +X is the inward normal, local +Z the leaf axis. */
export class DoorView implements DoorEndpointView {
  public readonly root = new Group();
  public readonly id: string;
  public readonly localPosition: Vector3Payload;
  public readonly localRotation: QuaternionPayload;

  private readonly leafPivot = new Group();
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
    this.root.add(this.leafPivot);
  }

  public get state(): DoorState {
    return this.currentState;
  }

  public setState(state: DoorState): void {
    this.currentState = state;
    // A blocked door stays open and passable until the obstruction is gone.
    this.targetAngle = state === "Closed" || state === "Closing" ? 0 : Math.PI / 2;
  }

  public update(deltaSeconds: number): void {
    this.currentAngle = MathUtils.damp(this.currentAngle, this.targetAngle, 9, deltaSeconds);
    this.leafPivot.rotation.y = this.currentAngle;
  }
}
