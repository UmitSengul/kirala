/**
 * P20-A (AC-9): satıcı panelinin sunucu tarafı Catalog çağrısı. Access token yalnız sunucuda
 * kullanılır (`lib/bookings.ts` deseni); tarayıcıya sızmaz. Mutasyonlar BFF üzerinden gider.
 */

export type SellerMoney = { amount: number; currency: string };

/** Catalog `VendorItemDto` (P20-A satıcı uçları; public GET şeması değildir). */
export type SellerItem = {
  id: string;
  market: string;
  title: string;
  vendorId: string;
  price: SellerMoney;
  imageUrl: string | null;
  updatedAt: string;
};

export type SellerItemsPage = {
  items: SellerItem[];
  page: number;
  pageSize: number;
  totalCount: number;
};

const baseUrl = (
  process.env.CATALOG_API_URL ??
  process.env.NEXT_PUBLIC_API_URL ??
  "http://localhost:5080"
).replace(/\/+$/, "");

const timeoutMs = Number(process.env.API_TIMEOUT_MS ?? 5000);

/** Catalog en fazla 100 döner (public uçla aynı sınır). */
const PAGE_SIZE = 100;

/** Sonsuz döngü güvenliği; pratikte sayfa sayısı çok küçüktür. */
const MAX_PAGES = 100;

/** 401: access token süresi dolmuş/geçersiz; sayfa "oturum süresi doldu" paneli gösterir. */
export class SellerUnauthorizedError extends Error {
  constructor() {
    super("seller.unauthorized");
  }
}

/** 401 dışındaki her hata (ağ, 5xx, bozuk gövde) sayfada hata paneli üretir. */
export class SellerUnavailableError extends Error {
  constructor(reason: string) {
    super(`seller.unavailable: ${reason}`);
  }
}

async function fetchPage(
  accessToken: string,
  market: string,
  locale: string,
  page: number,
): Promise<SellerItemsPage> {
  let response: Response;

  try {
    response = await fetch(
      `${baseUrl}/api/vendor/items?page=${page}&pageSize=${PAGE_SIZE}`,
      {
        headers: {
          Authorization: `Bearer ${accessToken}`,
          "X-Market": market,
          "Accept-Language": locale,
        },
        cache: "no-store",
        signal: AbortSignal.timeout(timeoutMs),
      },
    );
  } catch {
    throw new SellerUnavailableError("network");
  }

  if (response.status === 401) {
    throw new SellerUnauthorizedError();
  }

  if (!response.ok) {
    throw new SellerUnavailableError(`status ${response.status}`);
  }

  try {
    return (await response.json()) as SellerItemsPage;
  } catch {
    throw new SellerUnavailableError("invalid_json");
  }
}

/**
 * Satıcının seçili pazardaki tüm ürünlerini sayfalayarak getirir. 100'den fazla ürün varsa
 * `page` ilerletilir; `totalCount`a ulaşınca durur.
 */
export async function fetchVendorItems(
  accessToken: string,
  market: string,
  locale: string,
): Promise<SellerItem[]> {
  const items: SellerItem[] = [];

  for (let page = 1; page <= MAX_PAGES; page++) {
    const result = await fetchPage(accessToken, market, locale, page);

    items.push(...result.items);

    if (result.items.length === 0 || items.length >= result.totalCount) {
      return items;
    }
  }

  return items;
}
