import { api } from "./api";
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

export async function fetchItems(
  market: Market,
  locale: string,
  pageSize = 20,
): Promise<ItemsPage> {
  return api<ItemsPage>(`/api/items?pageSize=${pageSize}`, {
    headers: {
      "X-Market": market,
      "Accept-Language": locale,
    },
  });
}
