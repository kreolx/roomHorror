import type { GameAction } from "./InputManager";

export interface TouchInputSnapshot {
  readonly forward: number;
  readonly strafe: number;
  readonly look: { x: number; y: number };
  readonly sprint: boolean;
  readonly interactPressed: boolean;
  readonly interactHeld: boolean;
  readonly flashlightPressed: boolean;
  readonly batteryPressed: boolean;
  readonly waterPressed: boolean;
  readonly actions: ReadonlySet<GameAction>;
  readonly elevatorUpPressed: boolean;
  readonly elevatorDownPressed: boolean;
}

/** Edge-biased mobile controls; the transparent right look surface does not obscure the scene. */
export class TouchControls {
  private readonly abortController = new AbortController();
  private readonly joystick: HTMLDivElement;
  private readonly joystickKnob: HTMLDivElement;
  private joystickPointerId: number | null = null;
  private lookPointerId: number | null = null;
  private lastLookX = 0;
  private lastLookY = 0;
  private forward = 0;
  private strafe = 0;
  private lookX = 0;
  private lookY = 0;
  private sprintHeld = false;
  private joystickSprint = false;
  private interactPressed = false;
  private interactHeld = false;
  private flashlightPressed = false;
  private batteryPressed = false;
  private waterPressed = false;
  private readonly actions = new Set<GameAction>();
  private readonly actionButtons = new Map<GameAction, HTMLButtonElement>();
  private readonly batteryButton: HTMLButtonElement;
  private readonly waterButton: HTMLButtonElement;
  private elevatorUpPressed = false;
  private elevatorDownPressed = false;
  private readonly elevatorButtons: HTMLButtonElement[];
  private isActive = false;

  /** Starts hidden: over the lobby the look zone would swallow taps meant for its buttons. */
  public constructor(private readonly root: HTMLElement) {
    this.root.classList.add("touch-controls");
    this.root.innerHTML = `
      <div class="touch-look-zone" aria-hidden="true"></div>
      <div class="touch-joystick" aria-label="Movement joystick">
        <div class="touch-joystick-knob"></div>
      </div>
      <div class="touch-actions">
        <button class="touch-button touch-trade" data-action="buy1" type="button" hidden></button>
        <button class="touch-button touch-trade" data-action="buy2" type="button" hidden></button>
        <button class="touch-button touch-trade" data-action="buy3" type="button" hidden></button>
        <button class="touch-button" data-action="throwGrenade" type="button" aria-label="Throw a flashbang" hidden>THROW</button>
        <button class="touch-button" data-action="setTrap" type="button" aria-label="Set a flashbang as a trap" hidden>TRAP</button>
        <button class="touch-button" data-action="loadBaton" type="button" aria-label="Load a battery into the stun baton" hidden>CHARGE BATON</button>
        <button class="touch-button" data-action="strike" type="button" aria-label="Strike with the stun baton" hidden>STRIKE</button>
        <button class="touch-button touch-elevator-up" type="button" aria-label="Elevator up" hidden>▲ UP</button>
        <button class="touch-button touch-elevator-down" type="button" aria-label="Elevator down" hidden>▼ DOWN</button>
        <button class="touch-button touch-battery" type="button" aria-label="Insert a battery" hidden>BATTERY</button>
        <button class="touch-button touch-water" type="button" aria-label="Drink water" hidden>WATER</button>
        <button class="touch-button touch-interact" type="button" aria-label="Interact">INTERACT</button>
        <button class="touch-button touch-flashlight" type="button" aria-label="Toggle flashlight">LIGHT</button>
        <button class="touch-button touch-sprint" type="button" aria-label="Hold to sprint">SPRINT</button>
      </div>
    `;

    const joystick = this.root.querySelector<HTMLDivElement>(".touch-joystick");
    const knob = this.root.querySelector<HTMLDivElement>(".touch-joystick-knob");
    const lookZone = this.root.querySelector<HTMLDivElement>(".touch-look-zone");
    const interact = this.root.querySelector<HTMLButtonElement>(".touch-interact");
    const flashlight = this.root.querySelector<HTMLButtonElement>(".touch-flashlight");
    const sprint = this.root.querySelector<HTMLButtonElement>(".touch-sprint");
    const elevatorUp = this.root.querySelector<HTMLButtonElement>(".touch-elevator-up");
    const elevatorDown = this.root.querySelector<HTMLButtonElement>(".touch-elevator-down");
    const battery = this.root.querySelector<HTMLButtonElement>(".touch-battery");
    const water = this.root.querySelector<HTMLButtonElement>(".touch-water");
    if (battery === null || water === null || joystick === null || knob === null || lookZone === null || interact === null || flashlight === null || sprint === null
      || elevatorUp === null || elevatorDown === null) {
      throw new Error("Touch control markup could not be initialized.");
    }
    this.joystick = joystick;
    this.joystickKnob = knob;

    this.bindJoystick(joystick);
    this.bindLookZone(lookZone);
    this.bindInteractButton(interact);
    this.bindActionButton(flashlight, () => {
      this.flashlightPressed = true;
    });
    for (const button of this.root.querySelectorAll<HTMLButtonElement>("[data-action]")) {
      const action = button.dataset.action as GameAction;
      this.actionButtons.set(action, button);
      this.bindActionButton(button, () => {
        this.actions.add(action);
      });
    }
    this.batteryButton = battery;
    this.bindActionButton(battery, () => {
      this.batteryPressed = true;
    });
    this.waterButton = water;
    this.bindActionButton(water, () => {
      this.waterPressed = true;
    });
    this.elevatorButtons = [elevatorUp, elevatorDown];
    this.bindActionButton(elevatorUp, () => {
      this.elevatorUpPressed = true;
    });
    this.bindActionButton(elevatorDown, () => {
      this.elevatorDownPressed = true;
    });
    this.bindSprintButton(sprint);
    this.setActive(false);
  }

  /** Checks the primary pointer: laptops with a touchscreen still play with keyboard and mouse. */
  public static isTouchDevice(): boolean {
    return window.matchMedia("(pointer: coarse)").matches;
  }

  public get active(): boolean {
    return this.isActive;
  }

  public setActive(active: boolean): void {
    this.isActive = active;
    this.root.hidden = !active;
    if (!active) {
      this.releaseAll();
    }
  }

  public setElevatorVisible(visible: boolean): void {
    for (const button of this.elevatorButtons) {
      button.hidden = !visible;
    }
  }

  public setSupplies(batteries: number, water: number): void {
    this.batteryButton.hidden = batteries === 0;
    this.waterButton.hidden = water === 0;
  }

  public setActionVisible(action: GameAction, visible: boolean, text?: string): void {
    const button = this.actionButtons.get(action);
    if (button !== undefined) {
      button.hidden = !visible;
      if (text !== undefined && button.textContent !== text) {
        button.textContent = text;
      }
    }
  }

  public consumeSnapshot(): TouchInputSnapshot {
    const snapshot: TouchInputSnapshot = {
      forward: this.isActive ? this.forward : 0,
      strafe: this.isActive ? this.strafe : 0,
      look: {
        x: this.isActive ? this.lookX : 0,
        y: this.isActive ? this.lookY : 0,
      },
      sprint: this.isActive && (this.sprintHeld || this.joystickSprint),
      interactPressed: this.isActive && this.interactPressed,
      interactHeld: this.isActive && this.interactHeld,
      flashlightPressed: this.isActive && this.flashlightPressed,
      batteryPressed: this.isActive && this.batteryPressed,
      waterPressed: this.isActive && this.waterPressed,
      actions: new Set(this.isActive ? this.actions : []),
      elevatorUpPressed: this.isActive && this.elevatorUpPressed,
      elevatorDownPressed: this.isActive && this.elevatorDownPressed,
    };
    this.lookX = 0;
    this.lookY = 0;
    this.interactPressed = false;
    this.flashlightPressed = false;
    this.batteryPressed = false;
    this.waterPressed = false;
    this.elevatorUpPressed = false;
    this.elevatorDownPressed = false;
    this.actions.clear();
    return snapshot;
  }

  public dispose(): void {
    this.abortController.abort();
    this.releaseAll();
    this.root.replaceChildren();
    this.root.hidden = true;
  }

  private bindJoystick(element: HTMLDivElement): void {
    const signal = this.abortController.signal;
    element.addEventListener("pointerdown", (event: PointerEvent) => {
      if (!this.isActive || this.joystickPointerId !== null) {
        return;
      }
      event.preventDefault();
      this.joystickPointerId = event.pointerId;
      element.setPointerCapture(event.pointerId);
      this.updateJoystick(event);
    }, { signal });
    element.addEventListener("pointermove", (event: PointerEvent) => {
      if (event.pointerId === this.joystickPointerId) {
        event.preventDefault();
        this.updateJoystick(event);
      }
    }, { signal });
    const stop = (event: PointerEvent): void => {
      if (event.pointerId === this.joystickPointerId) {
        this.joystickPointerId = null;
        this.forward = 0;
        this.strafe = 0;
        this.joystickSprint = false;
        this.joystickKnob.style.transform = "translate(0px, 0px)";
      }
    };
    element.addEventListener("pointerup", stop, { signal });
    element.addEventListener("pointercancel", stop, { signal });
    element.addEventListener("lostpointercapture", stop, { signal });
  }

  private updateJoystick(event: PointerEvent): void {
    const bounds = this.joystick.getBoundingClientRect();
    const radius = Math.max(1, bounds.width * 0.32);
    let deltaX = event.clientX - (bounds.left + bounds.width / 2);
    let deltaY = event.clientY - (bounds.top + bounds.height / 2);
    const distance = Math.hypot(deltaX, deltaY);
    if (distance > radius) {
      const scale = radius / distance;
      deltaX *= scale;
      deltaY *= scale;
    }

    this.joystickKnob.style.transform = `translate(${deltaX.toFixed(1)}px, ${deltaY.toFixed(1)}px)`;
    const rawX = deltaX / radius;
    const rawForward = -deltaY / radius;
    const magnitude = Math.min(1, Math.hypot(rawX, rawForward));
    const deadZone = 0.12;
    if (magnitude <= deadZone) {
      this.forward = 0;
      this.strafe = 0;
      this.joystickSprint = false;
      return;
    }

    const scaledMagnitude = (magnitude - deadZone) / (1 - deadZone);
    this.strafe = rawX / magnitude * scaledMagnitude;
    this.forward = rawForward / magnitude * scaledMagnitude;
    this.joystickSprint = magnitude >= 0.92;
  }

  private bindLookZone(element: HTMLDivElement): void {
    const signal = this.abortController.signal;
    element.addEventListener("pointerdown", (event: PointerEvent) => {
      if (!this.isActive || this.lookPointerId !== null) {
        return;
      }
      event.preventDefault();
      this.lookPointerId = event.pointerId;
      this.lastLookX = event.clientX;
      this.lastLookY = event.clientY;
      element.setPointerCapture(event.pointerId);
    }, { signal });
    element.addEventListener("pointermove", (event: PointerEvent) => {
      if (event.pointerId !== this.lookPointerId) {
        return;
      }
      event.preventDefault();
      this.lookX += (event.clientX - this.lastLookX) * 1.35;
      this.lookY += (event.clientY - this.lastLookY) * 1.35;
      this.lastLookX = event.clientX;
      this.lastLookY = event.clientY;
    }, { signal });
    const stop = (event: PointerEvent): void => {
      if (event.pointerId === this.lookPointerId) {
        this.lookPointerId = null;
      }
    };
    element.addEventListener("pointerup", stop, { signal });
    element.addEventListener("pointercancel", stop, { signal });
    element.addEventListener("lostpointercapture", stop, { signal });
  }

  private bindInteractButton(element: HTMLButtonElement): void {
    const signal = this.abortController.signal;
    element.addEventListener("pointerdown", (event: PointerEvent) => {
      if (!this.isActive) {
        return;
      }
      event.preventDefault();
      event.stopPropagation();
      this.interactPressed = true;
      this.interactHeld = true;
      element.classList.add("is-held");
      element.setPointerCapture(event.pointerId);
    }, { signal });
    const stop = (event: PointerEvent): void => {
      event.preventDefault();
      event.stopPropagation();
      this.interactHeld = false;
      element.classList.remove("is-held");
    };
    element.addEventListener("pointerup", stop, { signal });
    element.addEventListener("pointercancel", stop, { signal });
    element.addEventListener("lostpointercapture", stop, { signal });
  }

  private bindActionButton(element: HTMLButtonElement, action: () => void): void {
    element.addEventListener("pointerdown", (event: PointerEvent) => {
      if (!this.isActive) {
        return;
      }
      event.preventDefault();
      event.stopPropagation();
      action();
    }, { signal: this.abortController.signal });
  }

  private bindSprintButton(element: HTMLButtonElement): void {
    const signal = this.abortController.signal;
    element.addEventListener("pointerdown", (event: PointerEvent) => {
      if (!this.isActive) {
        return;
      }
      event.preventDefault();
      event.stopPropagation();
      this.sprintHeld = true;
      element.classList.add("is-held");
      element.setPointerCapture(event.pointerId);
    }, { signal });
    const stop = (event: PointerEvent): void => {
      event.preventDefault();
      event.stopPropagation();
      this.sprintHeld = false;
      element.classList.remove("is-held");
    };
    element.addEventListener("pointerup", stop, { signal });
    element.addEventListener("pointercancel", stop, { signal });
    element.addEventListener("lostpointercapture", stop, { signal });
  }

  public releaseAll(): void {
    this.actions.clear();
    this.joystickPointerId = null;
    this.lookPointerId = null;
    this.forward = 0;
    this.strafe = 0;
    this.lookX = 0;
    this.lookY = 0;
    this.sprintHeld = false;
    this.joystickSprint = false;
    this.interactPressed = false;
    this.interactHeld = false;
    this.flashlightPressed = false;
    this.batteryPressed = false;
    this.waterPressed = false;
    this.elevatorUpPressed = false;
    this.elevatorDownPressed = false;
    this.joystickKnob.style.transform = "translate(0px, 0px)";
    this.root.querySelector(".touch-sprint")?.classList.remove("is-held");
    this.root.querySelector(".touch-interact")?.classList.remove("is-held");
  }
}
