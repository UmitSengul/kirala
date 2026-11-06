import type { Market } from "./market";

/** Arama read model'i ondalık parayı JSON number olarak döndürür; gösterim `ItemCard`/`Intl` ile. */
export type SearchItem = {
  id: string;
  title: string;
  price: { amount: number; currency: string };
  imageUrl: string | null;
  marketId: string;
};

export type SearchPage = {
  items: SearchItem[];
  page: number;
  pageSize: number;
  totalCount: number;
};

export type SearchResult =
  | { ok: true; data: SearchPage }
  | { ok: false; reason: "unavailable" | "too_long" };

/** Search API kendi base URL'sine sahiptir (`catalog` istemcisinden bağımsız). */
const baseUrl = process.env.SEARCH_API_URL ?? "http://localhost:5086";
const timeoutMs = 3000;
export const SEARCH_QUERY_MAX_LENGTH = 100;
/** `/items` grid'iyle aynı sayfa boyutu (6); AC-4'ün ikinci sayfası seed verisiyle üretilebilsin. */
export const SEARCH_PAGE_SIZE = 6;

/**
 * Sözleşme `q` için `maxLength: 100`; sessiz kesme yok (D-P7-3).
 * Boş sorgu query'ye eklenmez: API pazarın tüm ürünlerini döner (AC-2).
 * Ağ/5xx/parse/400 → `unavailable`; sayfa 200 döner, kullanıcı hata paneli görür (AC-6).
 */
export async function searchItems(
  market: Market,
  locale: string,
  q: string,
  page = 1,
): Promise<SearchResult> {
  const query = q.trim();
  if (query.length > SEARCH_QUERY_MAX_LENGTH) {
    return { ok: false, reason: "too_long" };
  }

  const params = new URLSearchParams();
  if (query) {
    params.set("q", query);
  }
  params.set("page", String(page));
  params.set("pageSize", String(SEARCH_PAGE_SIZE));

  try {
    const response = await fetch(`${baseUrl}/api/search/items?${params.toString()}`, {
      headers: {
        "X-Market": market,
        "Accept-Language": locale,
      },
      cache: "no-store",
      signal: AbortSignal.timeout(timeoutMs),
    });

    if (!response.ok) {
      return { ok: false, reason: "unavailable" };
    }

    const data = (await response.json()) as SearchPage;
    if (!data || !Array.isArray(data.items)) {
      return { ok: false, reason: "unavailable" };
    }

    return { ok: true, data };
  } catch {
    return { ok: false, reason: "unavailable" };
  }
}
