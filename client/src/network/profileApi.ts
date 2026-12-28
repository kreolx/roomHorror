import type { SupplyType } from "../world/types";
import { requestJson } from "./lobbyApi";

export type ShopItemType = SupplyType;

/** The session cookie identifies the player; the page never sees it. */
export interface Profile {
  name: string;
  coins: number;
  batteries: number;
  water: number;
  grenades: number;
  score: number;
  escapes: number;
  catches: number;
}

export interface Shop {
  items: { itemType: ShopItemType; price: number }[];
  maxTakenToMatch: number;
}

export interface LeaderboardRow {
  rank: number;
  name: string;
  score: number;
  escapes: number;
  catches: number;
  isYou: boolean;
}

/** Loads the profile and creates it on the first visit. */
export const openProfile = (): Promise<Profile> => requestJson<Profile>("POST", "/api/profile", {});
export const renameProfile = (name: string): Promise<Profile> => requestJson<Profile>("PUT", "/api/profile/name", { name });
export const getShop = (): Promise<Shop> => requestJson<Shop>("GET", "/api/shop");
export const getLeaderboard = (): Promise<LeaderboardRow[]> => requestJson<LeaderboardRow[]>("GET", "/api/leaderboard");

/** Repeating a purchase with the same operation ID is safe: it is paid once. */
export const buy = (itemType: ShopItemType, operationId: string): Promise<Profile> =>
  requestJson<Profile>("POST", "/api/shop/purchases", { operationId, itemType });
