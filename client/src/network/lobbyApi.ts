import type { MatchState, PlayerRole } from "../world/types";

// The API is always served from the page origin: by the Vite proxy locally, by the reverse proxy when deployed.
const requestOrigin = window.location.origin;

export interface RoomJoinResponse {
  roomCode: string;
  playerId: string;
  ownerId: string;
  matchId: string;
  startFloor: number;
  role: PlayerRole;
  webSocketPath: string;
}

export interface RoomPlayerSummary {
  playerId: string;
  role: PlayerRole;
  isReady: boolean;
}

export interface RoomSummaryResponse {
  roomCode: string;
  ownerId: string;
  matchId: string;
  startFloor: number;
  playerCount: number;
  state: MatchState;
  players: RoomPlayerSummary[];
}

export class LobbyApiError extends Error {
  public constructor(
    message: string,
    public readonly status: number,
  ) {
    super(message);
    this.name = "LobbyApiError";
  }
}

export function createRoom(role: PlayerRole, startFloor = 10): Promise<RoomJoinResponse> {
  return postJson<RoomJoinResponse>("/api/rooms", { startFloor, role }, isRoomJoinResponse);
}

export function joinRoom(code: string, role: PlayerRole): Promise<RoomJoinResponse> {
  const normalizedCode = normalizeRoomCode(code);
  return postJson<RoomJoinResponse>(
    `/api/rooms/${encodeURIComponent(normalizedCode)}/join`,
    { role },
    isRoomJoinResponse,
  );
}

export async function getRoomSummary(code: string): Promise<RoomSummaryResponse> {
  const response = await fetch(`${requestOrigin}/api/rooms/${encodeURIComponent(normalizeRoomCode(code))}`, {
    headers: { Accept: "application/json" },
    cache: "no-store",
  });
  const body = await readJson(response);
  if (!response.ok) {
    throw new LobbyApiError(errorMessage(body, response.status), response.status);
  }
  return body as RoomSummaryResponse;
}

export function realtimeUrl(webSocketPath: string): string {
  return `${requestOrigin.replace(/^http/, "ws")}${webSocketPath}`;
}

function normalizeRoomCode(code: string): string {
  const normalized = code.trim().toUpperCase();
  if (!/^[A-Z0-9]{6}$/.test(normalized)) {
    throw new LobbyApiError("Enter a six-character room code.", 400);
  }
  return normalized;
}

async function postJson<T>(
  path: string,
  body: unknown,
  validate: (value: unknown) => value is T,
): Promise<T> {
  const response = await fetch(`${requestOrigin}${path}`, {
    method: "POST",
    headers: {
      Accept: "application/json",
      "Content-Type": "application/json",
    },
    body: JSON.stringify(body),
  });
  const responseBody = await readJson(response);
  if (!response.ok) {
    throw new LobbyApiError(errorMessage(responseBody, response.status), response.status);
  }
  if (!validate(responseBody)) {
    throw new Error("The server returned an invalid room response.");
  }
  return responseBody;
}

async function readJson(response: Response): Promise<unknown> {
  const text = await response.text();
  if (text.length === 0) {
    return null;
  }
  try {
    return JSON.parse(text) as unknown;
  } catch {
    throw new Error(`The server returned non-JSON content (HTTP ${response.status}).`);
  }
}

function errorMessage(body: unknown, status: number): string {
  if (typeof body === "object" && body !== null && "error" in body) {
    const value = (body as { error?: unknown }).error;
    if (typeof value === "string" && value.length > 0) {
      return value;
    }
  }
  return `Room request failed with HTTP ${status}.`;
}

function isRoomJoinResponse(value: unknown): value is RoomJoinResponse {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const candidate = value as Record<string, unknown>;
  return typeof candidate.roomCode === "string"
    && typeof candidate.playerId === "string"
    && typeof candidate.ownerId === "string"
    && typeof candidate.matchId === "string"
    && typeof candidate.startFloor === "number"
    && (candidate.role === "Human" || candidate.role === "Monster")
    && typeof candidate.webSocketPath === "string";
}
