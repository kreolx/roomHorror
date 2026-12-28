import { LobbyApiError } from "../network/lobbyApi";
import { createCommandId } from "../network/messages";
import { buy, getLeaderboard, getShop, openProfile, renameProfile } from "../network/profileApi";
import type { LeaderboardRow, Profile, Shop, ShopItemType } from "../network/profileApi";

const ITEM_TEXT: Record<ShopItemType, { name: string; effect: string }> = {
  Battery: { name: "Battery", effect: "Half a flashlight charge or one baton strike" },
  Water: { name: "Water", effect: "Restores stamina at once" },
  Grenade: { name: "Flashbang", effect: "Scares monsters, blinds everybody" },
};

/** The left side of the lobby: name and wallet, the shop and the leaderboard. All numbers come from the server. */
export class ProfilePanel {
  private readonly abortController = new AbortController();
  private readonly panel: HTMLDivElement;
  private readonly nameInput: HTMLInputElement;
  private readonly coins: HTMLElement;
  private readonly shopList: HTMLUListElement;
  private readonly shopNote: HTMLParagraphElement;
  private readonly leaders: HTMLTableSectionElement;
  private readonly status: HTMLParagraphElement;
  private readonly buyButtons = new Map<ShopItemType, HTMLButtonElement>();
  private readonly owned = new Map<ShopItemType, HTMLElement>();
  /** Purchases without an answer yet; a retry repeats the same operation instead of paying again. */
  private readonly unconfirmed = new Map<ShopItemType, string>();
  private profile: Profile | null = null;
  private shop: Shop | null = null;
  private busy = false;

  public constructor(root: HTMLElement) {
    this.panel = document.createElement("div");
    this.panel.className = "profile-panel";
    this.panel.setAttribute("aria-label", "Profile, shop and leaderboard");
    this.panel.innerHTML = `
      <form class="profile-head">
        <label for="player-name">Your name</label>
        <div class="profile-name">
          <input id="player-name" type="text" minlength="2" maxlength="16" autocomplete="nickname" spellcheck="false" />
          <button type="submit">Save</button>
        </div>
      </form>
      <p class="profile-coins"><strong>–</strong> coins</p>
      <h2>Shop</h2>
      <ul class="shop-items"></ul>
      <p class="shop-note"></p>
      <h2>Leaderboard</h2>
      <table class="leaders">
        <thead><tr><th scope="col">#</th><th scope="col">Name</th><th scope="col">Escapes</th><th scope="col">Catches</th><th scope="col">Score</th></tr></thead>
        <tbody></tbody>
      </table>
      <p class="profile-status" role="status" aria-live="polite"></p>
    `;
    root.append(this.panel);
    this.nameInput = this.required<HTMLInputElement>("#player-name");
    this.coins = this.required<HTMLElement>(".profile-coins strong");
    this.shopList = this.required<HTMLUListElement>(".shop-items");
    this.shopNote = this.required<HTMLParagraphElement>(".shop-note");
    this.leaders = this.required<HTMLTableSectionElement>(".leaders tbody");
    this.status = this.required<HTMLParagraphElement>(".profile-status");
    this.required<HTMLFormElement>(".profile-head").addEventListener("submit", (event) => {
      event.preventDefault();
      void this.run(async () => {
        this.showProfile(await renameProfile(this.nameInput.value));
        this.showLeaders(await getLeaderboard());
        this.nameInput.blur();
        this.status.textContent = "Name saved.";
      });
    }, { signal: this.abortController.signal });
  }

  /** Loads everything again, for example after a match. Failures are shown in the panel. */
  public async refresh(): Promise<void> {
    await this.run(async () => {
      this.showProfile(await openProfile());
      const [shop, leaders] = await Promise.all([this.shop ?? getShop(), getLeaderboard()]);
      this.showShop(shop);
      this.showLeaders(leaders);
      this.status.textContent = "";
    });
  }

  public setVisible(visible: boolean): void {
    this.panel.hidden = !visible;
  }

  public dispose(): void {
    this.abortController.abort();
    this.panel.remove();
  }

  private async buy(itemType: ShopItemType): Promise<void> {
    await this.run(async () => {
      const operationId = this.unconfirmed.get(itemType) ?? createCommandId();
      this.unconfirmed.set(itemType, operationId);
      try {
        this.showProfile(await buy(itemType, operationId));
        this.unconfirmed.delete(itemType);
        this.status.textContent = `${ITEM_TEXT[itemType].name} bought.`;
      } catch (error) {
        if (error instanceof LobbyApiError && error.status < 500) {
          this.unconfirmed.delete(itemType); // The server has definitely refused it.
        }
        throw error;
      }
    });
  }

  private async run(operation: () => Promise<void>): Promise<void> {
    if (this.busy) {
      return;
    }
    this.busy = true;
    this.updateButtons();
    try {
      await operation();
    } catch (error) {
      this.status.textContent = error instanceof LobbyApiError ? error.message : "The server does not answer. Try again.";
    } finally {
      this.busy = false;
      this.updateButtons();
    }
  }

  private showProfile(profile: Profile): void {
    this.profile = profile;
    if (document.activeElement !== this.nameInput || this.nameInput.value === "") {
      this.nameInput.value = profile.name;
    }
    this.coins.textContent = String(profile.coins);
    this.showOwned();
  }

  private showShop(shop: Shop): void {
    if (this.shop !== null) {
      return;
    }
    this.shop = shop;
    this.shopNote.textContent = `Up to ${shop.maxTakenToMatch} of each go with you into a match. Unused ones come back.`;
    this.shopList.replaceChildren(...shop.items.map(({ itemType, price }) => {
      const item = document.createElement("li");
      const text = document.createElement("div");
      const title = document.createElement("strong");
      title.textContent = ITEM_TEXT[itemType].name;
      const effect = document.createElement("span");
      effect.textContent = ITEM_TEXT[itemType].effect;
      const owned = document.createElement("span");
      owned.className = "shop-owned";
      text.append(title, effect, owned);
      const button = document.createElement("button");
      button.type = "button";
      button.textContent = `Buy · ${price}`;
      button.setAttribute("aria-label", `Buy ${ITEM_TEXT[itemType].name} for ${price} coins`);
      button.addEventListener("click", () => void this.buy(itemType), { signal: this.abortController.signal });
      this.buyButtons.set(itemType, button);
      this.owned.set(itemType, owned);
      item.append(text, button);
      return item;
    }));
    this.showOwned();
  }

  private showOwned(): void {
    const { batteries = 0, water = 0, grenades = 0 } = this.profile ?? {};
    const counts: Record<ShopItemType, number> = { Battery: batteries, Water: water, Grenade: grenades };
    for (const [itemType, element] of this.owned) {
      element.textContent = `You have ${counts[itemType]}`;
    }
  }

  private showLeaders(rows: readonly LeaderboardRow[]): void {
    if (rows.length === 0) {
      const cell = document.createElement("td");
      cell.colSpan = 5;
      cell.textContent = "Nobody has earned anything yet.";
      const row = document.createElement("tr");
      row.append(cell);
      this.leaders.replaceChildren(row);
      return;
    }
    this.leaders.replaceChildren(...rows.map((leader) => {
      const row = document.createElement("tr");
      row.classList.toggle("is-you", leader.isYou);
      for (const value of [leader.rank, leader.name, leader.escapes, leader.catches, leader.score]) {
        const cell = document.createElement("td");
        cell.textContent = String(value); // Names are written by other players, so never as HTML.
        row.append(cell);
      }
      return row;
    }));
  }

  private updateButtons(): void {
    for (const [itemType, button] of this.buyButtons) {
      const price = this.shop?.items.find((item) => item.itemType === itemType)?.price ?? 0;
      button.disabled = this.busy || (this.profile?.coins ?? 0) < price;
    }
  }

  private required<T extends Element>(selector: string): T {
    const element = this.panel.querySelector<T>(selector);
    if (element === null) {
      throw new Error(`Profile element not found: ${selector}`);
    }
    return element;
  }
}
