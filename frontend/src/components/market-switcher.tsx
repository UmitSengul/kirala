"use client";

import { useTranslations } from "next-intl";

type Market = "US" | "DE" | "TR" | "RU";

const CURRENCY: Record<Market, string> = {
  US: "USD",
  DE: "EUR",
  TR: "TRY",
  RU: "RUB",
};

export function MarketSwitcher({ initial }: { initial: Market }) {
  const t = useTranslations("market");

  function change(market: Market) {
    document.cookie = `market=${market}; path=/; max-age=31536000; samesite=lax`;
    window.location.reload();
  }

  return (
    <label className="flex items-center gap-1 rounded-xl border border-[var(--line)] bg-white px-2 py-1 text-sm">
      <span aria-hidden>📍</span>
      <span className="sr-only">{t("label")}</span>
      <select
        value={initial}
        onChange={(event) => change(event.target.value as Market)}
        className="bg-transparent py-1 text-sm outline-none"
      >
        {(Object.keys(CURRENCY) as Market[]).map((market) => (
          <option key={market} value={market}>
            {t(market)} · {CURRENCY[market]}
          </option>
        ))}
      </select>
    </label>
  );
}
