import {
  BoxGeometry,
  CanvasTexture,
  CylinderGeometry,
  Matrix4,
  Mesh,
  MeshStandardMaterial,
  PlaneGeometry,
  RepeatWrapping,
  SRGBColorSpace,
} from "three";
import type { BufferGeometry, Material, Object3D } from "three";
import { mergeGeometries } from "three/examples/jsm/utils/BufferGeometryUtils.js";

export type Size = readonly [width: number, height: number, depth: number];
export type Position = readonly [x: number, y: number, z: number];
export type Painter = (context: CanvasRenderingContext2D, width: number, height: number) => void;

/** Building blocks shared by the interiors: cached shapes, painted textures and merging of static parts. */
export class InteriorKit {
  private readonly geometries = new Map<string, BufferGeometry>();
  private readonly textures: CanvasTexture[] = [];
  private readonly materials: Material[] = [];

  public dispose(): void {
    for (const resource of [...this.geometries.values(), ...this.textures, ...this.materials]) {
      resource.dispose();
    }
  }

  public own<TMaterial extends Material>(material: TMaterial): TMaterial {
    this.materials.push(material);
    return material;
  }

  public matte(color: number, roughness = 0.95): MeshStandardMaterial {
    return this.own(new MeshStandardMaterial({ color, roughness }));
  }

  public painted(painter: Painter, roughness: number): MeshStandardMaterial {
    return this.own(new MeshStandardMaterial({ map: this.texture(painter), roughness }));
  }

  /** A picture with a transparent background, for writing on walls and signs. */
  public decal(painter: Painter, width: number, height: number, color = 0xffffff): MeshStandardMaterial {
    return this.own(new MeshStandardMaterial({
      map: this.texture(painter, width, height),
      color,
      roughness: 0.95,
      transparent: true,
      depthWrite: false,
      polygonOffset: true,
      polygonOffsetFactor: -2,
    }));
  }

  public texture(painter: Painter, width = 256, height = 256): CanvasTexture {
    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext("2d");
    if (context === null) {
      throw new Error("Could not create a texture canvas.");
    }
    painter(context, width, height);
    const texture = new CanvasTexture(canvas);
    texture.colorSpace = SRGBColorSpace;
    texture.wrapS = RepeatWrapping;
    texture.wrapT = RepeatWrapping;
    texture.anisotropy = 4;
    this.textures.push(texture);
    return texture;
  }

  public geometry(key: string, create: () => BufferGeometry): BufferGeometry {
    let geometry = this.geometries.get(key);
    if (geometry === undefined) {
      geometry = create();
      this.geometries.set(key, geometry);
    }
    return geometry;
  }

  /** A box whose texture keeps its real size: one tile per metre. */
  public box(parent: Object3D, size: Size, position: Position, material: Material, castShadow = true): Mesh {
    return this.place(parent, this.geometry(`box:${size.join()}`, () => createTiledBox(size)), position, material, castShadow);
  }

  public cylinder(parent: Object3D, radius: number, height: number, position: Position, material: Material): Mesh {
    const geometry = this.geometry(`cylinder:${radius}:${height}`, () => new CylinderGeometry(radius, radius, height, 10));
    return this.place(parent, geometry, position, material, false);
  }

  /** A picture facing +Z before rotation. */
  public plane(parent: Object3D, width: number, height: number, position: Position, material: Material): Mesh {
    const geometry = this.geometry(`plane:${width}:${height}`, () => new PlaneGeometry(width, height));
    return this.place(parent, geometry, position, material, false);
  }

  public place(
    parent: Object3D,
    geometry: BufferGeometry,
    position: Position,
    material: Material,
    castShadow: boolean,
  ): Mesh {
    const mesh = new Mesh(geometry, material);
    mesh.position.set(...position);
    mesh.castShadow = castShadow;
    mesh.receiveShadow = true;
    parent.add(mesh);
    return mesh;
  }
}

/**
 * Replaces all meshes below the root with one mesh per material, which saves most of the draw calls.
 * Call it before adding anything that moves or shines. The caller disposes the returned geometries.
 */
export function mergeStaticMeshes(root: Object3D): BufferGeometry[] {
  root.updateMatrixWorld(true);
  const toRoot = new Matrix4().copy(root.matrixWorld).invert();
  const batches = new Map<string, { material: Material; castShadow: boolean; parts: BufferGeometry[] }>();
  root.traverse((object) => {
    if (!(object instanceof Mesh)) {
      return;
    }
    const material = object.material as Material;
    const key = `${material.uuid}:${object.castShadow}`;
    let batch = batches.get(key);
    if (batch === undefined) {
      batch = { material, castShadow: object.castShadow, parts: [] };
      batches.set(key, batch);
    }
    batch.parts.push((object.geometry as BufferGeometry).clone()
      .applyMatrix4(new Matrix4().multiplyMatrices(toRoot, object.matrixWorld)));
  });

  root.clear();
  return [...batches.values()].map(({ material, castShadow, parts }) => {
    const geometry = mergeGeometries(parts);
    for (const part of parts) {
      part.dispose();
    }
    const mesh = new Mesh(geometry, material);
    mesh.castShadow = castShadow;
    mesh.receiveShadow = true;
    root.add(mesh);
    return geometry;
  });
}

function createTiledBox([width, height, depth]: Size): BufferGeometry {
  const geometry = new BoxGeometry(width, height, depth);
  const uv = geometry.getAttribute("uv");
  const faces = [[depth, height], [depth, height], [width, depth], [width, depth], [width, height], [width, height]] as const;
  faces.forEach(([u, v], face) => {
    for (let index = face * 4; index < face * 4 + 4; index += 1) {
      uv.setXY(index, uv.getX(index) * u, uv.getY(index) * v);
    }
  });
  return geometry;
}

/** A stable number for a text, so that the same section always looks the same. */
export function hash(text: string): number {
  let value = 2166136261;
  for (let index = 0; index < text.length; index += 1) {
    value = Math.imul(value ^ text.charCodeAt(index), 16777619);
  }
  return value >>> 0;
}

export function pick<T>(values: readonly T[], index: number): T {
  return values[index % values.length] as T;
}

/** Dirt and wear; most painters end with it. */
export function age(context: CanvasRenderingContext2D, width: number, height: number, strength: number): void {
  for (let index = 0; index < 900; index += 1) {
    const alpha = Math.random() * strength;
    context.fillStyle = Math.random() < 0.7 ? `rgba(15, 10, 5, ${alpha})` : `rgba(190, 180, 150, ${alpha * 0.4})`;
    context.fillRect(Math.random() * width, Math.random() * height, 1 + Math.random() * 3, 1 + Math.random() * 3);
  }
}
