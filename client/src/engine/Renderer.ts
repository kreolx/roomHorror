import {
  ACESFilmicToneMapping,
  Clock,
  PCFSoftShadowMap,
  PerspectiveCamera,
  Scene,
  SRGBColorSpace,
  WebGLRenderer,
} from "three";
import type { FramebufferTexture, Vector2, Vector4 } from "three";
import type { QualityProfile } from "./QualityProfiles";

export interface RenderFrame {
  readonly deltaSeconds: number;
  readonly elapsedSeconds: number;
  readonly frame: number;
}

export interface RendererCallbacks {
  onContextLost?: () => void;
  onContextRestored?: () => void;
}

export class Renderer {
  private readonly webglRenderer: WebGLRenderer;
  private readonly clock = new Clock(false);
  private readonly resizeObserver: ResizeObserver;
  private quality: QualityProfile | null = null;
  private animationFrame = 0;
  private frame = 0;
  private contextLost = false;
  private disposed = false;

  public constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly callbacks: RendererCallbacks = {},
  ) {
    this.webglRenderer = new WebGLRenderer({
      canvas,
      antialias: true,
      alpha: false,
      powerPreference: "high-performance",
    });
    this.webglRenderer.outputColorSpace = SRGBColorSpace;
    this.webglRenderer.toneMapping = ACESFilmicToneMapping;
    this.webglRenderer.toneMappingExposure = 0.9;
    this.webglRenderer.shadowMap.type = PCFSoftShadowMap;

    this.canvas.addEventListener("webglcontextlost", this.handleContextLost, false);
    this.canvas.addEventListener("webglcontextrestored", this.handleContextRestored, false);
    window.addEventListener("resize", this.resize);
    this.resizeObserver = new ResizeObserver(this.resize);
    this.resizeObserver.observe(this.canvas);
    this.resize();
  }

  public get domElement(): HTMLCanvasElement {
    return this.canvas;
  }

  public get currentQuality(): QualityProfile | null {
    return this.quality;
  }

  public drawingBufferSize(size: Vector2): Vector2 {
    return this.webglRenderer.getDrawingBufferSize(size);
  }

  /**
   * Draws a part of an extra picture (in CSS pixels from the bottom left corner) and copies the screen to a texture.
   * Call it from the frame update: the main picture is drawn over it. Unlike a render target it needs no
   * second variant of every shader, which would freeze the game for a moment.
   */
  public renderTo(texture: FramebufferTexture, area: Vector4, scene: Scene, camera: PerspectiveCamera): void {
    this.webglRenderer.setScissor(area);
    this.webglRenderer.setScissorTest(true);
    this.webglRenderer.render(scene, camera);
    this.webglRenderer.setScissorTest(false);
    this.webglRenderer.copyFramebufferToTexture(texture);
  }

  public setQuality(profile: QualityProfile): void {
    this.quality = profile;
    this.webglRenderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, profile.pixelRatio));
    this.webglRenderer.shadowMap.enabled = profile.shadows;
    this.webglRenderer.shadowMap.needsUpdate = true;
    // profile.postfx is intentionally only a capability flag until a postfx pipeline is added.
    this.resize();
  }

  public start(
    scene: Scene,
    camera: PerspectiveCamera,
    update: (frame: RenderFrame) => void,
  ): void {
    this.stop();
    this.clock.start();
    this.frame = 0;

    const renderFrame = (): void => {
      if (this.disposed) {
        return;
      }

      this.animationFrame = window.requestAnimationFrame(renderFrame);
      if (this.contextLost) {
        return;
      }

      const deltaSeconds = Math.min(this.clock.getDelta(), 0.1);
      this.frame += 1;
      this.resizeCamera(camera);
      update({
        deltaSeconds,
        elapsedSeconds: this.clock.elapsedTime,
        frame: this.frame,
      });
      this.webglRenderer.render(scene, camera);
    };

    renderFrame();
  }

  public stop(): void {
    if (this.animationFrame !== 0) {
      window.cancelAnimationFrame(this.animationFrame);
      this.animationFrame = 0;
    }
    this.clock.stop();
  }

  public dispose(): void {
    if (this.disposed) {
      return;
    }
    this.disposed = true;
    this.stop();
    this.resizeObserver.disconnect();
    window.removeEventListener("resize", this.resize);
    this.canvas.removeEventListener("webglcontextlost", this.handleContextLost);
    this.canvas.removeEventListener("webglcontextrestored", this.handleContextRestored);
    this.webglRenderer.dispose();
  }

  private readonly resize = (): void => {
    const width = Math.max(1, Math.floor(this.canvas.clientWidth || window.innerWidth));
    const height = Math.max(1, Math.floor(this.canvas.clientHeight || window.innerHeight));
    this.webglRenderer.setSize(width, height, false);
  };

  private resizeCamera(camera: PerspectiveCamera): void {
    const width = Math.max(1, this.canvas.clientWidth);
    const height = Math.max(1, this.canvas.clientHeight);
    const aspect = width / height;
    if (camera.aspect !== aspect) {
      camera.aspect = aspect;
      camera.updateProjectionMatrix();
    }
  }

  private readonly handleContextLost = (event: Event): void => {
    event.preventDefault();
    this.contextLost = true;
    this.clock.stop();
    this.callbacks.onContextLost?.();
  };

  private readonly handleContextRestored = (): void => {
    this.contextLost = false;
    if (this.quality !== null) {
      this.setQuality(this.quality);
    }
    this.clock.start();
    this.callbacks.onContextRestored?.();
  };
}
