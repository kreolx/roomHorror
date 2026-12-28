export interface MatchOverlayCallbacks {
  onBecomeMonster: () => void;
  onLeave: () => void;
}

/** Full-screen decisions and results of a match, and the glare of a flashlight in the eyes of a player monster. */
export class MatchOverlay {
  private readonly panel = document.createElement("div");
  private readonly title = document.createElement("h2");
  private readonly text = document.createElement("p");
  private readonly becomeButton = document.createElement("button");
  private readonly leaveButton = document.createElement("button");
  private readonly glare = document.createElement("div");

  public constructor(root: HTMLElement, callbacks: MatchOverlayCallbacks) {
    this.panel.className = "match-overlay";
    this.panel.setAttribute("role", "dialog");
    this.glare.className = "match-glare";
    this.becomeButton.type = "button";
    this.becomeButton.textContent = "Become a monster";
    this.becomeButton.className = "is-dangerous";
    this.leaveButton.type = "button";
    this.leaveButton.textContent = "Return to lobby";
    this.becomeButton.addEventListener("click", callbacks.onBecomeMonster);
    this.leaveButton.addEventListener("click", callbacks.onLeave);
    const actions = document.createElement("div");
    actions.className = "match-overlay-actions";
    actions.append(this.becomeButton, this.leaveButton);
    this.panel.append(this.title, this.text, actions);
    root.append(this.glare, this.panel);
    this.hide();
  }

  public showCaught(): void {
    this.show("caught", "It got you", "Join the hunt, or leave without anything you have found.");
  }

  public showResult(title: string, text: string): void {
    this.show("result", title, text);
  }

  public hide(): void {
    this.panel.hidden = true;
  }

  /** Whites out a part of the view, from 0 to 1. A frozen player still has to see who holds the light. */
  public setGlare(strength: number): void {
    this.glare.style.opacity = String(Math.min(0.6, strength));
  }

  public dispose(): void {
    this.panel.remove();
    this.glare.remove();
  }

  private show(kind: "caught" | "result", title: string, text: string): void {
    this.panel.dataset.kind = kind;
    this.title.textContent = title;
    this.text.textContent = text;
    this.becomeButton.hidden = kind !== "caught";
    this.panel.hidden = false;
  }
}
