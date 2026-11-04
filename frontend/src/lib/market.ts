import { cookies } from "next/headers";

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

/** Pazar, çerezden okunur; geçersizse US. IP/locale tahmini yapılmaz. */
export async function resolveMarket(): Promise<Market> {
  const store = await cookies();
  const raw = store.get("market")?.value?.toUpperCase();

  return isMarket(raw) ? raw : "US";
}
