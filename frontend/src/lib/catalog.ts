import { api, ApiError } from "./api";
import type { Market } from "./market";

/** API ondalık parayı JSON number olarak döndürür; burada yalnızca gösterim yapılır. */
export type Money = { amount: number; currency: string };

export type Item = {
  id: string;
  title: string;
  price: Money;
  imageUrl: string | null;
};

export type ItemsPage = {
  items: Item[];
  page: number;
  pageSize: number;
  totalCount: number;
};

export const LIST_PAGE_SIZE = 6;

export async function fetchItems(
  market: Market,
  locale: string,
  page = 1,
  pageSize = LIST_PAGE_SIZE,
): Promise<ItemsPage> {
  return api<ItemsPage>(`/api/items?page=${page}&pageSize=${pageSize}`, {
    headers: {
      "X-Market": market,
      "Accept-Language": locale,
    },
  });
}

/** 404 (başka pazar / yok) → null; diğer hatalar yukarı fırlar. */
export async function fetchItem(
  id: string,
  market: Market,
  locale: string,
): Promise<Item | null> {
  try {
    return await api<Item>(`/api/items/${encodeURIComponent(id)}`, {
      headers: {
        "X-Market": market,
        "Accept-Language": locale,
      },
    });
  } catch (error) {
    if (error instanceof ApiError && error.problem.status === 404) {
      return null;
    }

    throw error;
  }
}
