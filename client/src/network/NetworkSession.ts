import {
  createCommandEnvelope,
  createCommandId,
  parseServerEnvelope,
} from "./messages";
import type {
  ClientCommandPayloadMap,
  ClientMessage,
  ClientCommandType,
  CommandInput,
  ServerEventMessage,
  ServerEventType,
} from "./messages";

export type ConnectionState = "disconnected" | "connecting" | "connected" | "reconnecting";
export type Unsubscribe = () => void;
export type ServerEventListener<TType extends ServerEventType> = (
  message: ServerEventMessage<TType>,
) => void;
export type AnyServerEventListener = (message: ServerEventMessage) => void;

export interface SendCommandOptions {
  commandId?: string;
  clientTick?: number;
  /** Disable for transient input that must not be replayed after a reconnect. */
  queue?: boolean;
}

/** The server closed the session on purpose (replaced by another tab, or a policy violation): retrying cannot help. */
const FINAL_CLOSE_CODES: ReadonlySet<number> = new Set([1008, 4001]);
const MAX_RECONNECT_ATTEMPTS = 14;

/** JSON WebSocket transport with bounded reliable-command queuing and exponential reconnect. */
export class NetworkSession {
  private readonly listeners = new Map<ServerEventType, Set<(message: never) => void>>();
  private readonly anyListeners = new Set<AnyServerEventListener>();
  private readonly errorListeners = new Set<(error: Error) => void>();
  private readonly connectionListeners = new Set<(state: ConnectionState) => void>();
  private readonly queue: ClientMessage[] = [];
  private readonly maxQueuedCommands: number;
  private socket: WebSocket | null = null;
  private desiredUrl: string | null = null;
  private connectionPromise: Promise<void> | null = null;
  private rejectConnection: ((error: Error) => void) | null = null;
  private reconnectTimer: number | null = null;
  private reconnectAttempt = 0;
  private shouldReconnect = false;
  private state: ConnectionState = "disconnected";

  public constructor(maxQueuedCommands = 128) {
    this.maxQueuedCommands = Math.max(1, maxQueuedCommands);
  }

  public get connectionState(): ConnectionState {
    return this.state;
  }

  public get isConnected(): boolean {
    return this.state === "connected" && this.socket?.readyState === WebSocket.OPEN;
  }

  public get queuedCommandCount(): number {
    return this.queue.length;
  }

  public connect(url: string): Promise<void> {
    const parsedUrl = new URL(url);
    if (parsedUrl.protocol !== "ws:" && parsedUrl.protocol !== "wss:") {
      throw new Error("Realtime URL must use ws:// or wss://.");
    }
    if (this.isConnected && this.desiredUrl === url) {
      return Promise.resolve();
    }
    if (
      (this.state === "connecting" || this.state === "reconnecting")
      && this.desiredUrl === url
      && this.connectionPromise !== null
    ) {
      return this.connectionPromise;
    }

    this.disconnect();
    this.desiredUrl = url;
    this.shouldReconnect = true;
    this.reconnectAttempt = 0;
    return this.openSocket();
  }

  public disconnect(code = 1000, reason = "Client disconnect"): void {
    this.shouldReconnect = false;
    this.desiredUrl = null;
    this.reconnectAttempt = 0;
    this.clearReconnectTimer();
    this.rejectConnection?.(new Error("Realtime connection was cancelled."));
    this.rejectConnection = null;
    this.connectionPromise = null;
    this.queue.length = 0;

    const socket = this.socket;
    this.socket = null;
    this.setConnectionState("disconnected");
    if (socket !== null && socket.readyState < WebSocket.CLOSING) {
      socket.close(code, reason);
    }
  }

  public sendCommand<TType extends ClientCommandType>(
    type: TType,
    payload: ClientCommandPayloadMap[TType],
    options: SendCommandOptions = {},
  ): string {
    const commandId = options.commandId ?? createCommandId();
    const envelope = createCommandEnvelope({
      type,
      payload,
      commandId,
      clientTick: options.clientTick,
    });

    if (this.isConnected && this.socket !== null) {
      try {
        this.socket.send(JSON.stringify(envelope));
        return commandId;
      } catch (error) {
        this.emitError(error instanceof Error ? error : new Error(String(error)));
        this.socket.close();
      }
    }

    if (options.queue !== false) {
      this.enqueue(envelope);
    }
    return commandId;
  }

  /** Compatibility wrapper for callers that already construct a command object. */
  public send<TType extends ClientCommandType>(command: CommandInput<TType>): string {
    return this.sendCommand(command.type, command.payload, {
      commandId: command.commandId,
      clientTick: command.clientTick,
    });
  }

  public on<TType extends ServerEventType>(
    event: TType,
    listener: ServerEventListener<TType>,
  ): Unsubscribe {
    let eventListeners = this.listeners.get(event);
    if (eventListeners === undefined) {
      eventListeners = new Set();
      this.listeners.set(event, eventListeners);
    }
    eventListeners.add(listener as (message: never) => void);
    return () => {
      eventListeners.delete(listener as (message: never) => void);
    };
  }

  public onAny(listener: AnyServerEventListener): Unsubscribe {
    this.anyListeners.add(listener);
    return () => this.anyListeners.delete(listener);
  }

  public onError(listener: (error: Error) => void): Unsubscribe {
    this.errorListeners.add(listener);
    return () => this.errorListeners.delete(listener);
  }

  public onConnectionStateChange(listener: (state: ConnectionState) => void): Unsubscribe {
    this.connectionListeners.add(listener);
    return () => this.connectionListeners.delete(listener);
  }

  private openSocket(): Promise<void> {
    const url = this.desiredUrl;
    if (url === null || !this.shouldReconnect) {
      return Promise.reject(new Error("No realtime URL is configured."));
    }
    this.clearReconnectTimer();
    this.setConnectionState(this.reconnectAttempt === 0 ? "connecting" : "reconnecting");

    let socket: WebSocket;
    try {
      socket = new WebSocket(url);
    } catch (error) {
      const connectionError = error instanceof Error ? error : new Error(String(error));
      this.emitError(connectionError);
      this.scheduleReconnect();
      return Promise.reject(connectionError);
    }
    this.socket = socket;

    let opened = false;
    let settled = false;
    let resolveOpen!: () => void;
    let rejectOpen!: (error: Error) => void;
    const promise = new Promise<void>((resolve, reject) => {
      resolveOpen = resolve;
      rejectOpen = reject;
    });
    this.connectionPromise = promise;
    this.rejectConnection = (error: Error) => {
      if (!settled) {
        settled = true;
        rejectOpen(error);
      }
    };

    socket.addEventListener("open", () => {
      if (this.socket !== socket) {
        return;
      }
      opened = true;
      settled = true;
      this.reconnectAttempt = 0;
      this.rejectConnection = null;
      this.setConnectionState("connected");
      this.flushQueue();
      resolveOpen();
    });

    socket.addEventListener("message", (event: MessageEvent) => {
      if (this.socket !== socket) {
        return;
      }
      if (typeof event.data === "string") {
        this.receive(event.data);
      } else {
        this.emitError(new Error("Only JSON text WebSocket messages are supported."));
      }
    });

    socket.addEventListener("error", () => {
      if (this.socket === socket) {
        this.emitError(new Error("WebSocket connection failed."));
      }
    });

    socket.addEventListener("close", (event: CloseEvent) => {
      if (this.socket !== socket) {
        return;
      }
      this.socket = null;
      this.connectionPromise = null;
      const closeError = new Error(`WebSocket closed (${event.code}: ${event.reason || "no reason"}).`);
      if (!opened && !settled) {
        settled = true;
        rejectOpen(closeError);
      }
      this.rejectConnection = null;
      if (FINAL_CLOSE_CODES.has(event.code) || this.reconnectAttempt >= MAX_RECONNECT_ATTEMPTS) {
        this.shouldReconnect = false;
        this.emitError(closeError);
      }
      if (this.shouldReconnect) {
        this.scheduleReconnect();
      } else {
        this.setConnectionState("disconnected");
      }
    });

    return promise;
  }

  private scheduleReconnect(): void {
    if (!this.shouldReconnect || this.desiredUrl === null) {
      this.setConnectionState("disconnected");
      return;
    }
    this.clearReconnectTimer();
    const delayMilliseconds = Math.min(10_000, 500 * 2 ** Math.min(this.reconnectAttempt, 5));
    this.reconnectAttempt += 1;
    this.setConnectionState("reconnecting");
    this.reconnectTimer = window.setTimeout(() => {
      this.reconnectTimer = null;
      void this.openSocket().catch(() => {
        // The next retry is already scheduled by openSocket/close handlers.
      });
    }, delayMilliseconds);
  }

  private clearReconnectTimer(): void {
    if (this.reconnectTimer !== null) {
      window.clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
  }

  private enqueue(envelope: ClientMessage): void {
    if (this.queue.length >= this.maxQueuedCommands) {
      this.queue.shift();
    }
    this.queue.push(envelope);
  }

  private receive(text: string): void {
    let message: ServerEventMessage;
    try {
      message = parseServerEnvelope(text);
    } catch (error) {
      this.emitError(error instanceof Error ? error : new Error(String(error)));
      return;
    }

    for (const listener of this.anyListeners) {
      this.dispatch(listener, message);
    }
    const eventListeners = this.listeners.get(message.type);
    if (eventListeners !== undefined) {
      for (const listener of eventListeners) {
        this.dispatch(listener as (message: ServerEventMessage) => void, message);
      }
    }
  }

  private dispatch(listener: (message: ServerEventMessage) => void, message: ServerEventMessage): void {
    try {
      listener(message);
    } catch (error) {
      this.emitError(error instanceof Error ? error : new Error(String(error)));
    }
  }

  private flushQueue(): void {
    if (!this.isConnected || this.socket === null) {
      return;
    }
    while (this.queue.length > 0 && this.isConnected && this.socket !== null) {
      const envelope = this.queue.shift();
      if (envelope === undefined) {
        continue;
      }
      try {
        this.socket.send(JSON.stringify(envelope));
      } catch (error) {
        this.queue.unshift(envelope);
        this.emitError(error instanceof Error ? error : new Error(String(error)));
        this.socket.close();
      }
    }
  }

  private setConnectionState(state: ConnectionState): void {
    if (this.state === state) {
      return;
    }
    this.state = state;
    for (const listener of this.connectionListeners) {
      listener(state);
    }
  }

  private emitError(error: Error): void {
    for (const listener of this.errorListeners) {
      listener(error);
    }
  }
}
