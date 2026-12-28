import type { Scene, Vector3 } from "three";
import type { MovementDoor, MovementWorld } from "../gameplay/movement";
import type { DoorStatePayload, ElevatorStatePayload, WorldSectionPreparePayload } from "../network/messages";
import { EXIT_CORRIDOR_TEMPLATE, SectionFactory } from "./SectionFactory";
import type { DoorEndpointView, SectionType, SectionView } from "./types";

/** The server resends a section before it is needed again, so older ones can be dropped safely. */
const MAX_CACHED_SECTIONS = 12;
const DOORWAY_DISTANCE = 0.5;
/** Cosine of the angle from the view direction, about 50 degrees to each side. */
const MIN_DOOR_FACING = 0.64;

interface CachedSection {
  readonly view: SectionView;
  readonly type: SectionType;
  readonly hasStreetExit: boolean;
  readonly lampIntensities: readonly number[];
}

/** Owns loaded sections and their doors, and shows only the one the player is in. */
export class SectionManager {
  private readonly factory = new SectionFactory();
  // Map order is the usage order: the least recently used section comes first.
  private readonly sections = new Map<string, CachedSection>();
  private readonly doors = new Map<string, DoorEndpointView>();
  private readonly doorRevisions = new Map<string, number>();
  /** The latest known state of every elevator; it arrives right after its section. */
  private readonly elevators = new Map<string, ElevatorStatePayload>();
  private activeSectionId = "";
  private time = 0;

  public constructor(private readonly scene: Scene) {}

  /** Draws one section of each type while the page loads, because building their shaders later freezes the game. */
  public warmUp(draw: () => void): void {
    for (const sectionType of ["Corridor", "Apartment"] as const) {
      const view = this.factory.createSection({
        sectionId: "warm-up",
        sectionType,
        templateId: "",
        doorEndpoints: [{ endpointId: "warm-up", localPosition: { x: 0, y: 0, z: 0 }, localRotation: { x: 0, y: 0, z: 0, w: 1 } }],
      });
      view.group.traverse((object) => {
        object.frustumCulled = false;
      });
      this.scene.add(view.group);
      draw();
      this.scene.remove(view.group);
      view.dispose();
    }
  }

  /** Creates the section if needed; returns true when it was new. */
  public prepare(payload: WorldSectionPreparePayload): boolean {
    const cached = this.sections.get(payload.sectionId);
    if (cached !== undefined) {
      this.touch(payload.sectionId, cached);
      return false;
    }

    const view = this.factory.createSection(payload);
    const section: CachedSection = {
      view,
      lampIntensities: view.lamps.map((lamp) => lamp.intensity),
      type: payload.sectionType,
      hasStreetExit: payload.templateId === EXIT_CORRIDOR_TEMPLATE,
    };
    this.sections.set(payload.sectionId, section);
    for (const door of section.view.doorEndpoints) {
      this.doors.set(door.id, door);
    }
    section.view.group.visible = payload.sectionId === this.activeSectionId;
    this.scene.add(section.view.group);
    this.evict();
    return true;
  }

  public activate(sectionId: string): void {
    this.activeSectionId = sectionId;
    const active = this.sections.get(sectionId);
    if (active !== undefined) {
      this.touch(sectionId, active);
    }
    this.show(sectionId);
  }

  /** Shows one section without making it the current one: all of them share the same coordinates. */
  public show(sectionId: string): void {
    for (const [id, section] of this.sections) {
      section.view.group.visible = id === sectionId;
    }
  }

  public get activeId(): string {
    return this.activeSectionId;
  }

  public get activeType(): SectionType {
    return this.sections.get(this.activeSectionId)?.type ?? "Corridor";
  }

  public allDoors(): Iterable<DoorEndpointView> {
    return this.doors.values();
  }

  public activeDoors(): readonly DoorEndpointView[] {
    return this.sections.get(this.activeSectionId)?.view.doorEndpoints ?? [];
  }

  /** The door a passage leads to, if its section is loaded. */
  public otherSide(door: DoorEndpointView): DoorEndpointView | null {
    if (door.linkId !== null) {
      for (const candidate of this.doors.values()) {
        if (candidate !== door && candidate.linkId === door.linkId) {
          return candidate;
        }
      }
    }
    return null;
  }

  /** Finds the open door next to a position which leads to a section. */
  public findPassage(position: Vector3, targetSectionId: string): readonly [DoorEndpointView, DoorEndpointView] | null {
    for (const near of this.activeDoors()) {
      const far = this.otherSide(near);
      if (far?.sectionId === targetSectionId && near.root.position.distanceTo(position) < 1) {
        return [near, far];
      }
    }
    return null;
  }

  public get hasStreetExit(): boolean {
    return this.sections.get(this.activeSectionId)?.hasStreetExit ?? false;
  }

  /** Returns the door when it changed its state in front of the player. */
  public applyDoorState(payload: DoorStatePayload): DoorEndpointView | null {
    const door = this.doors.get(payload.endpointId);
    const knownRevision = this.doorRevisions.get(payload.endpointId);
    if (door === undefined || payload.revision <= (knownRevision ?? -1)) {
      return null;
    }
    const isChange = knownRevision !== undefined && door.state !== payload.state;
    this.doorRevisions.set(payload.endpointId, payload.revision);
    door.setState(payload.state, payload.linkId);
    return isChange && door.sectionId === this.activeSectionId ? door : null;
  }

  /** Returns true when the doors have started to move in front of the player. */
  public applyElevatorState(payload: ElevatorStatePayload): boolean {
    const known = this.elevators.get(payload.elevatorId);
    this.elevators.set(payload.elevatorId, payload);
    const isVisible = payload.elevatorId === elevatorOf(this.activeSectionId);
    for (const [id, section] of this.sections) {
      if (elevatorOf(id) === payload.elevatorId) {
        section.view.elevatorDoors?.setRide(payload.direction, payload.state === "Moving", !isVisible || known === undefined);
      }
    }
    return isVisible && known !== undefined && known.state !== payload.state;
  }

  public get isElevatorClosed(): boolean {
    return this.elevators.get(elevatorOf(this.activeSectionId))?.state === "Moving";
  }

  /** Collision data of the current section with live door states. */
  public movementWorld(): MovementWorld {
    const section = this.sections.get(this.activeSectionId);
    return {
      sectionType: this.activeType,
      doors: section?.view.doorEndpoints.map(toMovementDoor) ?? [],
      isElevatorClosed: this.isElevatorClosed,
    };
  }

  /** Finds the nearest reachable door the player looks at; in a doorway the direction does not matter. */
  public findDoorInView(position: Vector3, viewDirection: Vector3, maxDistance: number): DoorEndpointView | null {
    const viewLength = Math.hypot(viewDirection.x, viewDirection.z);
    let nearest: DoorEndpointView | null = null;
    let nearestDistance = maxDistance;
    for (const door of this.sections.get(this.activeSectionId)?.view.doorEndpoints ?? []) {
      const toDoorX = door.localPosition.x - position.x;
      const toDoorZ = door.localPosition.z - position.z;
      const distance = Math.hypot(toDoorX, toDoorZ);
      const facing = (toDoorX * viewDirection.x + toDoorZ * viewDirection.z) / (distance * viewLength);
      if (distance < nearestDistance && (distance < DOORWAY_DISTANCE || facing > MIN_DOOR_FACING)) {
        nearest = door;
        nearestDistance = distance;
      }
    }
    return nearest;
  }

  /** Asks for new shadows in a section where something has moved; without an argument, in all of them. */
  public refreshShadows(sectionId?: string): void {
    for (const [id, section] of this.sections) {
      if (sectionId === undefined || id === sectionId) {
        for (const lamp of section.view.lamps) {
          lamp.shadow.needsUpdate = true;
        }
      }
    }
  }

  public update(deltaSeconds: number): void {
    this.time += deltaSeconds;
    const active = this.sections.get(this.activeSectionId);
    active?.view.lamps.forEach((lamp, index) => {
      lamp.intensity = (active.lampIntensities[index] ?? 0) * flicker(this.time + index * 37);
    });
    for (const [id, { view }] of this.sections) {
      if (view.elevatorDoors?.isMoving === true) {
        this.refreshShadows(id);
      }
      view.elevatorDoors?.update(deltaSeconds);
    }
    active?.view.elevatorDoors?.runShaft(deltaSeconds);
    // Doors of other sections can be seen through an open door.
    for (const door of this.doors.values()) {
      if (door.isMoving) {
        this.refreshShadows(door.sectionId);
      }
      door.update(deltaSeconds);
    }
  }

  public clear(): void {
    this.activeSectionId = "";
    this.elevators.clear();
    for (const id of [...this.sections.keys()]) {
      this.remove(id);
    }
  }

  public dispose(): void {
    this.clear();
    this.factory.dispose();
  }

  private touch(id: string, section: CachedSection): void {
    this.sections.delete(id);
    this.sections.set(id, section);
  }

  private evict(): void {
    for (const id of [...this.sections.keys()]) {
      if (this.sections.size <= MAX_CACHED_SECTIONS) {
        return;
      }
      if (id !== this.activeSectionId) {
        this.remove(id);
      }
    }
  }

  private remove(id: string): void {
    const section = this.sections.get(id);
    if (section === undefined) {
      return;
    }
    this.scene.remove(section.view.group);
    for (const door of section.view.doorEndpoints) {
      this.doors.delete(door.id);
      this.doorRevisions.delete(door.id);
    }
    section.view.dispose();
    this.elevators.delete(elevatorOf(id));
    this.sections.delete(id);
  }
}

function elevatorOf(sectionId: string): string {
  return `${sectionId}:elevator`;
}

/** Bad wiring: a steady light which sags for a moment every few seconds. It never strobes. */
function flicker(time: number): number {
  const sag = Math.max(0, Math.sin(time * 0.9) * Math.sin(time * 0.37 + 1) - 0.72) / 0.28;
  return 1 - 0.55 * sag + 0.03 * Math.sin(time * 11);
}

function toMovementDoor(door: DoorEndpointView): MovementDoor {
  // The inward normal is the local +X axis of a door rotated around Y only.
  const { y, w } = door.localRotation;
  return {
    x: door.localPosition.x,
    z: door.localPosition.z,
    normalX: 1 - 2 * y * y,
    normalZ: -2 * y * w,
    state: door.state,
  };
}
