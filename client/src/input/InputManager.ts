import type { TouchControls } from "./TouchControls";

export type GameAction = "strike" | "loadBaton" | "throwGrenade" | "setTrap" | "buy1" | "buy2" | "buy3";

const ACTION_KEYS: Readonly<Record<string, GameAction>> = {
  KeyT: "loadBaton", KeyG: "throwGrenade", KeyX: "setTrap", Digit1: "buy1", Digit2: "buy2", Digit3: "buy3",
};

export interface InputSnapshot {
  /** Normalized local movement axes in the range [-1, 1]. */
  readonly forward: number;
  readonly strafe: number;
  /** Per-frame look deltas in logical pixels; CharacterController applies sensitivity. */
  readonly look: { x: number; y: number };
  readonly sprint: boolean;
  readonly interactPressed: boolean;
  readonly interactHeld: boolean;
  readonly elevatorUpPressed: boolean;
  readonly elevatorDownPressed: boolean;
  readonly flashlightPressed: boolean;
  readonly batteryPressed: boolean;
  readonly waterPressed: boolean;
  /** Everything else that happens once per press. */
  readonly actions: ReadonlySet<GameAction>;
  readonly pointerLocked: boolean;
  readonly touchActive: boolean;
}

/** Keyboard, pointer-lock mouse, and optional touch controls merged into one frame snapshot. */
export class InputManager {
  private readonly abortController = new AbortController();
  private readonly keys = new Set<string>();
  private pointerLocked = false;
  private lookX = 0;
  private lookY = 0;
  private interactPressed = false;
  private elevatorUpPressed = false;
  private elevatorDownPressed = false;
  private flashlightPressed = false;
  private batteryPressed = false;
  private waterPressed = false;
  private readonly actions = new Set<GameAction>();

  public constructor(
    private readonly canvas: HTMLCanvasElement,
    private readonly touchControls?: TouchControls,
  ) {
    const signal = this.abortController.signal;
    document.addEventListener("keydown", this.handleKeyDown, { signal });
    document.addEventListener("mousedown", this.handleMouseDown, { signal });
    document.addEventListener("keyup", this.handleKeyUp, { signal });
    document.addEventListener("mousemove", this.handleMouseMove, { signal });
    document.addEventListener("pointerlockchange", this.handlePointerLockChange, { signal });
    window.addEventListener("blur", this.clearKeyboard, { signal });
    this.canvas.addEventListener("click", this.handleCanvasClick, { signal });
  }

  public get isPointerLocked(): boolean {
    return this.pointerLocked;
  }

  public get usesTouch(): boolean {
    return this.touchControls?.active ?? false;
  }

  public consumeSnapshot(): InputSnapshot {
    const touch = this.touchControls?.consumeSnapshot();
    const keyboardEnabled = this.pointerLocked;
    let forward = keyboardEnabled
      ? Number(this.keys.has("KeyW")) - Number(this.keys.has("KeyS"))
      : 0;
    let strafe = keyboardEnabled
      ? Number(this.keys.has("KeyD")) - Number(this.keys.has("KeyA"))
      : 0;

    if (touch !== undefined) {
      forward += touch.forward;
      strafe += touch.strafe;
    }

    const movementLength = Math.hypot(forward, strafe);
    if (movementLength > 1) {
      forward /= movementLength;
      strafe /= movementLength;
    }

    const snapshot: InputSnapshot = {
      forward,
      strafe,
      look: {
        x: this.lookX + (touch?.look.x ?? 0),
        y: this.lookY + (touch?.look.y ?? 0),
      },
      sprint: (keyboardEnabled && (this.keys.has("ShiftLeft") || this.keys.has("ShiftRight")))
        || (touch?.sprint ?? false),
      interactPressed: this.interactPressed || (touch?.interactPressed ?? false),
      interactHeld: (keyboardEnabled && this.keys.has("KeyE")) || (touch?.interactHeld ?? false),
      elevatorUpPressed: this.elevatorUpPressed || (touch?.elevatorUpPressed ?? false),
      elevatorDownPressed: this.elevatorDownPressed || (touch?.elevatorDownPressed ?? false),
      flashlightPressed: this.flashlightPressed || (touch?.flashlightPressed ?? false),
      batteryPressed: this.batteryPressed || (touch?.batteryPressed ?? false),
      waterPressed: this.waterPressed || (touch?.waterPressed ?? false),
      actions: new Set([...this.actions, ...(touch?.actions ?? [])]),
      pointerLocked: this.pointerLocked,
      touchActive: this.touchControls?.active ?? false,
    };

    this.lookX = 0;
    this.lookY = 0;
    this.interactPressed = false;
    this.elevatorUpPressed = false;
    this.elevatorDownPressed = false;
    this.flashlightPressed = false;
    this.batteryPressed = false;
    this.waterPressed = false;
    this.actions.clear();
    return snapshot;
  }

  public requestPointerLock(): void {
    if (this.pointerLocked || this.usesTouch) {
      return;
    }
    try {
      void Promise.resolve(this.canvas.requestPointerLock()).catch(() => {
        // Browsers may reject pointer lock outside a user gesture; the next click can retry.
      });
    } catch {
      // Pointer Lock API is optional on older browsers.
    }
  }

  /** Releases everything that is held, for when key-up events may never arrive. */
  public releaseAll(): void {
    this.clearKeyboard();
    this.touchControls?.releaseAll();
  }

  public dispose(): void {
    this.abortController.abort();
    this.clearKeyboard();
  }

  private readonly handleKeyDown = (event: KeyboardEvent): void => {
    if (event.code === "Escape") {
      if (document.pointerLockElement === this.canvas) {
        document.exitPointerLock();
      }
      return;
    }
    if (!this.pointerLocked || this.isEditableTarget(event.target)) {
      return;
    }

    if (["KeyW", "KeyA", "KeyS", "KeyD", "ShiftLeft", "ShiftRight", "KeyE", "KeyF", "KeyR", "KeyQ", "ArrowUp", "ArrowDown"].includes(event.code)) {
      event.preventDefault();
    }
    this.keys.add(event.code);
    const action = ACTION_KEYS[event.code];
    if (!event.repeat && action !== undefined) {
      this.actions.add(action);
    }
    if (!event.repeat && event.code === "KeyE") {
      this.interactPressed = true;
    }
    if (!event.repeat && event.code === "KeyF") {
      this.flashlightPressed = true;
    }
    if (!event.repeat && event.code === "KeyR") {
      this.batteryPressed = true;
    }
    if (!event.repeat && event.code === "KeyQ") {
      this.waterPressed = true;
    }
    if (!event.repeat && event.code === "ArrowUp") {
      this.elevatorUpPressed = true;
    }
    if (!event.repeat && event.code === "ArrowDown") {
      this.elevatorDownPressed = true;
    }
  };

  private readonly handleMouseDown = (event: MouseEvent): void => {
    // The click that captures the mouse comes before the lock, so it is not a strike.
    if (this.pointerLocked && event.button === 0) {
      this.actions.add("strike");
    }
  };

  private readonly handleKeyUp = (event: KeyboardEvent): void => {
    this.keys.delete(event.code);
  };

  private readonly handleMouseMove = (event: MouseEvent): void => {
    if (!this.pointerLocked) {
      return;
    }
    this.lookX += event.movementX;
    this.lookY += event.movementY;
  };

  private readonly handlePointerLockChange = (): void => {
    this.pointerLocked = document.pointerLockElement === this.canvas;
    if (!this.pointerLocked) {
      this.clearKeyboard();
    }
    this.lookX = 0;
    this.lookY = 0;
    this.interactPressed = false;
    this.flashlightPressed = false;
    this.batteryPressed = false;
    this.waterPressed = false;
  };

  private readonly handleCanvasClick = (): void => {
    this.requestPointerLock();
  };

  private readonly clearKeyboard = (): void => {
    this.keys.clear();
    this.actions.clear();
    this.interactPressed = false;
    this.elevatorUpPressed = false;
    this.elevatorDownPressed = false;
    this.flashlightPressed = false;
    this.batteryPressed = false;
    this.waterPressed = false;
  };

  private isEditableTarget(target: EventTarget | null): boolean {
    return target instanceof Element
      && target.closest("input, textarea, select, button, [contenteditable='true']") !== null;
  }
}
