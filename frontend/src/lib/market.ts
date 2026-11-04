import { cookies, headers } from "next/headers";

export const MARKETS = ["US", "DE", "TR", "RU"] as const;

export type Market = (typeof MARKETS)[number];

export const MARKET_CURRENCY: Record<Market, string> = {
  US: "USD",
  DE: "EUR",
  TR: "TRY",
  RU: "RUB",
};

export function isMarket(value: string | undefined): value is Market {
  return MARKETS.includes(value as Market);
}

/** Edge (nginx) alt alan adından üretir: `de.kirala.test` → `DE` (ADR-0005). */
export const MARKET_HEADER = "x-market";

/**
 * Pazar çözümleme sırası: **çerez** (kullanıcı seçimi) → **X-Market başlığı** (alt alan adı) → `US`.
 * IP veya tarayıcı dilinden tahmin yapılmaz.
 */
export async function resolveMarket(): Promise<Market> {
  const store = await cookies();
  const fromCookie = store.get("market")?.value?.toUpperCase();
  if (isMarket(fromCookie)) {
    return fromCookie;
  }

  const fromEdge = (await headers()).get(MARKET_HEADER)?.toUpperCase();

  return isMarket(fromEdge) ? fromEdge : "US";
}
