import { Group } from "three";
import type { BufferGeometry, PointLight } from "three";
import type { WorldSectionPreparePayload } from "../network/messages";
import { ApartmentInterior } from "./ApartmentInterior";
import { CorridorInterior } from "./CorridorInterior";
import { DoorSkins } from "./DoorSkins";
import { DoorView } from "./DoorView";
import type { ElevatorDoors } from "./ElevatorDoors";
import { hash } from "./InteriorKit";
import type { SectionView } from "./types";

export const EXIT_CORRIDOR_TEMPLATE = "corridor-exit-graybox";
const TRADER_CORRIDOR_TEMPLATE = "corridor-trader-graybox";

/** Builds section views from server templates and door transforms. No gameplay links are inferred here. */
export class SectionFactory {
  private readonly apartment = new ApartmentInterior();
  private readonly corridor = new CorridorInterior();
  private readonly doorSkins = new DoorSkins();

  public createSection(payload: WorldSectionPreparePayload): SectionView {
    const { sectionId, doorEndpoints, templateId } = payload;
    const group = new Group();
    group.name = `section:${sectionId}`;
    const isCorridor = payload.sectionType === "Corridor";
    const floor = parseFloor(sectionId);
    const parts: { lamps: PointLight[]; geometries: BufferGeometry[]; elevatorDoors?: ElevatorDoors } = isCorridor
      ? this.corridor.build(group, sectionId, floor, templateId === EXIT_CORRIDOR_TEMPLATE, templateId === TRADER_CORRIDOR_TEMPLATE)
      : this.apartment.build(group, sectionId);

    const doors = doorEndpoints.map((endpoint, index) => new DoorView(endpoint, sectionId, isCorridor
      ? this.doorSkins.createEntrance(((floor ?? 1) - 1) * doorEndpoints.length + index + 1, hash(endpoint.endpointId))
      : this.doorSkins.createRoomSide()));
    group.add(...doors.map((door) => door.root));
    return {
      group,
      doorEndpoints: doors,
      lamps: parts.lamps,
      elevatorDoors: parts.elevatorDoors ?? null,
      dispose: () => {
        for (const resource of [...parts.geometries, ...parts.lamps]) {
          resource.dispose();
        }
      },
    };
  }

  public dispose(): void {
    this.apartment.dispose();
    this.corridor.dispose();
    this.doorSkins.dispose();
  }
}

/** Section IDs start with "type:floor". Only decoration depends on it, so an unknown form is not an error. */
function parseFloor(sectionId: string): number | null {
  const floor = Number.parseInt(sectionId.split(":")[1] ?? "", 10);
  return Number.isInteger(floor) ? floor : null;
}
