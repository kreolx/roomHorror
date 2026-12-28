import type { Vector3 } from "three";
import type { EntityState } from "../world/types";

export interface AudibleMonster {
  readonly id: string;
  readonly position: Vector3;
  readonly speed: number;
  readonly state: EntityState;
}

interface MonsterVoice {
  nextStep: number;
  nextGrowl: number;
  state: EntityState;
}

type Point = Readonly<{ x: number; z: number }>;

const HEARTBEAT_DISTANCE = 11;

/** Synthesized placeholder sounds: no files to load, positioned in the current section. */
export class AudioManager {
  private readonly abortController = new AbortController();
  private readonly voices = new Map<string, MonsterVoice>();
  private context: AudioContext | null = null;
  private master: GainNode | null = null;
  private noise: AudioBuffer | null = null;
  private nextHeartbeat = 0;

  public constructor() {
    // Browsers allow sound only after a user gesture.
    for (const event of ["pointerdown", "keydown"] as const) {
      window.addEventListener(event, () => this.unlock(), { signal: this.abortController.signal });
    }
  }

  /** Follows the listener and lets the monsters of the current section sound. */
  public update(listener: Vector3, forward: Vector3, monsters: readonly AudibleMonster[], isPrey: boolean): void {
    const context = this.context;
    if (context === null || context.state !== "running") {
      return;
    }
    const now = context.currentTime;
    const ear = context.listener;
    if (ear.positionX !== undefined) {
      ear.positionX.value = listener.x;
      ear.positionY.value = listener.y;
      ear.positionZ.value = listener.z;
      ear.forwardX.value = forward.x;
      ear.forwardY.value = forward.y;
      ear.forwardZ.value = forward.z;
    } else {
      ear.setPosition(listener.x, listener.y, listener.z);
      ear.setOrientation(forward.x, forward.y, forward.z, 0, 1, 0);
    }

    let nearest = Number.POSITIVE_INFINITY;
    const present = new Set<string>();
    for (const monster of monsters) {
      present.add(monster.id);
      nearest = Math.min(nearest, monster.position.distanceTo(listener));
      this.updateVoice(monster, now, isPrey);
    }
    for (const id of this.voices.keys()) {
      if (!present.has(id)) {
        this.voices.delete(id);
      }
    }

    if (isPrey && nearest < HEARTBEAT_DISTANCE && now >= this.nextHeartbeat) {
      const closeness = 1 - nearest / HEARTBEAT_DISTANCE;
      this.thump(now, 52, 0.25 + closeness * 0.6);
      this.thump(now + 0.16, 44, 0.15 + closeness * 0.45);
      this.nextHeartbeat = now + 1.1 - closeness * 0.6;
    }
  }

  public knock(point: Point): void {
    const now = this.context?.currentTime ?? 0;
    for (const delay of [0, 0.32, 0.64, 1.25]) {
      this.burst(now + delay, { frequency: 210, duration: 0.11, volume: 2.4, point });
      this.burst(now + delay, { frequency: 70, duration: 0.2, volume: 3, point });
    }
  }

  public doorOpens(point: Point): void {
    const now = this.context?.currentTime ?? 0;
    this.tone(now, { type: "sawtooth", from: 150, to: 310, duration: 0.5, volume: 0.07, point, wobble: 23 });
    this.burst(now, { frequency: 900, duration: 0.06, volume: 0.5, point });
  }

  public doorCloses(point: Point): void {
    this.burst(this.context?.currentTime ?? 0, { frequency: 120, duration: 0.3, volume: 2, point });
  }

  public pickUp(): void {
    const now = this.context?.currentTime ?? 0;
    this.tone(now, { type: "sine", from: 1900, to: 2500, duration: 0.18, volume: 0.12 });
    this.burst(now + 0.05, { frequency: 3500, duration: 0.05, volume: 0.3 });
  }

  /** Hands rummaging in cardboard. */
  public searchBox(): void {
    const now = this.context?.currentTime ?? 0;
    for (const [delay, frequency] of [[0, 1500], [0.09, 2300], [0.21, 1100], [0.3, 2700]] as const) {
      this.burst(now + delay, { frequency, duration: 0.08, volume: 0.45 });
    }
  }

  public insertBattery(): void {
    const now = this.context?.currentTime ?? 0;
    this.burst(now, { frequency: 2600, duration: 0.03, volume: 0.6 });
    this.burst(now + 0.16, { frequency: 1500, duration: 0.05, volume: 0.8 });
  }

  public drink(): void {
    const now = this.context?.currentTime ?? 0;
    for (let gulp = 0; gulp < 3; gulp += 1) {
      this.tone(now + gulp * 0.28, { type: "sine", from: 190, to: 420, duration: 0.12, volume: 0.25 });
    }
  }

  /** The ride and the bang of the fuse at the end of it. */
  public fuseBurns(): void {
    const now = this.context?.currentTime ?? 0;
    this.tone(now, { type: "sawtooth", from: 48, to: 62, duration: 1.3, volume: 0.3, wobble: 9 });
    this.burst(now + 1.2, { frequency: 5200, duration: 0.18, volume: 1.4 });
    this.tone(now + 1.2, { type: "square", from: 1400, to: 60, duration: 0.45, volume: 0.16, wobble: 53 });
  }

  public caught(): void {
    const now = this.context?.currentTime ?? 0;
    this.burst(now, { frequency: 1800, duration: 1.1, volume: 1.1 });
    this.tone(now, { type: "sawtooth", from: 880, to: 70, duration: 1.3, volume: 0.3, wobble: 31 });
    this.tone(now, { type: "square", from: 622, to: 48, duration: 1.5, volume: 0.18, wobble: 17 });
  }

  public escaped(): void {
    const now = this.context?.currentTime ?? 0;
    [220, 277, 330, 440].forEach((frequency, index) => {
      this.tone(now + index * 0.18, { type: "sine", from: frequency, to: frequency, duration: 1.6, volume: 0.12 });
    });
  }

  public dispose(): void {
    this.abortController.abort();
    void this.context?.close();
    this.context = null;
  }

  private updateVoice(monster: AudibleMonster, now: number, isPrey: boolean): void {
    let voice = this.voices.get(monster.id);
    if (voice === undefined) {
      voice = { nextStep: now, nextGrowl: now + 0.4, state: "Normal" };
      this.voices.set(monster.id, voice);
    }
    const point = monster.position;
    if (monster.state !== voice.state) {
      if (monster.state === "Chasing" && isPrey) {
        this.tone(now, { type: "sawtooth", from: 92, to: 415, duration: 0.7, volume: 0.35, point, wobble: 37 });
        this.burst(now, { frequency: 1300, duration: 0.5, volume: 0.8, point });
      } else if (monster.state === "Blinded") {
        this.tone(now, { type: "sawtooth", from: 700, to: 180, duration: 0.9, volume: 0.35, point, wobble: 29 });
      }
      voice.state = monster.state;
    }
    if (monster.speed > 0.4 && now >= voice.nextStep) {
      this.burst(now, { frequency: 95, duration: 0.13, volume: 1.9, point });
      voice.nextStep = now + Math.max(0.24, 1.25 / monster.speed);
    }
    if (now >= voice.nextGrowl) {
      this.tone(now, { type: "sawtooth", from: 58, to: 41, duration: 1.2, volume: 0.3, point, wobble: 13 });
      voice.nextGrowl = now + 2.4 + Math.random() * 3;
    }
  }

  private unlock(): void {
    if (this.context === null) {
      const context = new AudioContext();
      this.master = context.createGain();
      this.master.gain.value = 0.7;
      const limiter = context.createDynamicsCompressor();
      this.master.connect(limiter).connect(context.destination);
      this.noise = context.createBuffer(1, context.sampleRate * 2, context.sampleRate);
      const samples = this.noise.getChannelData(0);
      for (let index = 0; index < samples.length; index += 1) {
        samples[index] = Math.random() * 2 - 1;
      }
      this.context = context;
    }
    if (this.context.state === "suspended") {
      void this.context.resume();
    }
  }

  private thump(at: number, frequency: number, volume: number): void {
    this.tone(at, { type: "sine", from: frequency * 1.6, to: frequency, duration: 0.16, volume });
  }

  private burst(at: number, options: { frequency: number; duration: number; volume: number; point?: Point }): void {
    if (this.context === null || this.noise === null) {
      return;
    }
    const source = this.context.createBufferSource();
    source.buffer = this.noise;
    const filter = this.context.createBiquadFilter();
    filter.type = "lowpass";
    filter.frequency.value = options.frequency;
    source.connect(filter);
    this.play(filter, at, options);
    source.start(at, Math.random());
    source.stop(at + options.duration);
  }

  private tone(at: number, options: {
    type: OscillatorType; from: number; to: number; duration: number; volume: number; point?: Point; wobble?: number;
  }): void {
    if (this.context === null) {
      return;
    }
    const oscillator = this.context.createOscillator();
    oscillator.type = options.type;
    oscillator.frequency.setValueAtTime(options.from, at);
    oscillator.frequency.exponentialRampToValueAtTime(options.to, at + options.duration);
    if (options.wobble !== undefined) {
      const wobble = this.context.createOscillator();
      const depth = this.context.createGain();
      wobble.frequency.value = options.wobble;
      depth.gain.value = options.from * 0.35;
      wobble.connect(depth).connect(oscillator.frequency);
      wobble.start(at);
      wobble.stop(at + options.duration);
    }
    this.play(oscillator, at, options);
    oscillator.start(at);
    oscillator.stop(at + options.duration);
  }

  private play(source: AudioNode, at: number, options: { duration: number; volume: number; point?: Point }): void {
    if (this.context === null || this.master === null) {
      return;
    }
    const envelope = this.context.createGain();
    envelope.gain.setValueAtTime(0.0001, at);
    envelope.gain.exponentialRampToValueAtTime(options.volume, at + 0.012);
    envelope.gain.exponentialRampToValueAtTime(0.0001, at + options.duration);
    source.connect(envelope);
    if (options.point === undefined) {
      envelope.connect(this.master);
      return;
    }
    const panner = new PannerNode(this.context, {
      panningModel: "HRTF",
      refDistance: 2,
      rolloffFactor: 1.3,
      positionX: options.point.x,
      positionY: 1.4,
      positionZ: options.point.z,
    });
    envelope.connect(panner).connect(this.master);
  }
}
