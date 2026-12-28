import type { RoomJoinResponse, RoomPlayerSummary } from "../network/lobbyApi";
import { ProfilePanel } from "./ProfilePanel";
import type { MatchState, PlayerRole } from "../world/types";

export type LobbyRole = PlayerRole;

export interface LobbyCallbacks {
  onCreate: (role: PlayerRole, startFloor: number) => Promise<RoomJoinResponse>;
  onJoin: (code: string, role: PlayerRole) => Promise<RoomJoinResponse>;
  onReadyChange: (ready: boolean) => void;
}

export class Lobby {
  private readonly abortController = new AbortController();
  private readonly panel: HTMLDivElement;
  private readonly roomCodeInput: HTMLInputElement;
  private readonly startFloorInput: HTMLInputElement;
  private readonly createButton: HTMLButtonElement;
  private readonly joinButton: HTMLButtonElement;
  private readonly readyButton: HTMLButtonElement;
  private readonly joinedInfo: HTMLParagraphElement;
  private readonly joinedCode: HTMLElement;
  private readonly playerList: HTMLUListElement;
  private readonly status: HTMLParagraphElement;
  private readonly profile: ProfilePanel;
  private readonly profileLoaded: Promise<void>;
  private busy = false;
  private ready = false;
  private visible = true;
  private matchState: MatchState | null = null;

  public constructor(
    private readonly root: HTMLElement,
    private readonly callbacks: LobbyCallbacks,
  ) {
    this.root.innerHTML = `
      <div class="lobby-panel" aria-label="Multiplayer lobby">
        <h1>Room Horror</h1>
        <p>M2 · REALTIME VERTICAL SLICE</p>
        <fieldset class="lobby-role">
          <legend>Preferred role</legend>
          <label class="role-option"><input type="radio" name="role" value="Human" checked /> Human</label>
          <label class="role-option"><input type="radio" name="role" value="Monster" /> Monster</label>
        </fieldset>
        <label for="start-floor">Starting floor</label>
        <input id="start-floor" type="text" inputmode="numeric" value="10" autocomplete="off" />
        <label for="room-code">Private room code</label>
        <input id="room-code" type="text" maxlength="6" autocomplete="off" spellcheck="false" placeholder="ABC123" />
        <div class="lobby-actions">
          <button class="lobby-create" type="button">Create</button>
          <button class="lobby-join" type="button">Join</button>
        </div>
        <p class="lobby-joined" hidden>Room <strong></strong></p>
        <ul class="lobby-players" hidden></ul>
        <button class="lobby-ready" type="button" hidden>Ready / start</button>
        <p class="lobby-note" role="status" aria-live="polite">Create a room or join with a code.</p>
      </div>
    `;
    this.profile = new ProfilePanel(this.root);
    this.profileLoaded = this.profile.refresh();
    this.panel = this.required<HTMLDivElement>(".lobby-panel");
    this.roomCodeInput = this.required<HTMLInputElement>("#room-code");
    this.startFloorInput = this.required<HTMLInputElement>("#start-floor");
    this.createButton = this.required<HTMLButtonElement>(".lobby-create");
    this.joinButton = this.required<HTMLButtonElement>(".lobby-join");
    this.readyButton = this.required<HTMLButtonElement>(".lobby-ready");
    this.joinedInfo = this.required<HTMLParagraphElement>(".lobby-joined");
    this.joinedCode = this.required<HTMLElement>(".lobby-joined strong");
    this.playerList = this.required<HTMLUListElement>(".lobby-players");
    this.status = this.required<HTMLParagraphElement>(".lobby-note");

    const signal = this.abortController.signal;
    this.roomCodeInput.addEventListener("input", () => {
      this.roomCodeInput.value = this.roomCodeInput.value.toUpperCase().replace(/[^A-Z0-9]/g, "").slice(0, 6);
    }, { signal });
    this.startFloorInput.addEventListener("input", () => {
      this.startFloorInput.value = this.startFloorInput.value.replace(/[^0-9]/g, "").slice(0, 4);
    }, { signal });
    this.createButton.addEventListener("click", () => {
      void this.run(() => this.callbacks.onCreate(this.selectedRole, this.startFloor));
    }, { signal });
    this.joinButton.addEventListener("click", () => {
      void this.run(() => this.callbacks.onJoin(this.roomCode, this.selectedRole));
    }, { signal });
    this.readyButton.addEventListener("click", () => {
      this.setReady(!this.ready);
      this.callbacks.onReadyChange(this.ready);
    }, { signal });
    this.readyButton.style.width = "100%";
    this.readyButton.style.marginTop = "8px";
    this.updateButtons();
  }

  public get selectedRole(): PlayerRole {
    const selected = this.root.querySelector<HTMLInputElement>("input[name='role']:checked");
    return selected?.value === "Monster" ? "Monster" : "Human";
  }

  public get roomCode(): string {
    return this.roomCodeInput.value;
  }

  public get startFloor(): number {
    const floor = Number.parseInt(this.startFloorInput.value, 10);
    if (!Number.isInteger(floor) || floor < 1) {
      throw new Error("Starting floor must be a positive whole number.");
    }
    return floor;
  }

  /** Shows who is in the waiting room. */
  public showPlayers(players: readonly RoomPlayerSummary[], localPlayerId: string, ownerId: string): void {
    const items = players.map((player, index) => {
      const item = document.createElement("li");
      const publicName = player.name ?? `Player ${index + 1}`;
      const name = player.playerId === localPlayerId ? `${publicName} (you)` : publicName;
      const owner = player.playerId === ownerId ? " · host" : "";
      item.textContent = `${player.isReady ? "✓" : "…"} ${name} · ${player.role}${owner}`;
      return item;
    });
    this.playerList.replaceChildren(...items);
    this.playerList.hidden = false;
  }

  /** Follows the server state; null means that no room is joined. */
  public setMatchState(state: MatchState | null): void {
    const isNewRoom = state === "Waiting" && this.matchState !== "Waiting";
    if (state === null && this.matchState !== null) {
      void this.profile.refresh(); // The match may have brought coins and items.
    }
    this.matchState = state;
    if (state === null) {
      this.setReady(false);
      this.playerList.hidden = true;
    } else if (state === "Waiting" && isNewRoom) {
      this.setReady(false);
      this.setStatus("Share the code. The match starts when everyone in the room is ready; friends can also join later.");
    } else if (state === "Loading") {
      this.setStatus("Loading world sections…");
    } else if (state === "Running") {
      this.setStatus("Match running.");
    } else if (state === "Finished") {
      this.setStatus("Match finished. Create or join another room.");
    }
    this.updateButtons();
    this.updateVisibility();
  }

  public rejectReady(reason: string): void {
    this.setReady(false);
    this.setStatus(reason);
  }

  public setStatus(message: string): void {
    this.status.textContent = message;
  }

  public showError(error: unknown): void {
    this.setStatus(error instanceof Error ? error.message : String(error));
    this.updateVisibility();
  }

  public setVisible(visible: boolean): void {
    this.visible = visible;
    this.updateVisibility();
  }

  public dispose(): void {
    this.abortController.abort();
    this.profile.dispose();
    this.root.replaceChildren();
  }

  private async run(operation: () => Promise<RoomJoinResponse>): Promise<void> {
    if (this.busy) {
      return;
    }
    this.busy = true;
    this.setStatus("Contacting the server…");
    this.updateButtons();
    try {
      // On the very first visit the profile is created now; without it the player would have no wallet in the room.
      await this.profileLoaded;
      const join = await operation();
      this.roomCodeInput.value = join.roomCode;
      this.joinedCode.textContent = join.roomCode;
    } catch (error) {
      this.showError(error);
    } finally {
      this.busy = false;
      this.updateButtons();
    }
  }

  private setReady(ready: boolean): void {
    this.ready = ready;
    this.readyButton.textContent = ready ? "Ready ✓ (click to cancel)" : "Ready";
  }

  private updateButtons(): void {
    this.createButton.disabled = this.busy;
    this.joinButton.disabled = this.busy;
    this.readyButton.disabled = this.busy;
    this.roomCodeInput.disabled = this.busy;
    this.startFloorInput.disabled = this.busy;
    for (const input of this.root.querySelectorAll<HTMLInputElement>("input[name='role']")) {
      input.disabled = this.busy;
    }
  }

  private updateVisibility(): void {
    this.joinedInfo.hidden = this.matchState !== "Waiting";
    this.readyButton.hidden = this.matchState !== "Waiting";
    const isHidden = !this.visible || this.matchState === "Running" || this.matchState === "Finished";
    this.panel.hidden = isHidden;
    this.profile.setVisible(!isHidden);
  }

  private required<T extends Element>(selector: string): T {
    const element = this.root.querySelector<T>(selector);
    if (element === null) {
      throw new Error(`Lobby element not found: ${selector}`);
    }
    return element;
  }
}
