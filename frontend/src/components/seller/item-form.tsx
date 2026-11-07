"use client";

import { useEffect, useState } from "react";
import { useTranslations } from "next-intl";
import { Button } from "@/components/ui/button";
import type { SellerItem } from "@/lib/seller";

type FormValues = {
  title: string;
  amount: string;
  currency: string;
  imageUrl: string;
};

type Problem = {
  code?: string;
  errors?: Record<string, string[]>;
};

/** Upstream `code` → `seller.errors.*` anahtarı (teknik metin kullanıcıya sızmaz). */
const ERROR_KEYS: Record<string, string> = {
  "currency.mismatch": "currency",
  "request.invalid": "request",
  "auth.unauthenticated": "unauthenticated",
  "auth.forbidden": "forbidden",
  "auth.csrf": "request",
  "auth.unavailable": "network",
  "item.not_found": "notFound",
  "market.required": "market",
  "market.unknown": "market",
  "catalog.unavailable": "network",
};

const FIELD_KEYS = new Set(["title", "amount", "currency", "imageUrl"]);

function valuesFor(item: SellerItem | null, currency: string): FormValues {
  if (!item) {
    return { title: "", amount: "", currency, imageUrl: "" };
  }

  return {
    title: item.title,
    amount: item.price.amount.toFixed(2),
    currency: item.price.currency,
    imageUrl: item.imageUrl ?? "",
  };
}

/**
 * AC-9: oluştur/düzenle formu. İstek BFF'e (`/api/seller/items`) gider; alan hataları
 * `problem.errors`'tan alan bazında gösterilir. Sunucu doğrulaması esastır; istemci yalnız
 * erken geri bildirim verir.
 */
export function ItemForm({
  mode,
  item,
  market,
  currency,
  signInHref,
  onSaved,
  onCancel,
}: {
  mode: "create" | "edit";
  item: SellerItem | null;
  market: string;
  currency: string;
  signInHref: string;
  onSaved: (kind: "created" | "updated") => void;
  onCancel?: () => void;
}) {
  const t = useTranslations("seller");
  const [values, setValues] = useState<FormValues>(() => valuesFor(item, currency));
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [expired, setExpired] = useState(false);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    setValues(valuesFor(item, currency));
    setFieldErrors({});
    setError(null);
    setExpired(false);
  }, [item, currency]);

  function validate(next: FormValues): Record<string, string> {
    const errors: Record<string, string> = {};
    const title = next.title.trim();

    if (title.length < 3 || title.length > 120) {
      errors.title = t("errors.title");
    }

    const amountText = next.amount.trim();
    if (!/^\d+(\.\d{1,2})?$/.test(amountText)) {
      errors.amount = t("errors.amount");
    } else {
      const amount = Number(amountText);
      if (!Number.isFinite(amount) || amount < 0.01 || amount > 1_000_000) {
        errors.amount = t("errors.amount");
      }
    }

    const imageUrl = next.imageUrl.trim();
    if (
      imageUrl.length > 0 &&
      (!(imageUrl.startsWith("/") || imageUrl.startsWith("https://")) ||
        imageUrl.length > 300)
    ) {
      errors.imageUrl = t("errors.imageUrl");
    }

    return errors;
  }

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();

    const clientErrors = validate(values);
    setFieldErrors(clientErrors);
    setError(null);
    setExpired(false);

    if (Object.keys(clientErrors).length > 0) {
      return;
    }

    setSaving(true);

    try {
      const url =
        mode === "edit" && item
          ? `/api/seller/items/${encodeURIComponent(item.id)}`
          : "/api/seller/items";

      const response = await fetch(url, {
        method: mode === "edit" ? "PUT" : "POST",
        headers: {
          "Content-Type": "application/json",
          "X-Market": market,
        },
        body: JSON.stringify({
          title: values.title.trim(),
          amount: Number(values.amount),
          currency: values.currency,
          imageUrl: values.imageUrl.trim() === "" ? null : values.imageUrl.trim(),
        }),
      });

      if (response.status === 401) {
        setExpired(true);
        setError(t("errors.unauthenticated"));
        return;
      }

      const payload = (await response.json().catch(() => null)) as Problem | null;

      if (!response.ok) {
        if (payload?.errors) {
          const mapped: Record<string, string> = {};

          for (const field of Object.keys(payload.errors)) {
            if (FIELD_KEYS.has(field)) {
              mapped[field] = t(`errors.${field}`);
            }
          }

          setFieldErrors(mapped);
        }

        setError(t(`errors.${ERROR_KEYS[payload?.code ?? ""] ?? "default"}`));
        return;
      }

      onSaved(mode === "edit" ? "updated" : "created");
    } catch {
      setError(t("errors.network"));
    } finally {
      setSaving(false);
    }
  }

  function update<K extends keyof FormValues>(key: K, value: FormValues[K]) {
    setValues((current) => ({ ...current, [key]: value }));
  }

  const describe = (field: keyof FormValues) =>
    fieldErrors[field] ? (
      <span role="alert" className="text-xs font-normal text-red-700">
        {fieldErrors[field]}
      </span>
    ) : null;

  return (
    <form onSubmit={handleSubmit} className="mt-4 grid gap-4 sm:grid-cols-2">
      <label className="grid gap-1 text-sm font-semibold" htmlFor="seller-title">
        {t("form.title")}
        <input
          id="seller-title"
          name="title"
          value={values.title}
          onChange={(event) => update("title", event.target.value)}
          maxLength={200}
          className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
        />
        {describe("title")}
      </label>

      <label className="grid gap-1 text-sm font-semibold" htmlFor="seller-amount">
        {t("form.amount")}
        <input
          id="seller-amount"
          name="amount"
          inputMode="decimal"
          value={values.amount}
          onChange={(event) => update("amount", event.target.value)}
          className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
        />
        {describe("amount")}
      </label>

      <label className="grid gap-1 text-sm font-semibold" htmlFor="seller-currency">
        {t("form.currency")}
        <input
          id="seller-currency"
          name="currency"
          value={values.currency}
          readOnly
          aria-readonly="true"
          className="rounded-xl border border-[var(--line)] bg-black/5 px-3 py-2 font-normal"
        />
        {describe("currency")}
      </label>

      <label className="grid gap-1 text-sm font-semibold" htmlFor="seller-image-url">
        {t("form.imageUrl")}
        <input
          id="seller-image-url"
          name="imageUrl"
          value={values.imageUrl}
          onChange={(event) => update("imageUrl", event.target.value)}
          className="rounded-xl border border-[var(--line)] px-3 py-2 font-normal"
        />
        <span className="text-xs font-normal text-[var(--muted)]">
          {t("form.imageUrlHint")}
        </span>
        {describe("imageUrl")}
      </label>

      {error ? (
        <p
          role="alert"
          className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800 sm:col-span-2"
        >
          {error}{" "}
          {expired ? (
            <a href={signInHref} className="font-semibold underline">
              {t("signIn")}
            </a>
          ) : null}
        </p>
      ) : null}

      <div className="flex flex-wrap gap-3 sm:col-span-2">
        <Button type="submit" disabled={saving}>
          {saving
            ? t("form.saving")
            : mode === "edit"
              ? t("form.update")
              : t("form.create")}
        </Button>

        {onCancel ? (
          <Button type="button" variant="ghost" onClick={onCancel} disabled={saving}>
            {t("form.cancel")}
          </Button>
        ) : null}
      </div>
    </form>
  );
}
