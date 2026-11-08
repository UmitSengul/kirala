"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { useLocale, useTranslations } from "next-intl";
import { Button } from "@/components/ui/button";
import type { SettlementLedgerPage, SettlementSummary } from "@/lib/settlement";
import { withBasePath } from "@/lib/base-path";

type PayoutProblem = { code?: string };

/** AC-7 / D-P27-8: upstream `code` → `seller.earnings.errors.*` anahtarı. */
const ERROR_KEYS: Record<string, string> = {
  "payout.insufficient_balance": "insufficientBalance",
  "payout.already_requested": "alreadyRequested",
  "idempotency.conflict": "idempotencyConflict",
  "payout.invalid_state": "invalidState",
  "auth.csrf": "csrf",
  "auth.unauthenticated": "unauthenticated",
  "auth.forbidden": "forbidden",
  "auth.unavailable": "network",
  "request.invalid": "invalid",
  "settlement.unavailable": "network",
  "catalog.unavailable": "network",
};

function formatMoney(value: number, currency: string, locale: string): string {
  return new Intl.NumberFormat(locale, { style: "currency", currency }).format(value);
}

function formatDate(value: string, locale: string): string {
  return new Intl.DateTimeFormat(locale, { dateStyle: "medium" }).format(new Date(value));
}

/**
 * AC-7 (D-P27-7): satıcı panelindeki "Hakediş" bölümü. Özet para birimi başına toplamlar,
 * açık talepler, son 10 defter satırı ve talep formu. Talep BFF `/api/seller/payouts` üzerinden
 * gider; `Idempotency-Key` istemcide `crypto.randomUUID()` ile üretilir. Settlement erişilemezse
 * yalnız bu bölüm hata gösterir; ürün yönetimi bölümü çalışmaya devam eder.
 */
export function EarningsPanel({
  summary,
  ledger,
  loadFailed,
  retryHref,
  signInHref,
}: {
  summary: SettlementSummary | null;
  ledger: SettlementLedgerPage | null;
  loadFailed: boolean;
  retryHref: string;
  signInHref: string;
}) {
  const t = useTranslations("seller.earnings");
  const locale = useLocale();
  const router = useRouter();
  const [selectedCurrency, setSelectedCurrency] = useState<string | null>(null);
  const [amount, setAmount] = useState("");
  const [idempotencyKey, setIdempotencyKey] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [expired, setExpired] = useState(false);

  if (loadFailed) {
    return (
      <section
        data-seller-earnings-error
        className="mt-10 rounded-2xl border border-red-200 bg-red-50 p-6"
      >
        <h2 className="text-xl font-bold text-red-900">{t("title")}</h2>
        <p role="alert" className="mt-2 text-sm text-red-900">
          {t("loadError")}
        </p>
        <a
          href={retryHref}
          className="mt-4 inline-block rounded-xl border border-[var(--line)] bg-white px-4 py-2.5 text-sm font-semibold"
        >
          {t("retry")}
        </a>
      </section>
    );
  }

  if (!summary) {
    return null;
  }

  const openCurrencies = new Set(summary.openPayouts.map((payout) => payout.currency));
  const eligible = summary.currencies.filter(
    (currency) => currency.availableAmount > 0 && !openCurrencies.has(currency.currency),
  );
  const activeCurrency =
    selectedCurrency && eligible.some((currency) => currency.currency === selectedCurrency)
      ? selectedCurrency
      : (eligible[0]?.currency ?? "");
  const active = eligible.find((currency) => currency.currency === activeCurrency);

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();

    const value = amount.trim();
    const parsed = Number(value);

    if (
      !/^\d+(\.\d{1,2})?$/.test(value) ||
      !Number.isFinite(parsed) ||
      parsed <= 0 ||
      (active && parsed > active.availableAmount)
    ) {
      setSuccess(false);
      setError(t("errors.amount"));
      return;
    }

    setSubmitting(true);
    setError(null);
    setSuccess(false);
    setExpired(false);

    // D-P27-4: ağ hatasında aynı anahtar tekrar kullanılır (idempotent retry); gövde değişince
    // anahtar sıfırlanır, böylece farklı istek yanlışlıkla 200 dönmez.
    const key = idempotencyKey ?? crypto.randomUUID();
    setIdempotencyKey(key);

    try {
      const response = await fetch(withBasePath("/api/seller/payouts"), {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "Idempotency-Key": key,
        },
        body: JSON.stringify({ amount: parsed, currency: activeCurrency }),
      });

      if (response.status === 401) {
        setExpired(true);
        setError(t("errors.unauthenticated"));
        return;
      }

      const payload = (await response.json().catch(() => null)) as PayoutProblem | null;

      if (!response.ok) {
        const errorKey = ERROR_KEYS[payload?.code ?? ""] ?? "default";
        setError(t(`errors.${errorKey}`));
        return;
      }

      setSuccess(true);
      setAmount("");
      setIdempotencyKey(null);
      router.refresh();
    } catch {
      setError(t("errors.network"));
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <section
      data-seller-earnings
      className="mt-10 rounded-2xl border border-[var(--line)] bg-white p-5"
    >
      <div className="flex flex-wrap items-baseline justify-between gap-3">
        <h2 className="text-xl font-bold">{t("title")}</h2>
        <p className="text-sm text-[var(--muted)]">{t("subtitle")}</p>
      </div>

      {summary.currencies.length === 0 ? (
        <p
          data-seller-earnings-empty
          className="mt-6 rounded-2xl border border-dashed border-[var(--line)] p-8 text-center text-[var(--muted)]"
        >
          {t("empty")}
        </p>
      ) : (
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[36rem] text-left text-sm">
            <thead>
              <tr className="border-b border-[var(--line)] text-[var(--muted)]">
                <th className="py-2 pr-3 font-semibold">{t("currency")}</th>
                <th className="py-2 pr-3 font-semibold">{t("grossSales")}</th>
                <th className="py-2 pr-3 font-semibold">{t("commission")}</th>
                <th className="py-2 pr-3 font-semibold">{t("refunds")}</th>
                <th className="py-2 font-semibold">{t("available")}</th>
              </tr>
            </thead>
            <tbody>
              {summary.currencies.map((currency) => (
                <tr
                  key={currency.currency}
                  data-seller-earnings-row={currency.currency}
                  className="border-b border-[var(--line)] last:border-b-0"
                >
                  <td className="py-2 pr-3 font-semibold">{currency.currency}</td>
                  <td className="py-2 pr-3">
                    {formatMoney(currency.grossSales, currency.currency, locale)}
                  </td>
                  <td className="py-2 pr-3">
                    {formatMoney(currency.commission, currency.currency, locale)}
                  </td>
                  <td className="py-2 pr-3">
                    {formatMoney(currency.refunds, currency.currency, locale)}
                  </td>
                  <td
                    data-seller-available={currency.currency}
                    className="py-2 font-bold"
                  >
                    {formatMoney(currency.availableAmount, currency.currency, locale)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {summary.openPayouts.length > 0 ? (
        <div
          data-seller-open-payouts
          className="mt-6 rounded-2xl border border-amber-200 bg-amber-50 p-4"
        >
          <h3 className="text-sm font-bold text-amber-900">{t("openTitle")}</h3>
          <ul className="mt-2 grid gap-1 text-sm text-amber-900">
            {summary.openPayouts.map((payout) => (
              <li key={payout.id} data-seller-open-payout>
                {t("openLine", {
                  amount: formatMoney(payout.amount, payout.currency, locale),
                  date: formatDate(payout.requestedAt, locale),
                })}
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      <form
        data-seller-payout-form
        onSubmit={handleSubmit}
        className="mt-6 grid gap-4 rounded-2xl border border-[var(--line)] p-4 sm:grid-cols-3"
      >
        <label className="grid gap-1 text-sm font-semibold" htmlFor="payout-amount">
          {t("form.amount")}
          <input
            id="payout-amount"
            name="amount"
            inputMode="decimal"
            value={amount}
            onChange={(event) => {
              setAmount(event.target.value);
              setIdempotencyKey(null);
              setSuccess(false);
            }}
            disabled={eligible.length === 0 || submitting}
            className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
          />
        </label>

        <label className="grid gap-1 text-sm font-semibold" htmlFor="payout-currency">
          {t("form.currency")}
          <select
            id="payout-currency"
            name="currency"
            value={activeCurrency}
            onChange={(event) => {
              setSelectedCurrency(event.target.value);
              setIdempotencyKey(null);
              setSuccess(false);
            }}
            disabled={eligible.length === 0 || submitting}
            className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
          >
            {eligible.map((currency) => (
              <option key={currency.currency} value={currency.currency}>
                {currency.currency}
              </option>
            ))}
          </select>
        </label>

        <div className="flex items-end">
          <Button type="submit" disabled={eligible.length === 0 || submitting}>
            {submitting ? t("form.sending") : t("form.submit")}
          </Button>
        </div>

        {eligible.length === 0 ? (
          <p className="text-sm text-[var(--muted)] sm:col-span-3">
            {t("form.noBalance")}
          </p>
        ) : null}

        {error ? (
          <p
            role="alert"
            className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800 sm:col-span-3"
          >
            {error}{" "}
            {expired ? (
              <a href={signInHref} className="font-semibold underline">
                {t("signIn")}
              </a>
            ) : null}
          </p>
        ) : null}

        {success ? (
          <p
            role="status"
            data-seller-payout-message
            className="rounded-xl border border-green-200 bg-green-50 px-4 py-3 text-sm text-green-900 sm:col-span-3"
          >
            {t("requested")}
          </p>
        ) : null}
      </form>

      <div className="mt-6">
        <h3 className="text-sm font-bold">{t("ledgerTitle")}</h3>

        {!ledger || ledger.items.length === 0 ? (
          <p className="mt-2 text-sm text-[var(--muted)]">{t("ledgerEmpty")}</p>
        ) : (
          <ul data-seller-ledger className="mt-2 grid gap-2">
            {ledger.items.map((entry) => (
              <li
                key={entry.id}
                className="flex flex-wrap items-baseline justify-between gap-2 border-b border-[var(--line)] pb-2 text-sm last:border-b-0"
              >
                <span className="font-semibold">
                  {t(entry.kind === "refund" ? "kind.refund" : "kind.sale")}
                </span>
                <span className="text-[var(--muted)]">
                  {formatDate(entry.createdAt, locale)}
                </span>
                <span className="font-bold">
                  {formatMoney(entry.vendorAmount, entry.currency, locale)}
                </span>
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
}
