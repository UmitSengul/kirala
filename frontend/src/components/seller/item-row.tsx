"use client";

import { useState } from "react";
import { useLocale, useTranslations } from "next-intl";
import { Button } from "@/components/ui/button";
import type { SellerItem } from "@/lib/seller";

/**
 * AC-9: tek satıcı ürünü satırı. Kaldırma BFF `DELETE /api/seller/items/{id}` üzerinden gider;
 * başarılıysa üst bileşen listeyi tazeler.
 */
export function ItemRow({
  item,
  onEdit,
  onDeleted,
}: {
  item: SellerItem;
  onEdit: () => void;
  onDeleted: () => void;
}) {
  const t = useTranslations("seller");
  const locale = useLocale();
  const [deleting, setDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const price = new Intl.NumberFormat(locale, {
    style: "currency",
    currency: item.price.currency,
  }).format(item.price.amount);

  async function handleDelete() {
    if (!window.confirm(t("form.confirmDelete"))) {
      return;
    }

    setDeleting(true);
    setError(null);

    try {
      const response = await fetch(
        `/api/seller/items/${encodeURIComponent(item.id)}`,
        {
          method: "DELETE",
          headers: { "X-Market": item.market },
        },
      );

      if (response.status === 204) {
        onDeleted();
        return;
      }

      if (response.status === 401) {
        setError(t("errors.unauthenticated"));
        return;
      }

      if (response.status === 403) {
        setError(t("errors.forbidden"));
        return;
      }

      if (response.status === 400) {
        setError(t("errors.market"));
        return;
      }

      // 404: zaten silinmiş/yok; listeyi tazelemek doğru davranış.
      if (response.status === 404) {
        onDeleted();
        return;
      }

      setError(t("errors.default"));
    } catch {
      setError(t("errors.network"));
    } finally {
      setDeleting(false);
    }
  }

  return (
    <li
      data-seller-item-id={item.id}
      className="flex flex-col gap-3 rounded-2xl border border-[var(--line)] bg-white p-4 sm:flex-row sm:items-center sm:justify-between"
    >
      <div className="flex min-w-0 items-center gap-4">
        {item.imageUrl ? (
          // eslint-disable-next-line @next/next/no-img-element -- satıcı görseli serbest https adresi
          <img
            src={item.imageUrl}
            alt={item.title}
            className="h-16 w-16 shrink-0 rounded-xl object-cover"
          />
        ) : (
          <div
            aria-hidden="true"
            className="h-16 w-16 shrink-0 rounded-xl bg-gradient-to-br from-[#2f4a43] to-[#6f8f7f]"
          />
        )}

        <div className="min-w-0">
          <p className="truncate font-bold">{item.title}</p>
          <p className="mt-1 text-sm text-[var(--muted)]">
            {price} · {item.price.currency}
          </p>
        </div>
      </div>

      <div className="flex flex-col items-start gap-2 sm:items-end">
        <div className="flex gap-2">
          <Button variant="ghost" onClick={onEdit} disabled={deleting}>
            {t("form.edit")}
          </Button>
          <Button variant="ghost" onClick={handleDelete} disabled={deleting}>
            {deleting ? t("form.deleting") : t("form.delete")}
          </Button>
        </div>

        {error ? (
          <p role="alert" className="text-xs text-red-700">
            {error}
          </p>
        ) : null}
      </div>
    </li>
  );
}
