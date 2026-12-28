import type { Vector3 } from "three";
import type { EntityState, PlayerRole, SectionType } from "../world/types";

export interface AudibleCharacter {
  readonly id: string;
  readonly position: Vector3;
  readonly speed: number;
}

export interface AudibleMonster extends AudibleCharacter {
  readonly state: EntityState;
}

/** What can be heard in the current section. */
export interface AudioScene {
  readonly listener: Vector3;
  readonly forward: Vector3;
  readonly monsters: readonly AudibleMonster[];
  /** Without the player. */
  readonly humans: readonly AudibleCharacter[];
  readonly sectionType: SectionType;
  readonly isPlaying: boolean;
  readonly role: PlayerRole;
  /** The player is in a moving elevator. */
  readonly isRiding: boolean;
}

interface MonsterVoice {
  nextStep: number;
  nextGrowl: number;
  nextBreath: number;
  state: EntityState;
}

type Point = Readonly<{ x: number; z: number }>;

const HEARTBEAT_DISTANCE = 11;
const CLEAR_HEARING = 20000;
const DEAF_HEARING = 260;
/** Between walking (3 m/s) and running (5 m/s). */
const RUN_SPEED_THRESHOLD = 4;
const WALK_STRIDE = 1.35;
const RUN_STRIDE = 1.65;
/** A longer move within one frame is a teleport. */
const MAX_FRAME_MOVE = 0.6;
/** Seconds between two noises of the building; the first one lets the player settle in. */
const AMBIENT_PAUSE = { min: 9, max: 27 };

/** Synthesized placeholder sounds: no files to load, positioned in the current section. */
export class AudioManager {
  private readonly abortController = new AbortController();
  private readonly voices = new Map<string, MonsterVoice>();
  private context: AudioContext | null = null;
  private master: GainNode | null = null;
  /** Everything but the ringing in the ears goes through it, so an explosion can muffle the world. */
  private hearing: BiquadFilterNode | null = null;
  private noise: AudioBuffer | null = null;
  private nextHeartbeat = 0;
  private nextAmbient = 0;
  private nextHum = 0;
  private nextOwnBreath = 0;
  private readonly nextHumanStep = new Map<string, number>();
  /** Own steps are counted by the way walked, so they always fit the picture. */
  private readonly stride = { x: 0, z: 0, distance: 0, speed: 0 };

  public constructor() {
    // Browsers allow sound only after a user gesture.
    for (const event of ["pointerdown", "keydown"] as const) {
      window.addEventListener(event, () => this.unlock(), { signal: this.abortController.signal });
    }
  }

  /** Follows the listener and lets everything around it sound. */
  public update(scene: AudioScene, deltaSeconds: number): void {
    const { listener, forward, monsters, humans, sectionType, isPlaying } = scene;
    const isPrey = isPlaying && scene.role === "Human";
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

    this.updateOwnSteps(scene, deltaSeconds, now);
    this.updateHumans(humans, sectionType, now);
    if (scene.isRiding) {
      this.updateRide(now);
    }
    if (isPlaying && scene.role === "Monster" && now >= this.nextOwnBreath) {
      this.nextOwnBreath = now + this.breathe(now, "Normal", 0.22);
    }
    if (!isPlaying) {
      this.nextAmbient = now + AMBIENT_PAUSE.min;
    } else if (now >= this.nextAmbient) {
      this.playAmbient(listener, now);
      this.nextAmbient = now + AMBIENT_PAUSE.min + Math.random() * (AMBIENT_PAUSE.max - AMBIENT_PAUSE.min);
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

  /** The panels rumble along the rail and hit the stop. */
  public elevatorDoorsMove(point: Point, isClosing: boolean): void {
    const now = this.context?.currentTime ?? 0;
    if (!isClosing) {
      this.burst(now, { frequency: 1600, duration: 0.07, volume: 0.9, point });
    }
    for (let roll = 0; roll < 6; roll += 1) {
      this.burst(now + roll * 0.14, { frequency: 420 + Math.random() * 260, duration: 0.2, volume: 0.7, point });
    }
    this.tone(now + 0.1, { type: "sawtooth", from: isClosing ? 420 : 340, to: isClosing ? 350 : 460, duration: 0.7, volume: 0.05, point, wobble: 19, resonance: 1500 });
    this.burst(now + 0.88, { frequency: 260, duration: 0.22, volume: isClosing ? 2.4 : 1.6, point });
    this.tone(now + 0.88, { type: "triangle", from: 240, to: 190, duration: 0.35, volume: 0.18, point });
  }

  /** Doors bang one after another all over the floor. */
  public doorsSlam(): void {
    const now = this.context?.currentTime ?? 0;
    let delay = 0.35;
    for (let door = 0; door < 6; door += 1) {
      const volume = 4 / (1 + door * 0.45);
      this.burst(now + delay, { frequency: 170, duration: 0.35, volume });
      this.burst(now + delay, { frequency: 900, duration: 0.05, volume: volume * 0.4 });
      delay += 0.1 + Math.random() * 0.22;
    }
  }

  /** A dry crackle; a hit also hums through the body of the victim. */
  public stunBaton(point: Point, isHit: boolean): void {
    const now = this.context?.currentTime ?? 0;
    for (let spark = 0; spark < (isHit ? 9 : 3); spark += 1) {
      this.burst(now + 0.1 + spark * 0.045, { frequency: 3600 + Math.random() * 2500, resonance: 2, duration: 0.03, volume: 3, point });
    }
    if (isHit) {
      this.tone(now + 0.1, { type: "square", from: 118, to: 96, duration: 0.55, volume: 0.35, point, wobble: 50 });
      this.tone(now + 0.15, { type: "sawtooth", from: 620, to: 140, duration: 0.8, volume: 0.35, point, wobble: 41 });
    }
  }

  /** The bang itself; whoever stands near it is also deafened. */
  public explosion(point: Point): void {
    const now = this.context?.currentTime ?? 0;
    this.burst(now, { frequency: 9000, duration: 0.12, volume: 4.5, point });
    this.burst(now, { frequency: 420, duration: 0.8, volume: 4.5, point });
    this.tone(now, { type: "sine", from: 130, to: 32, duration: 0.6, volume: 1.8, point });
  }

  /** Ringing ears: the world sounds dull and comes back slowly. */
  public deafen(seconds: number): void {
    if (this.context === null || this.hearing === null || this.master === null || this.noise === null) {
      return;
    }
    const now = this.context.currentTime;
    const { frequency } = this.hearing;
    frequency.cancelScheduledValues(now);
    frequency.setValueAtTime(DEAF_HEARING, now + 0.25);
    frequency.setValueAtTime(DEAF_HEARING, now + seconds * 0.6);
    frequency.exponentialRampToValueAtTime(CLEAR_HEARING, now + seconds);

    const ringing = this.context.createGain();
    ringing.gain.setValueAtTime(0.0001, now);
    ringing.gain.exponentialRampToValueAtTime(0.16, now + 0.08);
    ringing.gain.setValueAtTime(0.055, now + seconds * 0.5);
    ringing.gain.linearRampToValueAtTime(0, now + seconds);
    ringing.connect(this.context.destination);
    for (const pitch of [3150, 3190, 4720]) {
      const tone = this.context.createOscillator();
      tone.frequency.value = pitch;
      tone.connect(ringing);
      tone.start(now);
      tone.stop(now + seconds);
    }
    const hiss = this.context.createBufferSource();
    hiss.buffer = this.noise;
    hiss.loop = true;
    hiss.connect(ringing);
    hiss.start(now);
    hiss.stop(now + seconds);
  }

  public purchase(point: Point): void {
    const now = this.context?.currentTime ?? 0;
    for (const [delay, pitch] of [[0, 2700], [0.07, 3300], [0.16, 2500]] as const) {
      this.tone(now + delay, { type: "triangle", from: pitch, to: pitch * 0.97, duration: 0.2, volume: 0.35, point });
    }
  }

  public fuseBurns(): void {
    const now = this.context?.currentTime ?? 0;
    this.burst(now, { frequency: 5200, duration: 0.18, volume: 1.4 });
    this.tone(now, { type: "square", from: 1400, to: 60, duration: 0.45, volume: 0.16, wobble: 53 });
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

  private updateOwnSteps(scene: AudioScene, deltaSeconds: number, now: number): void {
    const { stride } = this;
    const { x, z } = scene.listener;
    const moved = Math.hypot(x - stride.x, z - stride.z);
    stride.x = x;
    stride.z = z;
    if (!scene.isPlaying || moved > MAX_FRAME_MOVE || deltaSeconds <= 0) {
      return;
    }
    stride.speed += (moved / deltaSeconds - stride.speed) * Math.min(1, deltaSeconds * 10);
    const isRunning = stride.speed > RUN_SPEED_THRESHOLD;
    const length = isRunning ? RUN_STRIDE : WALK_STRIDE;
    if (stride.speed < 0.3) {
      // The first step after a stop comes soon.
      stride.distance = length * 0.6;
      return;
    }
    stride.distance += moved;
    if (stride.distance >= length) {
      stride.distance = 0;
      if (scene.role === "Monster") {
        this.burst(now, { frequency: 95, duration: 0.13, volume: 0.9 });
      } else {
        this.footstep(now, scene.sectionType, isRunning, isRunning ? 1.2 : 0.6);
      }
    }
  }

  private updateHumans(humans: readonly AudibleCharacter[], sectionType: SectionType, now: number): void {
    for (const id of this.nextHumanStep.keys()) {
      if (!humans.some((human) => human.id === id)) {
        this.nextHumanStep.delete(id);
      }
    }
    for (const { id, position, speed } of humans) {
      if (speed > 0.4 && now >= (this.nextHumanStep.get(id) ?? 0)) {
        const isRunning = speed > RUN_SPEED_THRESHOLD;
        this.footstep(now, sectionType, isRunning, isRunning ? 3.6 : 1.9, position);
        this.nextHumanStep.set(id, now + Math.min(0.8, (isRunning ? RUN_STRIDE : WALK_STRIDE) / speed));
      }
    }
  }

  /** A sole on the tiles of the landing or on the old parquet of a room. */
  private footstep(at: number, sectionType: SectionType, isRunning: boolean, volume: number, point?: Point): void {
    const isTile = sectionType === "Corridor";
    const pitch = 0.88 + Math.random() * 0.24;
    this.burst(at, { frequency: (isTile ? 520 : 260) * pitch, duration: 0.09, volume, point });
    this.burst(at + (isRunning ? 0.03 : 0.055), {
      frequency: (isTile ? 1900 : 620) * pitch, duration: 0.05, volume: volume * (isTile ? 0.45 : 0.6), point,
    });
    // Now and then a board answers.
    if (!isTile && Math.random() < 0.14) {
      this.creak(at + 0.04, volume * 0.35, 0.28, point);
    }
  }

  /** The hum of the winch and the joints of the rails; it goes on while the player rides. */
  private updateRide(now: number): void {
    if (now < this.nextHum) {
      return;
    }
    this.tone(now, { type: "sawtooth", from: 49, to: 47, duration: 0.7, volume: 0.22, wobble: 9, resonance: 170, attack: 0.2 });
    this.burst(now, { frequency: 160, duration: 0.7, volume: 0.5, attack: 0.2 });
    if (Math.random() < 0.4) {
      this.burst(now + 0.15, { frequency: 700, duration: 0.07, volume: 0.8 });
    }
    if (Math.random() < 0.25) {
      this.creak(now + 0.1, 0.25, 0.5);
    }
    this.nextHum = now + 0.3;
  }

  /**
   * A rare noise of the old building somewhere around. It means nothing, so none of them may sound like the knock
   * on a door, a step or a growl.
   */
  private playAmbient(listener: Point, now: number): void {
    const angle = Math.random() * Math.PI * 2;
    const distance = 3.5 + Math.random() * 5;
    const point = { x: listener.x + Math.cos(angle) * distance, z: listener.z + Math.sin(angle) * distance };
    switch (Math.floor(Math.random() * 6)) {
      case 0:
      case 1:
        this.creak(now, 0.5, 0.7 + Math.random() * 0.8, point);
        if (Math.random() < 0.5) {
          this.creak(now + 1.4 + Math.random(), 0.35, 0.4, point);
        }
        break;
      case 2:
        // Water hammer in the pipes.
        for (const [delay, volume] of [[0, 0.4], [0.21, 0.25], [0.37, 0.14]] as const) {
          this.tone(now + delay, { type: "triangle", from: 655, to: 610, duration: 0.5, volume, point });
          this.tone(now + delay, { type: "sine", from: 1730, to: 1690, duration: 0.3, volume: volume * 0.5, point });
        }
        break;
      case 3:
        // Something heavy is moved on the floor above.
        this.burst(now, { frequency: 130, duration: 1.3, volume: 1.6, point, attack: 0.35 });
        this.burst(now + 1.35, { frequency: 80, duration: 0.35, volume: 2.2, point });
        break;
      case 4:
        for (let drop = 0; drop < 3; drop += 1) {
          this.tone(now + drop * (0.9 + Math.random() * 0.15), { type: "sine", from: 950, to: 1900, duration: 0.07, volume: 0.3, point });
        }
        break;
      default:
        // A draught in the ventilation shaft.
        this.burst(now, { frequency: 480, duration: 3.2, volume: 0.35, point, attack: 1.4 });
        this.tone(now + 0.3, { type: "sine", from: 292, to: 247, duration: 2.8, volume: 0.05, point, attack: 1.2 });
    }
  }

  /** Dry wood: slow jerks which ring at the pitch of a board. */
  private creak(at: number, volume: number, duration: number, point?: Point): void {
    const from = 26 + Math.random() * 26;
    this.tone(at, {
      type: "sawtooth", from, to: from * (1.3 + Math.random() * 0.8), duration, volume: volume * 2.2, point,
      wobble: 3 + Math.random() * 4, resonance: 650 + Math.random() * 600, attack: duration * 0.35,
    });
  }

  private updateVoice(monster: AudibleMonster, now: number, isPrey: boolean): void {
    let voice = this.voices.get(monster.id);
    if (voice === undefined) {
      voice = { nextStep: now, nextGrowl: now + 0.4, nextBreath: now, state: "Normal" };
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
    if (now >= voice.nextBreath) {
      voice.nextBreath = now + this.breathe(now, monster.state, 1, point);
    }
    if (now >= voice.nextGrowl) {
      this.tone(now, { type: "sawtooth", from: 58, to: 41, duration: 1.2, volume: 0.3, point, wobble: 13 });
      voice.nextGrowl = now + 2.4 + Math.random() * 3;
    }
  }

  /**
   * One wet breath through a broken nose: a sniffing inhale and a rattling exhale. It never stops, so a monster which
   * stands still in the dark can be heard too. Returns the time until the next breath.
   */
  private breathe(at: number, state: EntityState, volume: number, point?: Point): number {
    const pace = (state === "Normal" ? 1 : state === "Chasing" ? 0.5 : 0.3) * (0.9 + Math.random() * 0.25);
    const strength = volume * (state === "Chasing" ? 2.7 : 1.7);
    const inhale = 0.75 * pace;
    const exhale = 1.1 * pace;
    // The nose lets the air in by jerks.
    for (let sniff = 0; sniff < 3; sniff += 1) {
      this.burst(at + (sniff * inhale) / 3, {
        frequency: 1250 + sniff * 170, resonance: 1.6, duration: inhale / 2, volume: strength * (0.5 + sniff * 0.2), attack: inhale / 5, point,
      });
    }
    const out = at + inhale + 0.12 * pace;
    this.burst(out, { frequency: 560, resonance: 1.3, duration: exhale, volume: strength * 1.2, attack: exhale * 0.25, point });
    this.tone(out, { type: "sawtooth", from: 74, to: 52, duration: exhale, volume: volume * 0.5, wobble: 21, resonance: 420, attack: exhale * 0.25, point });
    return inhale + exhale + 0.55 * pace;
  }

  private unlock(): void {
    if (this.context === null) {
      const context = new AudioContext();
      this.master = context.createGain();
      this.master.gain.value = 0.7;
      const limiter = context.createDynamicsCompressor();
      this.hearing = context.createBiquadFilter();
      this.hearing.type = "lowpass";
      this.hearing.frequency.value = CLEAR_HEARING;
      this.master.connect(this.hearing).connect(limiter).connect(context.destination);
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

  private burst(at: number, options: { frequency: number; duration: number; volume: number; point?: Point | undefined; attack?: number;
    /** Sharpness of a band around the frequency; without it everything below the frequency sounds. */
    resonance?: number;
  }): void {
    if (this.context === null || this.noise === null) {
      return;
    }
    const source = this.context.createBufferSource();
    source.buffer = this.noise;
    const filter = this.context.createBiquadFilter();
    filter.type = options.resonance === undefined ? "lowpass" : "bandpass";
    filter.Q.value = options.resonance ?? 1;
    filter.frequency.value = options.frequency;
    source.connect(filter);
    this.play(filter, at, options);
    source.start(at, Math.random() * 0.5);
    source.stop(at + options.duration);
  }

  private tone(at: number, options: {
    type: OscillatorType; from: number; to: number; duration: number; volume: number;
    point?: Point | undefined; wobble?: number; attack?: number;
    /** Leaves only the sound around this frequency. */
    resonance?: number;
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
    let output: AudioNode = oscillator;
    if (options.resonance !== undefined) {
      const filter = this.context.createBiquadFilter();
      filter.type = "bandpass";
      filter.frequency.value = options.resonance;
      filter.Q.value = 5;
      output = oscillator.connect(filter);
    }
    this.play(output, at, options);
    oscillator.start(at);
    oscillator.stop(at + options.duration);
  }

  private play(source: AudioNode, at: number, options: { duration: number; volume: number; point?: Point | undefined; attack?: number }): void {
    if (this.context === null || this.master === null) {
      return;
    }
    const envelope = this.context.createGain();
    envelope.gain.setValueAtTime(0.0001, at);
    envelope.gain.exponentialRampToValueAtTime(options.volume, at + (options.attack ?? 0.012));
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
