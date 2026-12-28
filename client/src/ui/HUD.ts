export interface HUDState {
  readonly floor: number;
  readonly stamina: number;
  readonly maxStamina: number;
  readonly interactionPrompt: string;
  readonly flashlightCharge: number;
  readonly flashlightEnabled: boolean;
  readonly pointerLocked: boolean;
  readonly touchActive: boolean;
  readonly connectionState: string;
  /** Empty outside of a match. */
  readonly objective: string;
  /** Friends can join a running match with it. */
  readonly roomCode: string;
  readonly hasFlashlight: boolean;
  readonly hasFuse: boolean;
  readonly batteries: number;
  readonly water: number;
  readonly grenades: number;
  readonly stunCharges: number;
}

export class HUD {
  private readonly crosshair: HTMLDivElement;
  private readonly floorValue: HTMLElement;
  private readonly connection: HTMLDivElement;
  private readonly staminaValue: HTMLSpanElement;
  private readonly staminaFill: HTMLDivElement;
  private readonly flashlight: HTMLDivElement;
  private readonly flashlightValue: HTMLSpanElement;
  private readonly prompt: HTMLDivElement;
  private readonly help: HTMLDivElement;
  private readonly objective: HTMLDivElement;
  private readonly roomCode: HTMLElement;
  private readonly fuse: HTMLDivElement;
  private readonly fuseValue: HTMLSpanElement;
  private readonly supplies: HTMLDivElement;
  private readonly batteriesValue: HTMLSpanElement;
  private readonly waterValue: HTMLSpanElement;
  private readonly grenadesValue: HTMLSpanElement;
  private readonly baton: HTMLDivElement;
  private readonly batonValue: HTMLSpanElement;

  public constructor(private readonly root: HTMLElement) {
    this.root.innerHTML = `
      <div class="hud-crosshair" aria-hidden="true"></div>
      <div class="hud-floor">
        Current floor
        <strong>07</strong>
        <div class="hud-connection">OFFLINE</div>
        <div class="hud-objective"></div>
        <div class="hud-room">Room code <strong class="hud-room-code"></strong></div>
      </div>
      <div class="hud-help"></div>
      <div class="hud-prompt" role="status" aria-live="polite"></div>
      <div class="hud-status">
        <div>
          <div class="hud-meter-label"><span>Stamina</span><span class="hud-stamina-value">100</span></div>
          <div class="hud-meter-track"><div class="hud-meter-fill"></div></div>
        </div>
        <div class="hud-flashlight">
          <div class="hud-meter-label"><span>Flashlight</span><span class="hud-flashlight-value">100% · OFF</span></div>
        </div>
        <div class="hud-baton">
          <div class="hud-meter-label"><span>Stun baton</span><span class="hud-baton-value"></span></div>
        </div>
        <div class="hud-fuse">
          <div class="hud-meter-label"><span>Elevator fuse</span><span class="hud-fuse-value">NONE</span></div>
        </div>
        <div class="hud-supplies">
          <div class="hud-meter-label"><span>Batteries</span><span class="hud-batteries-value">0</span></div>
          <div class="hud-meter-label"><span>Water</span><span class="hud-water-value">0</span></div>
          <div class="hud-meter-label"><span>Flashbangs</span><span class="hud-grenades-value">0</span></div>
        </div>
      </div>
    `;
    this.crosshair = this.required<HTMLDivElement>(".hud-crosshair");
    this.floorValue = this.required<HTMLElement>(".hud-floor strong");
    this.connection = this.required<HTMLDivElement>(".hud-connection");
    this.staminaValue = this.required<HTMLSpanElement>(".hud-stamina-value");
    this.staminaFill = this.required<HTMLDivElement>(".hud-meter-fill");
    this.flashlight = this.required<HTMLDivElement>(".hud-flashlight");
    this.flashlightValue = this.required<HTMLSpanElement>(".hud-flashlight-value");
    this.prompt = this.required<HTMLDivElement>(".hud-prompt");
    this.help = this.required<HTMLDivElement>(".hud-help");
    this.fuse = this.required<HTMLDivElement>(".hud-fuse");
    this.fuseValue = this.required<HTMLSpanElement>(".hud-fuse-value");
    this.supplies = this.required<HTMLDivElement>(".hud-supplies");
    this.batteriesValue = this.required<HTMLSpanElement>(".hud-batteries-value");
    this.waterValue = this.required<HTMLSpanElement>(".hud-water-value");
    this.grenadesValue = this.required<HTMLSpanElement>(".hud-grenades-value");
    this.baton = this.required<HTMLDivElement>(".hud-baton");
    this.batonValue = this.required<HTMLSpanElement>(".hud-baton-value");
    this.roomCode = this.required<HTMLElement>(".hud-room-code");
    this.objective = this.required<HTMLDivElement>(".hud-objective");
  }

  public update(state: HUDState): void {
    this.setFloor(state.floor);
    this.setStamina(state.stamina, state.maxStamina);
    this.setInteractionPrompt(state.interactionPrompt);
    this.setFlashlight(state.flashlightCharge, state.flashlightEnabled);
    this.setConnectionState(state.connectionState);
    this.objective.textContent = state.objective;
    this.roomCode.textContent = state.roomCode;
    this.flashlight.hidden = !state.hasFlashlight;
    this.fuse.hidden = !state.hasFlashlight; // Humans carry both, monsters neither.
    this.fuse.classList.toggle("is-ready", state.hasFuse);
    this.fuseValue.textContent = state.hasFuse ? "READY" : "NONE";
    this.supplies.hidden = !state.hasFlashlight;
    this.batteriesValue.textContent = supplyText(state.batteries, "R", state.touchActive);
    this.waterValue.textContent = supplyText(state.water, "Q", state.touchActive);
    this.grenadesValue.textContent = supplyText(state.grenades, "G / X", state.touchActive);
    this.baton.hidden = !state.hasFlashlight;
    this.baton.classList.toggle("is-low", state.stunCharges === 0);
    this.batonValue.textContent = state.stunCharges === 0
      ? state.touchActive ? "EMPTY" : "EMPTY · T"
      : "▮".repeat(state.stunCharges);
    const gameInputActive = state.pointerLocked || state.touchActive;
    this.crosshair.style.opacity = gameInputActive ? "0.85" : "0.35";
    this.help.textContent = state.touchActive
      ? "Left stick: move · Drag right side: look"
      : state.pointerLocked
        ? "WASD move · Shift sprint · E interact · F flashlight · Click: stun baton · R / T battery into flashlight / baton · Q water · G throw flashbang · X set it as a trap · ↑↓ elevator · Esc release"
        : "Click the scene to capture mouse · WASD move · Shift sprint · E interact · F flashlight";
  }

  public setFloor(floor: number): void {
    this.floorValue.textContent = String(floor).padStart(2, "0");
  }

  public setStamina(value: number, maximum = 100): void {
    const ratio = maximum > 0 ? Math.min(1, Math.max(0, value / maximum)) : 0;
    this.staminaValue.textContent = String(Math.round(value));
    this.staminaFill.style.transform = `scaleX(${ratio.toFixed(3)})`;
    this.staminaFill.classList.toggle("is-low", ratio < 0.25);
  }

  public setInteractionPrompt(text: string): void {
    // The prompt is a live region: rewriting the same text every frame makes screen readers repeat it.
    if (this.prompt.textContent !== text) {
      this.prompt.textContent = text;
      this.prompt.classList.toggle("is-visible", text.length > 0);
    }
  }

  public setFlashlight(charge: number, enabled: boolean): void {
    const boundedCharge = Math.min(100, Math.max(0, charge));
    this.flashlight.classList.toggle("is-low", boundedCharge < 30);
    this.flashlightValue.textContent = `${Math.ceil(boundedCharge)}% · ${enabled ? "ON" : "OFF"}`;
    this.flashlight.classList.toggle("is-enabled", enabled);
  }

  public setConnectionState(state: string): void {
    this.connection.textContent = state === "connected"
      ? "CONNECTED"
      : state === "connecting"
        ? "CONNECTING…"
        : state === "reconnecting"
          ? "RECONNECTING…"
          : "OFFLINE";
  }

  public dispose(): void {
    this.root.replaceChildren();
  }

  private required<T extends Element>(selector: string): T {
    const element = this.root.querySelector<T>(selector);
    if (element === null) {
      throw new Error(`HUD element not found: ${selector}`);
    }
    return element;
  }
}

function supplyText(count: number, key: string, touchActive: boolean): string {
  return count === 0 || touchActive ? String(count) : `${count} · ${key}`;
}
