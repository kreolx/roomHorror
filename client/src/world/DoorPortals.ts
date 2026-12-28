import {
  FramebufferTexture,
  Frustum,
  Matrix4,
  Scene,
  ShaderMaterial,
  Sphere,
  Vector2,
  Vector3,
  Vector4,
} from "three";
import type { PerspectiveCamera } from "three";
import type { Renderer } from "../engine/Renderer";
import { DOOR_OPENING, PASSAGE_DARKNESS, PASSAGE_DEPTH } from "./DoorView";
import type { SectionManager } from "./SectionManager";
import type { DoorEndpointView } from "./types";

/** Every view through a door draws a whole section again, so only the nearest ones are live. */
const MAX_VIEWS = 2;
const MAX_DISTANCE = 20;
const HALF_TURN = new Matrix4().makeRotationY(Math.PI);

interface PortalSlot {
  texture: FramebufferTexture;
  readonly material: ShaderMaterial;
  /**
   * The same objects in a scene of their own. Three.js keeps the light setup per scene: with one scene the setup
   * would change twice per frame, and every material would look for its shader again each time.
   */
  readonly scene: Scene;
}

/** Where a point in front of a door is on its other side. */
export function positionThroughDoor(near: DoorEndpointView, far: DoorEndpointView, position: Vector3): Vector3 {
  return position.clone().applyMatrix4(throughDoor(near, far));
}

/** The transform from the space in front of a door to the space behind its other side. */
function throughDoor(near: DoorEndpointView, far: DoorEndpointView): Matrix4 {
  near.root.updateMatrix();
  far.root.updateMatrix();
  return new Matrix4().copy(near.root.matrix).invert().premultiply(HALF_TURN).premultiply(far.root.matrix);
}

/**
 * Draws what is behind open doors. Sections share coordinates and are not neighbours in space, so the section behind
 * a door is drawn with a camera moved to the other side of that door, and the picture is put into the doorway.
 */
export class DoorPortals {
  private readonly slots: PortalSlot[] = [];
  private readonly frustum = new Frustum();
  private readonly size = new Vector2();

  /** Call after everything has moved. `show` leaves only the content of one section visible. */
  public render(
    renderer: Renderer,
    scene: Scene,
    camera: PerspectiveCamera,
    sections: SectionManager,
    show: (sectionId: string) => void,
  ): void {
    for (const door of sections.allDoors()) {
      door.passage.material = PASSAGE_DARKNESS;
    }
    const views = this.selectViews(camera, sections);
    if (views.length === 0) {
      return;
    }

    renderer.drawingBufferSize(this.size);
    const position = camera.position.clone();
    const quaternion = camera.quaternion.clone();
    const world = camera.matrixWorld.clone();
    const viewMatrix = camera.matrixWorldInverse.clone();
    const scale = new Vector3();
    views.forEach(({ near, far }, index) => {
      const slot = this.prepareSlot(index, scene);
      const area = this.screenArea(near, renderer.domElement, camera.projectionMatrix, viewMatrix);

      throughDoor(near, far).multiply(world).decompose(camera.position, camera.quaternion, scale);
      show(far.sectionId);
      // Its leaf and dark passage would stand between the moved camera and the section.
      far.setPassable(true);
      renderer.renderTo(slot.texture, area, slot.scene, camera);
      far.setPassable(false);
    });
    camera.position.copy(position);
    camera.quaternion.copy(quaternion);
    camera.updateMatrixWorld();
    show(sections.activeId);
    views.forEach(({ near }, index) => {
      near.passage.material = this.slots[index]?.material ?? PASSAGE_DARKNESS;
    });
  }

  public dispose(): void {
    for (const { texture, material } of this.slots) {
      texture.dispose();
      material.dispose();
    }
  }

  private selectViews(camera: PerspectiveCamera, sections: SectionManager): { near: DoorEndpointView; far: DoorEndpointView }[] {
    camera.updateMatrixWorld();
    this.frustum.setFromProjectionMatrix(new Matrix4().multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse));
    const views: { near: DoorEndpointView; far: DoorEndpointView; distance: number }[] = [];
    for (const near of sections.activeDoors()) {
      const far = near.isAjar ? sections.otherSide(near) : null;
      const center = near.root.position.clone().setY(DOOR_OPENING.height / 2);
      const distance = center.distanceTo(camera.position);
      if (far !== null && distance < MAX_DISTANCE && this.frustum.intersectsSphere(new Sphere(center, 1.4))) {
        views.push({ near, far, distance });
      }
    }
    return views.sort((left, right) => left.distance - right.distance).slice(0, MAX_VIEWS);
  }

  /** The slot with a texture of the current screen size. */
  private prepareSlot(index: number, scene: Scene): PortalSlot {
    let slot = this.slots[index];
    if (slot === undefined) {
      slot = {
        texture: new FramebufferTexture(this.size.x, this.size.y),
        material: createPassageMaterial(),
        scene: new Scene(),
      };
      slot.scene.background = scene.background;
      slot.scene.fog = scene.fog;
      slot.scene.children = scene.children;
      this.slots[index] = slot;
    } else if (slot.texture.image.width !== this.size.x || slot.texture.image.height !== this.size.y) {
      slot.texture.dispose();
      slot.texture = new FramebufferTexture(this.size.x, this.size.y);
    }
    const { picture, resolution } = slot.material.uniforms;
    if (picture !== undefined && resolution !== undefined) {
      picture.value = slot.texture;
      (resolution.value as Vector2).copy(this.size);
    }
    return slot;
  }

  /** The rectangle of a doorway on the screen; the whole screen when the camera stands in it. */
  private screenArea(door: DoorEndpointView, canvas: HTMLCanvasElement, projection: Matrix4, view: Matrix4): Vector4 {
    const { clientWidth: width, clientHeight: height } = canvas;
    let [left, bottom, right, top] = [width, height, 0, 0];
    for (const side of [-1, 1]) {
      for (const y of [0, DOOR_OPENING.height]) {
        const corner = new Vector3(-PASSAGE_DEPTH, y, side * DOOR_OPENING.width / 2)
          .applyMatrix4(door.root.matrix)
          .applyMatrix4(view);
        if (corner.z > -0.1) {
          return new Vector4(0, 0, width, height);
        }
        corner.applyMatrix4(projection);
        left = Math.min(left, (corner.x + 1) / 2 * width);
        right = Math.max(right, (corner.x + 1) / 2 * width);
        bottom = Math.min(bottom, (corner.y + 1) / 2 * height);
        top = Math.max(top, (corner.y + 1) / 2 * height);
      }
    }
    left = Math.max(0, Math.floor(left) - 1);
    bottom = Math.max(0, Math.floor(bottom) - 1);
    return new Vector4(
      left, bottom, Math.max(1, Math.min(width, Math.ceil(right) + 1) - left), Math.max(1, Math.min(height, Math.ceil(top) + 1) - bottom),
    );
  }
}

/** The picture was taken for the whole screen, so every pixel of the doorway takes its own place from it. */
function createPassageMaterial(): ShaderMaterial {
  return new ShaderMaterial({
    uniforms: { picture: { value: null }, resolution: { value: new Vector2() } },
    vertexShader: "void main() { gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }",
    fragmentShader: `
      uniform sampler2D picture;
      uniform vec2 resolution;
      void main() {
        gl_FragColor = vec4(texture2D(picture, gl_FragCoord.xy / resolution).rgb, 1.0);
      }`,
  });
}
